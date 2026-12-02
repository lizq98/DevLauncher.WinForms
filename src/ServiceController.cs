using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DevLauncher.WinForms
{
    internal sealed class ServiceController
    {
        private readonly ConcurrentDictionary<string, Process> processes =
            new ConcurrentDictionary<string, Process>(StringComparer.OrdinalIgnoreCase);
        private readonly object logLock = new object();
        private readonly Queue<LogLine> logs = new Queue<LogLine>();

        internal bool HasActiveServices(LauncherConfig config)
        {
            var ports = TcpListeners.Read();
            return config.Services.Any(service => Pids(config, service, ports).Count > 0);
        }

        internal static string BuildArguments(IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(arg =>
                "\"" + Regex.Replace(arg, @"(\\*)([""]|$)",
                    match => match.Groups[1].Value + match.Groups[1].Value +
                        (match.Groups[2].Value == "\"" ? "\\\"" : "")) + "\""));
        }

        internal async Task StartAsync(LauncherConfig config, ServiceSpec service)
        {
            if (!service.Enabled || Pids(config, service, TcpListeners.Read()).Count > 0)
                return;

            Forget(service.Id);
            var start = CreateStartInfo(config, service, config.Resolve(service.Exe), service.Args);
            start.RedirectStandardOutput = start.RedirectStandardError = true;
            start.StandardOutputEncoding = start.StandardErrorEncoding = service.OutputEncoding;
            var process = new Process { StartInfo = start };
            process.OutputDataReceived += (sender, args) =>
                WriteLog(config, service.Id, args.Data);
            process.ErrorDataReceived += (sender, args) =>
                WriteLog(config, service.Id, args.Data, true);

            WriteLog(config, "main", "正在启动 " + service.Name);
            try
            {
                process.Start();
            }
            catch
            {
                process.Dispose();
                throw;
            }
            processes[service.Id] = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await Task.Delay(1200).ConfigureAwait(false);
            if (process.HasExited)
            {
                int code = process.ExitCode;
                Forget(service.Id);
                if (code != 0 || Pids(config, service, TcpListeners.Read()).Count == 0)
                    throw new InvalidOperationException("启动后退出（退出码 " + code + "），请查看实时日志。");
            }
            WriteLog(config, "main", service.Name + " 已启动");
        }

        internal async Task StopAsync(LauncherConfig config, ServiceSpec service)
        {
            var pids = Pids(config, service, TcpListeners.Read());
            if (pids.Count == 0)
            {
                Forget(service.Id);
                return;
            }

            WriteLog(config, "main", "正在停止 " + service.Name);
            if (service.StopArgs.Length != 0 || service.StopExe.Length != 0)
            {
                try
                {
                    string exe = config.Resolve(string.IsNullOrEmpty(service.StopExe) ? service.Exe : service.StopExe);
                    var start = CreateStartInfo(config, service, exe, service.StopArgs);
                    await Task.Run(() =>
                    {
                        using (var command = Process.Start(start))
                        {
                            if (!command.WaitForExit(5000))
                                command.Kill();
                        }
                    }).ConfigureAwait(false);
                    await Task.Delay(400).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    WriteLog(config, "main", "停止命令失败：" + error.Message, true);
                }
            }

            // 再读取一次归属，只处理由面板启动或通过路径校验的进程。
            pids = Pids(config, service, TcpListeners.Read());
            foreach (int pid in pids)
            {
                await Task.Run(() =>
                {
                    if (!Pids(config, service, TcpListeners.Read()).Contains(pid))
                        return;
                    var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                        "/PID " + pid + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                    using (var command = Process.Start(start))
                    {
                        if (!command.WaitForExit(5000))
                            command.Kill();
                    }
                }).ConfigureAwait(false);
            }
            if (Pids(config, service, TcpListeners.Read()).Count > 0)
                throw new InvalidOperationException("停止失败，服务进程仍在运行。");
            Forget(service.Id);
            WriteLog(config, "main", service.Name + " 已停止");
        }

        private void Forget(string id)
        {
            Process process;
            if (processes.TryRemove(id, out process))
                process.Dispose();
        }

        private static ProcessStartInfo CreateStartInfo(LauncherConfig config, ServiceSpec service,
            string exe, IEnumerable<string> args)
        {
            if (!File.Exists(exe))
                throw new FileNotFoundException("找不到可执行文件：" + exe);
            string cwd = string.IsNullOrEmpty(service.Cwd)
                ? Path.GetDirectoryName(config.Resolve(service.Exe)) : config.Resolve(service.Cwd);
            if (!Directory.Exists(cwd))
                throw new DirectoryNotFoundException("找不到工作目录：" + cwd);
            var start = new ProcessStartInfo(exe, BuildArguments(args.Select(arg => config.Expand(arg))))
            {
                WorkingDirectory = cwd,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (service.Type == "java" && config.JavaHome.Length > 0)
            {
                start.EnvironmentVariables["JAVA_HOME"] = config.JavaHome;
                start.EnvironmentVariables["PATH"] = Path.Combine(config.JavaHome, "bin") + ";" +
                    start.EnvironmentVariables["PATH"];
            }
            foreach (var variable in service.Environment)
                start.EnvironmentVariables[variable.Key] = config.Expand(Convert.ToString(variable.Value));
            return start;
        }

        internal HashSet<int> Pids(LauncherConfig config, ServiceSpec service, Dictionary<int, HashSet<int>> ports)
        {
            var ids = new HashSet<int>();
            Process tracked;
            if (processes.TryGetValue(service.Id, out tracked))
            {
                try
                {
                    if (!tracked.HasExited) ids.Add(tracked.Id);
                }
                catch (InvalidOperationException) { }
            }
            string expected = ImagePath(config, service);
            if (expected.Length == 0)
                return ids;

            var candidates = new HashSet<int>();
            if (service.PidFile.Length > 0)
            {
                try
                {
                    int pid;
                    if (int.TryParse(File.ReadAllText(config.Resolve(service.PidFile)).Trim(), out pid))
                        candidates.Add(pid);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            foreach (int port in service.Ports)
            {
                HashSet<int> owners;
                if (ports.TryGetValue(port, out owners))
                    candidates.UnionWith(owners);
            }
            if (service.Type == "nginx" && !config.Services.Any(other => other.Id != service.Id &&
                other.Type == "nginx" && string.Equals(ImagePath(config, other), expected, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(expected)))
                    using (process) candidates.Add(process.Id);
            }
            int ownPid;
            using (var current = Process.GetCurrentProcess()) ownPid = current.Id;
            foreach (int pid in candidates.Where(pid => pid > 4 && pid != ownPid && !ids.Contains(pid)))
            {
                try
                {
                    using (var process = Process.GetProcessById(pid))
                        if (string.Equals(process.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase))
                            ids.Add(pid);
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
            return ids;
        }

        private static string ImagePath(LauncherConfig config, ServiceSpec service)
        {
            string executable = config.Resolve(service.Exe);
            if (executable.Length == 0) return executable;
            string name = Path.GetFileName(executable);
            string parent = Path.GetDirectoryName(executable);
            if ((name.Equals("python.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("pythonw.exe", StringComparison.OrdinalIgnoreCase)) &&
                string.Equals(Path.GetFileName(parent), "Scripts", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var line in File.ReadLines(Path.Combine(Path.GetDirectoryName(parent), "pyvenv.cfg")))
                    {
                        int separator = line.IndexOf('=');
                        if (separator > 0 && line.Substring(0, separator).Trim().Equals("home", StringComparison.OrdinalIgnoreCase))
                            return Path.GetFullPath(Path.Combine(line.Substring(separator + 1).Trim(), name));
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return executable;
        }

        internal void WriteLog(LauncherConfig config, string source, string message, bool error = false)
        {
            if (string.IsNullOrEmpty(message))
                return;
            var line = new LogLine(DateTime.Now, source, message, error);
            lock (logLock)
            {
                logs.Enqueue(line);
                if (logs.Count > 2000) logs.Dequeue();
                try
                {
                    string directory = Path.Combine(config.DirectoryPath, source);
                    Directory.CreateDirectory(directory);
                    File.AppendAllText(Path.Combine(directory, line.Time.ToString("yyyy-MM-dd") + ".log"),
                        line + System.Environment.NewLine, new UTF8Encoding(false));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal LogLine[] ReadLog()
        {
            lock (logLock) return logs.ToArray();
        }

        internal void ClearLog()
        {
            lock (logLock) logs.Clear();
        }
    }

    internal sealed class LogLine
    {
        internal readonly DateTime Time;
        internal readonly string Source, Message;
        internal readonly bool Error;
        internal LogLine(DateTime time, string source, string message, bool error)
        {
            Time = time;
            Source = source;
            Message = message;
            Error = error;
        }
        public override string ToString() { return Time.ToString("HH:mm:ss") + "  [" + Source + "]  " + Message; }
    }

    internal static class TcpListeners
    {
        [DllImport("iphlpapi.dll")]
        private static extern uint GetExtendedTcpTable(IntPtr buffer, ref int length, bool sort,
            int family, int tableClass, uint reserved);

        internal static Dictionary<int, HashSet<int>> Read()
        {
            return Rows().GroupBy(row => row.Port).ToDictionary(group => group.Key,
                group => new HashSet<int>(group.Select(row => row.Pid)));
        }

        internal static List<Listener> Rows(bool reportErrors = false)
        {
            var result = new List<Listener>();
            ReadFamily(result, 2, 24, 8, 20, 4, 4, reportErrors);     // IPv4
            ReadFamily(result, 23, 56, 20, 52, 0, 16, reportErrors);  // IPv6
            return result;
        }

        private static void ReadFamily(List<Listener> result, int family,
            int stride, int portOffset, int pidOffset, int addressOffset, int addressLength, bool reportErrors)
        {
            int bytes = 0;
            const int bufferTooSmall = 122, notSupported = 50, ownerPidListener = 3;
            uint status = GetExtendedTcpTable(IntPtr.Zero, ref bytes, false, family, ownerPidListener, 0);
            if (status != bufferTooSmall)
            {
                if (reportErrors && status != 0 && status != notSupported) throw new Win32Exception((int)status);
                return;
            }
            for (int attempt = 0; attempt < 3 && bytes >= 4; attempt++)
            {
                int capacity = bytes;
                IntPtr buffer = Marshal.AllocHGlobal(capacity);
                try
                {
                    status = GetExtendedTcpTable(buffer, ref bytes, false, family, ownerPidListener, 0);
                    if (status == bufferTooSmall)
                        continue;
                    if (status != 0)
                    {
                        if (reportErrors && status != notSupported) throw new Win32Exception((int)status);
                        return;
                    }
                    int rows = Math.Min(Marshal.ReadInt32(buffer), (capacity - 4) / stride);
                    for (int index = 0; index < rows; index++)
                    {
                        int row = 4 + index * stride;
                        int port = (Marshal.ReadByte(buffer, row + portOffset) << 8) |
                            Marshal.ReadByte(buffer, row + portOffset + 1);
                        int pid = Marshal.ReadInt32(buffer, row + pidOffset);
                        var address = new byte[addressLength];
                        Marshal.Copy(IntPtr.Add(buffer, row + addressOffset), address, 0, addressLength);
                        var ip = family == 23 ? new IPAddress(address,
                            unchecked((uint)IPAddress.NetworkToHostOrder(Marshal.ReadInt32(buffer, row + 16)))) :
                            new IPAddress(address);
                        result.Add(new Listener(ip.ToString(), port, pid));
                    }
                    return;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }

        internal sealed class Listener
        {
            internal readonly string Address;
            internal readonly int Port, Pid;
            internal Listener(string address, int port, int pid)
            { Address = address; Port = port; Pid = pid; }
        }
    }
}
