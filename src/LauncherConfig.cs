using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DevLauncher.WinForms
{
    internal sealed class LauncherConfig
    {
        private static readonly Regex Variable = new Regex(@"\$\$|\$\{([a-zA-Z_][a-zA-Z_0-9]*)\}|\$([a-zA-Z_][a-zA-Z_0-9]*)");
        private readonly Dictionary<string, object> document;
        private readonly Dictionary<string, object> settings;

        internal readonly List<ServiceSpec> Services;
        internal readonly string BaseDirectory;

        private LauncherConfig(Dictionary<string, object> document, string baseDirectory)
        {
            this.document = document;
            BaseDirectory = baseDirectory;
            settings = ReadObject(document, "global");
            Services = ReadArray(document, "services")
                .Select(item => new ServiceSpec(AsObject(item, "服务配置"))).ToList();
            if (Services.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Services.Count)
                throw new FormatException("配置中存在重复的服务 ID。");
            DirectoryPath = ResolvePath(Expand(Text(settings, "log_dir", "logs"), false));
            RefreshMs = PositiveInt(settings, "refresh_ms", 1000);
            KeepAliveInterval = TimeSpan.FromSeconds(PositiveInt(settings, "keep_alive_interval_s", 5));
            StartMinimized = Flag(settings, "start_minimized", true);
            KeepAlive = Flag(settings, "keep_alive", true);
            GuardSelf = Flag(settings, "guard_self", false);
        }

        internal string DirectoryPath { get; private set; }
        internal string JavaHome
        {
            get
            {
                string java = Text(settings, "java_home", "");
                return Resolve(java.Length > 0 ? java : Environment.GetEnvironmentVariable("JAVA_HOME") ?? "");
            }
        }
        internal readonly int RefreshMs;
        internal readonly TimeSpan KeepAliveInterval;
        internal readonly bool StartMinimized, KeepAlive, GuardSelf;

        internal LauncherConfig WithServices(IEnumerable<ServiceSpec> services)
        {
            var replacement = new Dictionary<string, object>(document);
            replacement["services"] = services.Select(service => service.Fields).ToArray();
            return new LauncherConfig(replacement, BaseDirectory);
        }

        internal LauncherConfig WithSetting(string key, bool value)
        {
            var replacement = new Dictionary<string, object>(document);
            var updated = new Dictionary<string, object>(settings);
            updated[key] = value;
            replacement["global"] = updated;
            return new LauncherConfig(replacement, BaseDirectory);
        }

        internal static LauncherConfig Empty(string baseDirectory)
        {
            return Parse("{\"global\":{},\"services\":[]}", baseDirectory);
        }

        internal static LauncherConfig Read(string path, string baseDirectory)
        {
            return Parse(File.ReadAllText(path, new UTF8Encoding(false, true)), baseDirectory);
        }

        internal static LauncherConfig Parse(string text, string baseDirectory)
        {
            var parsed = AsObject(new JavaScriptSerializer().DeserializeObject(text), "配置文件");
            if (!parsed.ContainsKey("global") && !parsed.ContainsKey("services"))
                throw new FormatException("配置文件需要包含 global 或 services。");
            return new LauncherConfig(parsed, baseDirectory);
        }

        internal string ToJson()
        {
            return new JavaScriptSerializer().Serialize(document);
        }

        internal void Save(string path)
        {
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, ToJson(), new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        internal string Resolve(string path)
        {
            return string.IsNullOrEmpty(path) ? "" : ResolvePath(Expand(path));
        }

        private string ResolvePath(string path)
        {
            return Path.GetFullPath(Path.Combine(BaseDirectory, path));
        }

        internal string Expand(string value, bool includeLog = true)
        {
            return Variable.Replace(value, match =>
            {
                if (match.Value == "$$")
                    return "$";
                string name = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                switch (name)
                {
                    case "APP_DIR": return BaseDirectory;
                    case "HOME": return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    case "LOG_DIR": if (includeLog) return DirectoryPath; break;
                    case "JAVA_HOME":
                        string java = Text(settings, "java_home", "");
                        return java.Length == 0 ? Environment.GetEnvironmentVariable(name) ?? "" : java;
                }
                return Environment.GetEnvironmentVariable(name) ?? match.Value;
            });
        }

        private static Dictionary<string, object> AsObject(object value, string name)
        {
            var result = value as Dictionary<string, object>;
            if (result == null)
                throw new FormatException(name + "必须是 JSON 对象。");
            return result;
        }

        internal static Dictionary<string, object> ReadObject(Dictionary<string, object> data, string field)
        {
            object value;
            if (data.TryGetValue(field, out value) && value != null)
                return AsObject(value, field);
            return new Dictionary<string, object>();
        }

        internal static object[] ReadArray(Dictionary<string, object> data, string field)
        {
            object value;
            if (!data.TryGetValue(field, out value) || value == null)
                return new object[0];
            var result = value as object[];
            if (result == null)
                throw new FormatException(field + "必须是数组。");
            return result;
        }

        internal static string Text(Dictionary<string, object> data, string field, string fallback)
        {
            object value;
            if (!data.TryGetValue(field, out value))
                return fallback;
            var result = value as string;
            if (result == null)
                throw new FormatException(field + "必须是字符串。");
            return result;
        }

        internal static bool Flag(Dictionary<string, object> data, string field, bool fallback)
        {
            object value;
            if (!data.TryGetValue(field, out value)) return fallback;
            if (!(value is bool)) throw new FormatException(field + " 必须是布尔值。");
            return (bool)value;
        }

        private static int PositiveInt(Dictionary<string, object> data, string field, int fallback)
        {
            object value;
            if (!data.TryGetValue(field, out value)) return fallback;
            if (!(value is int) || (int)value < 1) throw new FormatException(field + " 必须是正整数。");
            return (int)value;
        }
    }

    internal sealed class ServiceSpec
    {
        private static readonly Regex Reserved = new Regex(
            @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$", RegexOptions.IgnoreCase);
        internal readonly string Id, Name, Type, Exe, Cwd, StopExe, PidFile, ConfigFile, LogFile;
        internal readonly bool Enabled, Autostart, KeepAlive;
        internal readonly int[] Ports;
        internal readonly string[] Args, StopArgs;
        internal readonly Dictionary<string, object> Environment;
        internal readonly Encoding OutputEncoding;
        internal readonly string EncodingName;
        internal readonly Dictionary<string, object> Fields;

        internal ServiceSpec(Dictionary<string, object> data)
        {
            Fields = new Dictionary<string, object>(data);
            Id = LauncherConfig.Text(data, "id", "");
            if (string.IsNullOrWhiteSpace(Id) || Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || Id.EndsWith(".") || Id.EndsWith(" ") || Reserved.IsMatch(Id.Split('.')[0].TrimEnd()))
                throw new FormatException("服务 ID 无效：" + Id);
            Name = LauncherConfig.Text(data, "name", Id);
            if (Name.Length == 0) Name = Id;
            Type = LauncherConfig.Text(data, "type", "generic");
            Exe = LauncherConfig.Text(data, "exe", "");
            Cwd = LauncherConfig.Text(data, "cwd", "");
            StopExe = LauncherConfig.Text(data, "stop_exe", "");
            PidFile = LauncherConfig.Text(data, "pid_file", "");
            ConfigFile = LauncherConfig.Text(data, "config_file", "");
            LogFile = LauncherConfig.Text(data, "log_file", "");
            Enabled = LauncherConfig.Flag(data, "enabled", true);
            Autostart = LauncherConfig.Flag(data, "autostart", false);
            KeepAlive = LauncherConfig.Flag(data, "keep_alive", true);
            Ports = LauncherConfig.ReadArray(data, "ports").Select(value =>
            {
                int port;
                if (!(value is int || value is string) || !int.TryParse(value.ToString(), out port)
                    || port < 1 || port > 65535)
                    throw new FormatException(Name + " 的端口必须在 1 到 65535 之间。");
                return port;
            }).Distinct().ToArray();
            Args = LauncherConfig.ReadArray(data, "args").Select(Convert.ToString).ToArray();
            StopArgs = LauncherConfig.ReadArray(data, "stop_args").Select(Convert.ToString).ToArray();
            Environment = LauncherConfig.ReadObject(data, "env");
            if (Environment.Keys.Any(key => key.Length == 0 || key.IndexOfAny(new[] { '=', '\0' }) >= 0))
                throw new FormatException(Name + " 的环境变量名称无效。");
            EncodingName = LauncherConfig.Text(data, "encoding", "utf-8");
            switch (EncodingName.ToLowerInvariant())
            {
                case "":
                case "utf-8-sig": OutputEncoding = Encoding.UTF8; break;
                case "gbk": OutputEncoding = Encoding.GetEncoding(936); break;
                case "latin-1": OutputEncoding = Encoding.GetEncoding(28591); break;
                default: OutputEncoding = Encoding.GetEncoding(EncodingName); break;
            }
        }
    }
}
