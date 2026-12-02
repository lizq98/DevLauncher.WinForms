using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DevLauncher.WinForms
{
    internal sealed class ServiceEditor : Form
    {
        private readonly Dictionary<string, TextBoxBase> entries = new Dictionary<string, TextBoxBase>();
        private readonly Dictionary<string, ComboBox> choices = new Dictionary<string, ComboBox>();
        private readonly Dictionary<string, CheckBox> flags = new Dictionary<string, CheckBox>();
        private readonly LauncherConfig config;
        private readonly ServiceSpec original;

        internal ServiceEditor(LauncherConfig config, ServiceSpec original, Func<ServiceSpec, bool> save)
        {
            this.config = config;
            this.original = original;
            Text = original == null ? "添加服务" : "编辑服务 · " + original.Name;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font(LauncherTheme.UiFont, LauncherTheme.UiFontSize);
            ForeColor = LauncherTheme.Ink;
            BackColor = LauncherTheme.Canvas;
            ClientSize = new Size(600, 415);
            MinimumSize = new Size(495, 390);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            var tabs = new TabControl { Dock = DockStyle.Fill };
            Controls.Add(tabs);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 47,
                Padding = new Padding(8, 7, 8, 0), FlowDirection = FlowDirection.RightToLeft };
            var commit = new LauncherTheme.CommandButton("保存服务", () =>
            {
                try
                {
                    if (save(Collect())) DialogResult = DialogResult.OK;
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "无法保存服务", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }, LauncherTheme.Blue, Color.White);
            var cancel = new LauncherTheme.CommandButton("取消", () => DialogResult = DialogResult.Cancel,
                null, null) { DialogResult = DialogResult.Cancel };
            footer.Controls.Add(commit);
            footer.Controls.Add(cancel);
            Controls.Add(footer);
            CancelButton = cancel;

            var info = Page(tabs, "基本");
            Entry(info, "服务 ID", "id", original == null ? "" : original.Id);
            Entry(info, "显示名称", "name", original == null ? "" : original.Name);
            Choice(info, "类型", "type", original == null ? "generic" : original.Type,
                "generic", "nginx", "redis", "java");
            Entry(info, "TCP 端口", "ports", original == null ? "" : string.Join(", ", original.Ports));
            Choice(info, "日志编码", "encoding", original == null || original.EncodingName.Length == 0 ?
                "utf-8" : original.EncodingName, "utf-8", "gbk", "utf-8-sig", "latin-1");
            Flag(info, "启用此服务", "enabled", original == null || original.Enabled);
            Flag(info, "随面板自动启动", "autostart", original != null && original.Autostart);
            Flag(info, "意外退出时自动拉起", "keep_alive", original == null || original.KeepAlive);
            AddFlexibleSpace(info);

            var paths = Page(tabs, "路径");
            Entry(paths, "可执行文件", "exe", original == null ? "" : original.Exe, browse: true);
            Entry(paths, "工作目录", "cwd", original == null ? "" : original.Cwd, browse: true, folder: true);
            Entry(paths, "配置文件", "config_file", original == null ? "" : original.ConfigFile, browse: true);
            Entry(paths, "服务自带日志", "log_file", original == null ? "" : original.LogFile, browse: true);
            Entry(paths, "PID 文件", "pid_file", original == null ? "" : original.PidFile, browse: true);
            Row(paths, "路径变量", new Label { AutoSize = true, ForeColor = LauncherTheme.Muted,
                Text = "支持 ${APP_DIR}、${JAVA_HOME} 和 ${LOG_DIR}" }, 36);
            AddFlexibleSpace(paths);

            var commands = Page(tabs, "启动和停止");
            Entry(commands, "启动参数\n每行一个", "args",
                original == null ? "" : string.Join(Environment.NewLine, original.Args), height: 74);
            Entry(commands, "环境变量\n每行 KEY=VALUE", "env", original == null ? "" :
                string.Join(Environment.NewLine, original.Environment.Select(pair => pair.Key + "=" + pair.Value)), height: 74);
            Entry(commands, "停止程序", "stop_exe", original == null ? "" : original.StopExe, browse: true);
            Entry(commands, "停止参数\n每行一个", "stop_args",
                original == null ? "" : string.Join(Environment.NewLine, original.StopArgs), height: 74);
            AddFlexibleSpace(commands);
            ResumeLayout(false);
        }

        private static TableLayoutPanel Page(TabControl tabs, string name)
        {
            var page = new TabPage(name) { BackColor = Color.White };
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3,
                Padding = new Padding(12), AutoScroll = true };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 123));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 65));
            page.Controls.Add(table);
            tabs.TabPages.Add(page);
            return table;
        }

        private static int Row(TableLayoutPanel table, string caption, Control input, int height)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, LauncherTheme.Pixels(height)));
            table.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = LauncherTheme.Muted }, 0, row);
            input.AccessibleName = caption.Length > 0 ? caption.Replace('\n', ' ') : input.Text;
            table.Controls.Add(input, 1, row);
            return row;
        }

        private static void AddFlexibleSpace(TableLayoutPanel table)
        {
            table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        }

        private void Entry(TableLayoutPanel table, string caption, string key, string value,
            bool browse = false, bool folder = false, int height = 32)
        {
            var multiline = height > 40;
            var input = new TextBox { Text = value, Multiline = multiline,
                ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
                Margin = new Padding(3), AcceptsReturn = multiline };
            if (multiline) input.Dock = DockStyle.Fill;
            else input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            entries.Add(key, input);
            int row = Row(table, caption, input, height);
            if (!browse) { table.SetColumnSpan(input, 2); return; }
            table.Controls.Add(new LauncherTheme.CommandButton("浏览…", () => Browse(input, folder),
                null, null), 2, row);
        }

        private void Browse(TextBoxBase input, bool folder)
        {
            string path = "";
            try { path = config.Resolve(input.Text); }
            catch (ArgumentException) { }
            if (folder)
            {
                using (var picker = new FolderBrowserDialog { SelectedPath = path })
                    if (picker.ShowDialog(this) == DialogResult.OK) input.Text = picker.SelectedPath;
            }
            else
            {
                using (var picker = new OpenFileDialog { FileName = System.IO.File.Exists(path) ? path : "",
                    CheckFileExists = false, Filter = "所有文件 (*.*)|*.*" })
                    if (picker.ShowDialog(this) == DialogResult.OK) input.Text = picker.FileName;
            }
        }

        private void Choice(TableLayoutPanel table, string caption, string key, string selected, params string[] options)
        {
            var input = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown,
                Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3) };
            input.Items.AddRange(options);
            input.Text = selected;
            choices.Add(key, input);
            Row(table, caption, input, 32);
            table.SetColumnSpan(input, 2);
        }

        private void Flag(TableLayoutPanel table, string text, string key, bool value)
        {
            var input = new CheckBox { Text = text, Checked = value, AutoSize = true, Anchor = AnchorStyles.Left };
            flags.Add(key, input);
            Row(table, "", input, 28);
        }

        private ServiceSpec Collect()
        {
            var data = original == null ? new Dictionary<string, object>() :
                new Dictionary<string, object>(original.Fields);
            foreach (var key in new[] { "id", "name", "exe", "cwd", "config_file", "log_file", "pid_file", "stop_exe" })
                data[key] = entries[key].Text.Trim();
            foreach (var key in choices.Keys) data[key] = choices[key].Text.Trim();
            foreach (var key in flags.Keys) data[key] = flags[key].Checked;
            data["ports"] = Regex.Split(entries["ports"].Text.Trim(), @"[,，\s]+")
                .Where(value => value.Length > 0).ToArray();
            SaveArguments(data, "args", original == null ? null : original.Args);
            SaveArguments(data, "stop_args", original == null ? null : original.StopArgs);
            string env = entries["env"].Text;
            if (original == null || env != string.Join(Environment.NewLine,
                original.Environment.Select(pair => pair.Key + "=" + pair.Value)))
            {
                var variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in entries["env"].Lines.Where(line => !string.IsNullOrWhiteSpace(line)))
                {
                    int separator = line.IndexOf('=');
                    if (separator < 1 || string.IsNullOrWhiteSpace(line.Substring(0, separator)))
                        throw new FormatException("环境变量请用 KEY=VALUE 格式：" + line);
                    variables[line.Substring(0, separator).Trim()] = line.Substring(separator + 1);
                }
                data["env"] = variables;
            }
            if ((bool)data["enabled"] && ((string)data["exe"]).Length == 0)
                throw new FormatException("请填写可执行文件，或取消启用此服务。");
            return new ServiceSpec(data);
        }

        private void SaveArguments(Dictionary<string, object> data, string key, string[] previous)
        {
            string value = entries[key].Text;
            if (previous != null && value == string.Join(Environment.NewLine, previous)) return;
            data[key] = value.Length == 0 ? new string[0] : entries[key].Lines;
        }
    }
}
