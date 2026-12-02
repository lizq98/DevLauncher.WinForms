using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DevLauncher.WinForms
{
    internal static class LoginStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Value = "DevLauncher.WinForms";

        private static string Command
        {
            get { return ServiceController.BuildArguments(new[] { Application.ExecutablePath, "--startup" }); }
        }

        internal static string Read()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key == null ? "" : (key.GetValue(Value) as string ?? "");
        }

        internal static bool Current { get { return string.Equals(Read(), Command, StringComparison.OrdinalIgnoreCase); } }

        internal static string Describe()
        {
            string registered = Read();
            if (registered.Length == 0) return "开机自启已关闭";
            return string.Equals(registered, Command, StringComparison.OrdinalIgnoreCase) ?
                "开机自启已开启" : "开机自启已配置，请重新勾选以更新程序路径";
        }

        internal static void Set(bool enabled)
        {
            using (var key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey) : Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (enabled) key.SetValue(Value, Command, RegistryValueKind.String);
                else if (key != null) key.DeleteValue(Value, false);
            }
        }
    }

    internal sealed class PanelGuard : IDisposable
    {
        private const string EventPrefix = @"Local\DevLauncher.WinForms.Guard.";
        private readonly bool startup;
        private readonly int retries;
        private EventWaitHandle stop;
        private Process watcher;

        internal PanelGuard(bool startup, int retries)
        {
            this.startup = startup;
            this.retries = retries;
        }

        internal bool Running { get { return watcher != null && !watcher.HasExited; } }

        internal void Set(bool enabled)
        {
            if (enabled && Running) return;
            Dispose();
            if (!enabled) return;
            string token = Guid.NewGuid().ToString("N");
            stop = new EventWaitHandle(false, EventResetMode.ManualReset, EventPrefix + token);
            try
            {
                using (var owner = Process.GetCurrentProcess())
                    watcher = Start(new[] { "--watchdog", owner.Id.ToString(CultureInfo.InvariantCulture),
                        owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), token,
                        retries.ToString(CultureInfo.InvariantCulture), startup ? "startup" : "normal" });
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (stop != null)
            {
                stop.Set();
                stop.Dispose();
                stop = null;
            }
            if (watcher != null)
            {
                watcher.Dispose();
                watcher = null;
            }
        }

        private static Process Start(string[] args)
        {
            return Process.Start(new ProcessStartInfo(Application.ExecutablePath, ServiceController.BuildArguments(args))
            {
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }

        internal static void Watch(string[] args)
        {
            int pid, attempts;
            long ownerTicks;
            Guid token;
            if (args.Length != 6 || !int.TryParse(args[1], out pid) || !long.TryParse(args[2], out ownerTicks) ||
                !Guid.TryParseExact(args[3], "N", out token) || !int.TryParse(args[4], out attempts) ||
                attempts < 0 || attempts > 3) return;
            EventWaitHandle signal;
            if (!EventWaitHandle.TryOpenExisting(EventPrefix + token.ToString("N"), out signal)) return;
            using (signal)
            {
                try
                {
                    using (var owner = Process.GetProcessById(pid))
                    {
                        if (owner.StartTime.ToUniversalTime().Ticks != ownerTicks) return;
                        while (!signal.WaitOne(0) && !owner.WaitForExit(500)) { }
                        if (signal.WaitOne(0)) return;
                    }
                    if ((DateTime.UtcNow - new DateTime(ownerTicks, DateTimeKind.Utc)).TotalSeconds >= 60)
                        attempts = 0;
                    if (++attempts >= 3)
                    {
                        WriteDiagnostic("面板短时间内连续退出 3 次，守护已停止。");
                        return;
                    }
                    if (signal.WaitOne(1200)) return;
                    string value = attempts.ToString(CultureInfo.InvariantCulture);
                    var restart = new[] { "--recovered", value };
                    if (args[5] == "startup") restart = restart.Concat(new[] { "--startup" }).ToArray();
                    using (Start(restart)) { }
                    WriteDiagnostic("面板意外退出，已重新启动。");
                }
                catch (ArgumentException) { }
                catch (Exception error) { WriteDiagnostic("面板守护失败：" + error.Message); }
            }
        }

        internal static void WriteDiagnostic(string message)
        {
            try
            {
                string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "winforms-guard.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
