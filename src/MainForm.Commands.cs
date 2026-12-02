using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DevLauncher.WinForms
{
    internal sealed partial class MainForm
    {
        private readonly ServiceKeeper keeper = new ServiceKeeper();
        private readonly PanelGuard guard;
        private readonly bool loginLaunch;
        private readonly HashSet<string> suppressedStartup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool startingPanel = true;
        private bool observeRunning = true;
        private bool editing, exiting;
        private Button addService;
        private ServiceRow[] serviceRows = new ServiceRow[0];
        internal bool GuardRunning { get { return guard.Running; } }

        private ContextMenuStrip BuildCommands()
        {
            var commands = new ContextMenuStrip();
            var configMenu = new ToolStripMenuItem("配置");
            configMenu.DropDownItems.Add("导入配置…", null, (sender, args) => Import());
            configMenu.DropDownItems.Add("导出配置…", null, (sender, args) => Export());
            configMenu.DropDownItems.Add("重载当前配置", null, async (sender, args) => await ReloadConfig());
            configMenu.DropDownItems.Add("打开配置文件", null, (sender, args) => TryAction(() =>
            {
                if (!File.Exists(configPath)) config.Save(configPath);
                Open(configPath);
            }));
            commands.Items.Add(configMenu);

            var tools = new ToolStripMenuItem("工具");
            tools.DropDownItems.Add("TCP 监听端口", null, async (sender, args) => await ShowListeners());
            tools.DropDownItems.Add("打开程序目录", null, (sender, args) => TryAction(() => Open(config.BaseDirectory)));
            tools.DropDownItems.Add("打开命令行", null, (sender, args) => TryAction(() => OpenSystemTool("cmd.exe")));
            tools.DropDownItems.Add("打开 Windows 服务", null, (sender, args) =>
                TryAction(() => OpenSystemTool("services.msc")));
            commands.Items.Add(tools);

            var settings = new ToolStripMenuItem("设置");
            var startup = new ToolStripMenuItem("开机自动启动", null, (sender, args) =>
                TryAction(() => LoginStartup.Set(!LoginStartup.Current)));
            var minimized = new ToolStripMenuItem("开机启动时最小化到托盘", null, (sender, args) =>
                UpdateSetting("start_minimized", !config.StartMinimized));
            var keep = new ToolStripMenuItem("服务保活", null, (sender, args) =>
                UpdateSetting("keep_alive", !config.KeepAlive));
            var guardPanel = new ToolStripMenuItem("面板守护", null, (sender, args) =>
                UpdateSetting("guard_self", !config.GuardSelf));
            settings.DropDownItems.AddRange(new ToolStripItem[] { startup, minimized, keep, guardPanel,
                new ToolStripSeparator(),
                new ToolStripMenuItem("查看开机与守护状态", null, (sender, args) => ShowLifecycle()) });
            settings.DropDownOpening += (sender, args) =>
            {
                startup.Checked = false;
                try { startup.Checked = LoginStartup.Current; }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
                minimized.Checked = config.StartMinimized;
                keep.Checked = config.KeepAlive;
                guardPanel.Checked = config.GuardSelf;
                foreach (var item in new[] { minimized, keep, guardPanel }) item.Enabled = !busy;
            };
            commands.Items.Add(settings);
            commands.Items.Add(new ToolStripSeparator());
            commands.Items.Add("编辑选中服务", null, (sender, args) => EditSelected());
            commands.Items.Add("删除选中服务", null, async (sender, args) => await DeleteSelected());
            commands.Items.Add(new ToolStripSeparator());
            commands.Items.Add("关于", null, (sender, args) => ShowAbout());
            commands.Items.Add(new ToolStripSeparator());
            commands.Items.Add("退出面板…", null, async (sender, args) => await ExitPanel());
            commands.Items.Add("保持服务运行并退出", null, (sender, args) =>
            {
                if (RequireIdle()) ClosePanel();
            });
            return commands;
        }

        private void ShowAbout()
        {
            const string repository = "https://github.com/lizq98/DevLauncher.WinForms";
            using (var about = new Form { Text = "关于 Dev Launcher", Font = Font, BackColor = Color.White,
                ForeColor = LauncherTheme.Ink, FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MaximizeBox = false,
                MinimizeBox = false })
            {
                about.SuspendLayout();
                about.AutoScaleDimensions = new SizeF(96f, 96f);
                about.AutoScaleMode = AutoScaleMode.Dpi;
                about.ClientSize = new Size(440, 155);
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                    Padding = new Padding(16, 12, 16, 12) };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                for (int index = 0; index < 3; index++)
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.Controls.Add(new Label { Text = "Dev Launcher", AutoSize = true,
                    Font = new Font(Font.FontFamily, 15, FontStyle.Bold) }, 0, 0);
                layout.Controls.Add(new Label { Text = "开源地址", AutoSize = true,
                    ForeColor = LauncherTheme.Muted, Margin = new Padding(3, 9, 3, 1) }, 0, 1);
                var link = new LinkLabel { Text = repository, AutoSize = true, LinkColor = LauncherTheme.Blue,
                    ActiveLinkColor = LauncherTheme.Blue, LinkBehavior = LinkBehavior.HoverUnderline,
                    AccessibleName = "Dev Launcher GitHub 开源地址", TabStop = true };
                link.Links[0].LinkData = repository;
                link.LinkClicked += (sender, args) =>
                {
                    try
                    {
                        using (Process.Start(new ProcessStartInfo((string)args.Link.LinkData)
                            { UseShellExecute = true })) { }
                    }
                    catch (Exception error)
                    {
                        MessageBox.Show(about, error.Message, "无法打开开源地址", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                };
                layout.Controls.Add(link, 0, 2);
                var close = ActionButton("关闭", () => about.Close());
                close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                close.DialogResult = DialogResult.OK;
                layout.Controls.Add(close, 0, 3);
                about.AcceptButton = close;
                about.CancelButton = close;
                about.Controls.Add(layout);
                about.ResumeLayout(false);
                about.ShowDialog(this);
            }
        }


        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Opening += (sender, args) =>
            {
                var old = menu.Items.Cast<ToolStripItem>().ToArray();
                menu.Items.Clear();
                foreach (var item in old) item.Dispose();
                menu.Items.Add("显示面板", null, (source, click) => RestoreWindow());
                menu.Items.Add("启动全部", null, async (source, click) => await RunOperation(config.Services, true))
                    .Enabled = !busy && !editing && config.Services.Any(service => service.Enabled);
                menu.Items.Add("停止全部", null, async (source, click) => await RunOperation(config.Services, false))
                    .Enabled = !busy && !editing && (serviceRows.Any(row => row.Active) || keeper.Count > 0);
                menu.Items.Add("服务保活", null, (source, click) => UpdateSetting("keep_alive", !config.KeepAlive));
                var keep = (ToolStripMenuItem)menu.Items[menu.Items.Count - 1];
                keep.Checked = config.KeepAlive;
                keep.Enabled = !busy && !editing;
                if (serviceRows.Length > 0) menu.Items.Add(new ToolStripSeparator());
                foreach (var row in serviceRows)
                {
                    var item = row;
                    bool canStop = !busy && CanStop(item);
                    menu.Items.Add((canStop ? "停止 " : "启动 ") + item.Service.Name, null,
                        async (source, click) => await RunOperation(new[] { item.Service }, !canStop))
                        .Enabled = !busy && !editing && (canStop || item.Service.Enabled);
                }
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出面板…", null, async (source, click) => await ExitPanel());
                args.Cancel = false;
            };
            return menu;
        }

        private async void OnPanelShown(object sender, EventArgs args)
        {
            if (loginLaunch && config.StartMinimized) HideToTray();
            else tray.EnsureRegistered();
            SyncGuard();
            timer.Start();
            await RefreshState();
            await Task.Delay(loginLaunch ? 5000 : 600);
            while (!IsDisposed && !exiting && (busy || editing)) await Task.Delay(200);
            startingPanel = false;
            if (IsDisposed || exiting) return;
            await RunOperation(config.Services.Where(service => service.Autostart && !suppressedStartup.Contains(service.Id)),
                true, interactive: false);
            suppressedStartup.Clear();
        }

        private void OnPanelClosing(object sender, FormClosingEventArgs args)
        {
            if (args.CloseReason == CloseReason.UserClosing && !exiting)
            {
                args.Cancel = true;
                HideToTray();
                return;
            }
            guard.Dispose();
        }

        private bool RequireIdle()
        {
            if (!busy && !editing) return true;
            status.Text = "请等待当前操作完成";
            return false;
        }

        private async Task ExitPanel()
        {
            if (!RequireIdle()) return;
            RestoreWindow();
            bool active = false;
            try { active = controller.HasActiveServices(config); }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "无法读取服务状态", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (active)
            {
                editing = true;
                DialogResult choice;
                try
                {
                    choice = MessageBox.Show(this, "仍有服务在运行。\n\n是：全部停止后退出\n" +
                        "否：保留后台服务并退出\n取消：返回面板", "退出面板",
                        MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                }
                finally { editing = false; }
                if (choice == DialogResult.Cancel) return;
                if (choice == DialogResult.Yes && !await RunOperation(config.Services, false)) return;
            }
            else if (MessageBox.Show(this, "确定退出控制面板？退出后服务保活与面板守护也会停止。", "退出面板",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (RequireIdle()) ClosePanel();
        }

        private void ClosePanel()
        {
            exiting = true;
            Close();
        }

        private async Task CheckKeepAlive()
        {
            if (busy || editing || snapshotBusy || IsDisposed || exiting) return;
            DateTime now = DateTime.UtcNow;
            if (!keeper.IsDue(config, now)) return;
            var current = config;
            busy = true;
            UpdateButtons();
            status.Text = "正在检查服务保活…";
            try { await Task.Run(() => keeper.CheckAsync(current, controller, now)); }
            catch (Exception error)
            {
                controller.WriteLog(current, "main", "[保活] 检查失败：" + error.Message, true);
            }
            finally
            {
                busy = false;
                if (!IsDisposed) UpdateButtons();
            }
            await RefreshState();
        }

        private void EditSelected()
        {
            var row = SelectedRow;
            if (row != null) EditService(row.Service);
        }

        private async void EditService(ServiceSpec original)
        {
            if (!RequireIdle()) return;
            editing = true;
            try
            {
                using (var editor = new ServiceEditor(config, original, edited =>
                {
                    SaveService(original, edited);
                    return true;
                }))
                    editor.ShowDialog(this);
            }
            finally { editing = false; }
            await RefreshState();
        }

        internal void SaveService(ServiceSpec original, ServiceSpec edited)
        {
            var list = config.Services.ToList();
            if (original == null) list.Add(edited);
            else
            {
                int index = list.FindIndex(service => service.Id == original.Id);
                if (index < 0) throw new InvalidOperationException("服务已移除，请重新打开编辑窗口。");
                list[index] = edited;
            }
            CommitConfig(config.WithServices(list));
            controller.WriteLog(config, "main", "服务配置已保存：" + edited.Name);
        }

        private async Task DeleteSelected()
        {
            var row = SelectedRow;
            if (row == null || !RequireIdle()) return;
            editing = true;
            DialogResult choice;
            try
            {
                choice = MessageBox.Show(this, "确定删除「" + row.Service.Name + "」？" +
                    "\n如果服务正在运行，将先停止服务。", "删除服务", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            }
            finally { editing = false; }
            if (choice != DialogResult.Yes || !await RunOperation(new[] { row.Service }, false)) return;
            TryAction(() => RemoveService(row.Service));
            await RefreshState();
        }

        internal void RemoveService(ServiceSpec service)
        {
            CommitConfig(config.WithServices(config.Services.Where(item => item.Id != service.Id)));
            controller.WriteLog(config, "main", "服务已删除：" + service.Name);
        }

        internal void CommitConfig(LauncherConfig next, bool save = true)
        {
            if (busy) throw new InvalidOperationException("请等待当前操作完成。");
            var ports = TcpListeners.Read();
            foreach (var previous in config.Services)
            {
                var replacement = next.Services.FirstOrDefault(item => item.Id == previous.Id);
                if (replacement != null && replacement.Type == previous.Type &&
                    SamePath(config.Resolve(previous.Exe), next.Resolve(replacement.Exe)) &&
                    SamePath(config.Resolve(previous.PidFile), next.Resolve(replacement.PidFile)) &&
                    replacement.Ports.SequenceEqual(previous.Ports)) continue;
                if (controller.Pids(config, previous, ports).Count > 0)
                    throw new InvalidOperationException("请先停止「" + previous.Name +
                        "」，再删除或修改服务 ID、类型、可执行文件、PID 文件或端口。");
            }
            Directory.CreateDirectory(next.DirectoryPath);
            if (save) next.Save(configPath);
            bool guardChanged = config.GuardSelf != next.GuardSelf;
            observeRunning |= next.KeepAlive && !config.KeepAlive;
            bool filtersChanged = !next.Services.Select(item => item.Id + "\0" + item.Name)
                .SequenceEqual(config.Services.Select(item => item.Id + "\0" + item.Name));
            config = next;
            keeper.Prune(config);
            timer.Interval = next.RefreshMs;
            serviceRows = new ServiceRow[0];
            grid.Rows.Clear();
            if (filtersChanged) RebuildFilters();
            if (guardChanged) SyncGuard();
        }

        private static bool SamePath(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private async Task ReloadConfig()
        {
            if (!RequireIdle()) return;
            TryAction(() =>
            {
                CommitConfig(LauncherConfig.Read(configPath, config.BaseDirectory), false);
                controller.WriteLog(config, "main", "配置已重新加载");
            });
            await RefreshState();
        }

        private async void UpdateSetting(string key, bool value)
        {
            if (!RequireIdle()) return;
            TryAction(() =>
            {
                CommitConfig(config.WithSetting(key, value));
                var description = key == "keep_alive" ? "服务保活" :
                    key == "guard_self" ? "面板守护" : "开机启动时最小化到托盘";
                controller.WriteLog(config, "main", description + (value ? "已开启" : "已关闭"));
            });
            await RefreshState();
        }

        private void SyncGuard()
        {
            try { guard.Set(config.GuardSelf); }
            catch (Exception error)
            {
                controller.WriteLog(config, "main", "无法启动面板守护：" + error.Message, true);
            }
        }

        private void ShowLifecycle()
        {
            TryAction(() => MessageBox.Show(this, LoginStartup.Describe() + Environment.NewLine +
                "面板守护：" + (guard.Running ? "运行中" : config.GuardSelf ? "已启用，守护进程未运行" : "已关闭") +
                Environment.NewLine + "服务保活：" + (config.KeepAlive ? "已开启" : "已关闭"),
                "开机与守护状态", MessageBoxButtons.OK, MessageBoxIcon.Information));
        }

        private void OpenSystemTool(string name)
        {
            using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, name))
                { UseShellExecute = true, WorkingDirectory = config.BaseDirectory })) { }
        }

        private async Task ShowListeners()
        {
            try
            {
                var listeners = await Task.Run(() => TcpListeners.Rows(reportErrors: true)
                    .OrderBy(item => item.Port).ThenBy(item => item.Address).ToArray());
                if (IsDisposed) return;
                using (var window = new Form { Text = "TCP 监听端口", StartPosition = FormStartPosition.CenterParent,
                    Font = Font, BackColor = LauncherTheme.Canvas, ShowInTaskbar = false, MinimizeBox = false })
                using (var table = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false,
                    AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect })
                {
                    window.SuspendLayout();
                    window.AutoScaleDimensions = new SizeF(96f, 96f);
                    window.AutoScaleMode = AutoScaleMode.Dpi;
                    window.ClientSize = new Size(585, 382);
                    window.MinimumSize = new Size(390, 275);
                    window.Padding = new Padding(10);
                    table.RowTemplate.Height = LauncherTheme.Pixels(24);
                    table.ColumnHeadersHeight = LauncherTheme.Pixels(26);
                    table.Columns.Add("address", "本地地址");
                    table.Columns.Add("port", "端口");
                    table.Columns.Add("pid", "PID");
                    table.Columns.Add("state", "状态");
                    table.Columns[0].FillWeight = 180;
                    foreach (var item in listeners) table.Rows.Add(item.Address, item.Port, item.Pid, "监听中");
                    window.Controls.Add(table);
                    window.ResumeLayout(false);
                    window.ShowDialog(this);
                }
            }
            catch (Exception error)
            {
                if (!IsDisposed) MessageBox.Show(this, error.Message, "无法读取 TCP 监听端口",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
