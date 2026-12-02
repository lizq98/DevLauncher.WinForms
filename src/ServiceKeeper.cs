using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DevLauncher.WinForms
{
    internal sealed class ServiceKeeper
    {
        private static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);
        private const int MaxAttempts = 3;
        private readonly Dictionary<string, Watch> expected =
            new Dictionary<string, Watch>(StringComparer.OrdinalIgnoreCase);

        internal int Count { get { return expected.Count; } }
        internal bool Watches(ServiceSpec service) { return expected.ContainsKey(service.Id); }

        internal void Mark(ServiceSpec service, DateTime now)
        {
            if (service.Enabled && service.KeepAlive)
                expected[service.Id] = new Watch { Next = now + Grace };
        }

        internal void Unmark(ServiceSpec service) { expected.Remove(service.Id); }

        internal void Prune(LauncherConfig config)
        {
            var valid = new HashSet<string>(config.Services.Where(service => service.Enabled && service.KeepAlive)
                .Select(service => service.Id), expected.Comparer);
            foreach (string id in expected.Keys.Where(id => !valid.Contains(id)).ToArray())
                expected.Remove(id);
        }

        internal bool IsDue(LauncherConfig config, DateTime now)
        {
            return config.KeepAlive && expected.Values.Any(watch => watch.Next <= now);
        }

        internal async Task CheckAsync(LauncherConfig config, ServiceController controller, DateTime now)
        {
            var ports = TcpListeners.Read();
            foreach (var service in config.Services)
            {
                Watch watch;
                if (!expected.TryGetValue(service.Id, out watch) || now < watch.Next) continue;
                if (controller.Pids(config, service, ports).Count > 0)
                {
                    watch.Attempts = 0;
                    watch.Next = now + config.KeepAliveInterval;
                    continue;
                }
                if (watch.Attempts < MaxAttempts)
                {
                    watch.Attempts++;
                    try
                    {
                        await controller.StartAsync(config, service).ConfigureAwait(false);
                        watch.Next = now + Grace;
                        controller.WriteLog(config, "main", "[保活] " + service.Name + " 已重新启动，等待确认运行状态。");
                        continue;
                    }
                    catch (Exception error)
                    {
                        controller.WriteLog(config, "main", "[保活] " + service.Name + " 第 " +
                            watch.Attempts + " 次启动失败：" + error.Message, true);
                        if (watch.Attempts < MaxAttempts)
                        {
                            watch.Next = now + TimeSpan.FromSeconds(20 * watch.Attempts);
                            continue;
                        }
                    }
                }
                Unmark(service);
                controller.WriteLog(config, "main", "[保活] " + service.Name +
                    " 未恢复稳定运行，已停止自动重试。修好配置后可手动启动。", true);
            }
        }

        private sealed class Watch
        {
            internal DateTime Next;
            internal int Attempts;
        }
    }
}
