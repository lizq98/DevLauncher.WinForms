using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DevLauncher.WinForms
{
    internal sealed partial class MainForm : Form
    {
        private readonly ServiceController controller = new ServiceController();
        private readonly string configPath;
        private LauncherConfig config;
        private bool busy;
        private bool snapshotBusy;
        private bool loadingFilters;
        private readonly DataGridView grid = new DataGridView();
        private readonly TextBox search = new TextBox();
        private readonly ComboBox filter = new ComboBox();
        private readonly RichTextBox log = new RichTextBox();
        private readonly CheckBox follow = new CheckBox { Text = "自动滚动", Checked = true, AutoSize = true };
        private readonly LauncherTheme.StatusBadge running = new LauncherTheme.StatusBadge("运行中", LauncherTheme.Green, LauncherTheme.GreenTint);
        private readonly LauncherTheme.StatusBadge stopped = new LauncherTheme.StatusBadge("已停止", LauncherTheme.Amber, LauncherTheme.AmberTint);
        private readonly LauncherTheme.StatusBadge disabled = new LauncherTheme.StatusBadge("已禁用", LauncherTheme.Muted, LauncherTheme.Field);
        private readonly Label empty = new Label();
        private readonly Label status = new Label();
        private readonly Timer timer = new Timer { Interval = 800 };
        private readonly NotificationAreaIcon tray;
        private bool trayFailureReported;
        private Button startAll, stopAll;
        private Panel workspace, serviceSlot, serviceTools, serviceOverview;
        private LogLine[] displayed = new LogLine[0];

        internal MainForm(string path, LauncherConfig initial, bool loginLaunch = false, int guardRetries = 0,
            string identity = "")
        {
            configPath = path;
            config = initial;
            this.loginLaunch = loginLaunch;
            guard = new PanelGuard(loginLaunch, guardRetries);
            Text = "Dev Launcher · WinForms";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            SuspendLayout();
            Font = new Font(LauncherTheme.UiFont, LauncherTheme.UiFontSize);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(620, 440);
            ClientSize = new Size(1000, 660);
            BackColor = LauncherTheme.Canvas;
            ForeColor = LauncherTheme.Ink;
            KeyPreview = true;
            KeyDown += (sender, args) =>
            {
                if (args.Control && args.KeyCode == Keys.F)
                {
                    search.Focus();
                    search.SelectAll();
                    args.SuppressKeyPress = true;
                }
                else if (args.KeyCode == Keys.Escape && search.Focused)
                {
                    search.Clear();
                    args.SuppressKeyPress = true;
                }
            };
            Build();
            ResumeLayout(false);
            UpdateButtons();

            var trayMenu = BuildTrayMenu();
            tray = new NotificationAreaIcon(identity, Icon, trayMenu, RestoreWindow);
            tray.Unavailable += () =>
            {
                if (!Visible) MinimizeToTaskbar();
                ReportTrayUnavailable();
            };
            timer.Interval = config.RefreshMs;
            timer.Tick += async (sender, args) =>
            {
                await RefreshState();
                await CheckKeepAlive();
            };
            Shown += OnPanelShown;
            FormClosing += OnPanelClosing;
            Disposed += (sender, args) => { timer.Dispose(); tray.Dispose(); trayMenu.Dispose(); };
            RebuildFilters();
            controller.WriteLog(config, "main", "控制面板已就绪");
            controller.WriteLog(config, "main", "配置文件：" + path);
            RenderLog();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitToWorkArea(Screen.FromControl(this).WorkingArea);
        }

        private void FitToWorkArea(Rectangle area)
        {
            int margin = LauncherTheme.Pixels(6);
            area.Inflate(-margin, -margin);
            if (area.Width <= 0 || area.Height <= 0) return;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
            var bounds = Bounds;
            bounds.Width = Math.Min(bounds.Width, area.Width);
            bounds.Height = Math.Min(bounds.Height, area.Height);
            bounds.X = Math.Max(area.Left, Math.Min(bounds.X, area.Right - bounds.Width));
            bounds.Y = Math.Max(area.Top, Math.Min(bounds.Y, area.Bottom - bounds.Height));
            Bounds = bounds;
        }


        private void Build()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            Controls.Add(layout);

            layout.Controls.Add(BuildHeader(), 0, 0);
            workspace = new Panel { Dock = DockStyle.Fill, Margin = new Padding(14, 12, 14, 0) };
            layout.Controls.Add(workspace, 0, 1);
            workspace.Controls.Add(BuildLogPanel());
            serviceSlot = new Panel { Dock = DockStyle.Top, Height = 170, Padding = new Padding(0, 0, 0, 10) };
            serviceSlot.Controls.Add(BuildServicePanel());
            workspace.Controls.Add(serviceSlot);
            workspace.SizeChanged += (sender, args) => FitServicePanel();

            status.Dock = DockStyle.Fill;
            status.Padding = new Padding(15, 0, 8, 0);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.ForeColor = LauncherTheme.Muted;
            layout.Controls.Add(status, 0, 2);
        }

        private Panel BuildHeader()
        {
            var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty,
                Padding = new Padding(0, 0, 0, 1) };
            header.Paint += (sender, args) => DrawDivider(header, args, header.Height - 1);
            var titleFont = new Font(Font.FontFamily, 15, FontStyle.Bold);
            var title = new Label { Text = "Dev Launcher", Dock = DockStyle.Left,
                Width = LauncherTheme.LogicalPixels(TextRenderer.MeasureText("Dev Launcher", titleFont).Width) + 20,
                Padding = new Padding(14, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft,
                Font = titleFont };
            var headerActions = Actions(Color.White);
            headerActions.Padding = new Padding(0, 11, 14, 0);
            headerActions.Controls.Add(ActionButton("导入配置", Import, LauncherTheme.Blue, Color.White));
            headerActions.Controls.Add(ActionButton("导出配置", Export));
            headerActions.Controls.Add(ActionButton("最小化到托盘", HideToTray));
            var menuButton = ActionButton("菜单 ▾", null);
            var commands = BuildCommands();
            menuButton.Click += (sender, args) => commands.Show(menuButton, new Point(0, menuButton.Height));
            menuButton.Disposed += (sender, args) => commands.Dispose();
            headerActions.Controls.Add(menuButton);
            header.Controls.Add(title);
            header.Controls.Add(headerActions);
            return header;
        }

        private Panel BuildServicePanel()
        {
            var services = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
            services.Paint += DrawBorder;
            serviceTools = Toolbar("服务列表");
            var serviceActions = Actions(Color.White);
            addService = ActionButton("添加服务", () => EditService(null), LauncherTheme.BlueTint, LauncherTheme.Blue);
            serviceActions.Controls.Add(addService);

            var searchFrame = new Panel { Size = new Size(155, 26), Anchor = AnchorStyles.None,
                Margin = new Padding(3, 0, 6, 0), Padding = new Padding(8, 4, 7, 2),
                BackColor = LauncherTheme.Field };
            searchFrame.Paint += DrawBorder;
            search.Dock = DockStyle.Fill;
            search.AccessibleName = "搜索服务";
            search.BorderStyle = BorderStyle.None;
            search.BackColor = searchFrame.BackColor;
            search.ForeColor = LauncherTheme.Ink;
            search.TextChanged += async (sender, args) => await RefreshState();
            search.HandleCreated += (sender, args) => SetCueBanner(search.Handle, 0x1501, IntPtr.Zero, "搜索服务");
            searchFrame.Controls.Add(search);
            serviceActions.Controls.Add(searchFrame);
            serviceTools.Controls.Add(serviceActions);

            serviceOverview = new Panel { Dock = DockStyle.Top, Height = 37, Padding = new Padding(9, 1, 9, 3),
                BackColor = Color.White };
            var overview = Flow(FlowDirection.LeftToRight);
            overview.Dock = DockStyle.Left;
            overview.AutoSize = true;
            overview.Controls.Add(running);
            overview.Controls.Add(stopped);
            overview.Controls.Add(disabled);
            serviceOverview.Controls.Add(overview);
            var processActions = Actions(Color.White);
            stopAll = ActionButton("停止全部", async () => await RunOperation(config.Services, false));
            startAll = ActionButton("启动全部", async () => await RunOperation(config.Services, true));
            processActions.Controls.Add(stopAll);
            processActions.Controls.Add(startAll);
            serviceOverview.Controls.Add(processActions);

            ConfigureGrid();
            var tableBody = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            tableBody.Controls.Add(grid);
            empty.BackColor = tableBody.BackColor;
            empty.ForeColor = LauncherTheme.Muted;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Visible = false;
            tableBody.Controls.Add(empty);
            empty.BringToFront();
            EventHandler fitEmpty = (sender, args) => empty.SetBounds(0, grid.ColumnHeadersHeight,
                tableBody.ClientSize.Width, Math.Max(0, tableBody.ClientSize.Height - grid.ColumnHeadersHeight));
            tableBody.SizeChanged += fitEmpty;
            grid.ColumnHeadersHeightChanged += fitEmpty;
            services.Controls.Add(tableBody);
            services.Controls.Add(serviceOverview);
            services.Controls.Add(serviceTools);
            return services;
        }

        private void FitServicePanel()
        {
            if (workspace.Height <= 0 || serviceSlot == null) return;
            int chrome = serviceTools.Height + serviceOverview.Height + serviceSlot.Padding.Vertical +
                grid.ColumnHeadersHeight + LauncherTheme.Pixels(2);
            int rowHeight = grid.RowTemplate.Height;
            int rows = grid.Rows.Count == 0 ? 2 : grid.Rows.Count;
            bool shortWorkspace = workspace.Height < LauncherTheme.Pixels(360);
            int serviceShare = shortWorkspace ? workspace.Height * 2 / 3 : workspace.Height * 3 / 5;
            int logReserve = LauncherTheme.Pixels(shortWorkspace ? 110 : 140);
            int available = Math.Max(chrome + rowHeight, Math.Min(serviceShare, workspace.Height - logReserve));
            int visibleRows = Math.Max(1, (available - chrome) / rowHeight);
            int height = chrome + Math.Min(rows, visibleRows) * rowHeight;
            if (serviceSlot.Height != height) serviceSlot.Height = height;
        }

        private Panel BuildLogPanel()
        {
            var console = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
            console.Paint += DrawBorder;
            var logBar = Toolbar("实时日志");
            var logActions = Actions(Color.White);
            logActions.Controls.Add(ActionButton("打开日志目录", () =>
                TryAction(() => { Directory.CreateDirectory(config.DirectoryPath); Open(config.DirectoryPath); })));
            logActions.Controls.Add(ActionButton("清空显示", () => { controller.ClearLog(); RenderLog(true); }));
            follow.ForeColor = LauncherTheme.Muted;
            follow.Anchor = AnchorStyles.None;
            follow.Margin = new Padding(7, 0, 8, 0);
            follow.CheckedChanged += (sender, args) =>
            {
                if (!follow.Checked) return;
                log.Select(log.TextLength, 0);
                log.ScrollToCaret();
            };
            logActions.Controls.Add(follow);
            filter.DropDownStyle = ComboBoxStyle.DropDownList;
            filter.FlatStyle = FlatStyle.Flat;
            filter.BackColor = LauncherTheme.Field;
            filter.Width = 150;
            filter.Anchor = AnchorStyles.None;
            filter.Margin = new Padding(4, 0, 6, 0);
            filter.SelectedIndexChanged += (sender, args) => { if (!loadingFilters) RenderLog(true); };
            logActions.Controls.Add(filter);
            logBar.Controls.Add(logActions);
            logBar.SizeChanged += (sender, args) =>
            {
                int occupied = logBar.Padding.Horizontal + logActions.Padding.Horizontal + filter.Margin.Horizontal;
                occupied += logBar.Controls.OfType<Label>().Sum(label => label.Width);
                occupied += logActions.Controls.Cast<Control>().Where(control => control != filter)
                    .Sum(control => control.PreferredSize.Width + control.Margin.Horizontal);
                int width = Math.Max(LauncherTheme.Pixels(78),
                    Math.Min(LauncherTheme.Pixels(150), logBar.ClientSize.Width - occupied));
                if (filter.Width != width) filter.Width = width;
            };

            log.Dock = DockStyle.Fill;
            log.ForeColor = LauncherTheme.ConsoleText;
            log.Font = Font;
            log.BorderStyle = BorderStyle.None;
            log.ReadOnly = true;
            log.BackColor = LauncherTheme.Console;
            log.WordWrap = false;
            log.ScrollBars = RichTextBoxScrollBars.Both;
            var logBody = new Panel { Dock = DockStyle.Fill, BackColor = LauncherTheme.Console,
                Padding = new Padding(12, 8, 10, 5) };
            logBody.Controls.Add(log);
            console.Controls.Add(logBody);
            console.Controls.Add(logBar);
            return console;
        }


        private void ConfigureGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = LauncherTheme.Border;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ReadOnly = true;
            grid.MultiSelect = false;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.ColumnHeadersHeight = LauncherTheme.Pixels(29);
            grid.ColumnHeadersDefaultCellStyle.BackColor = LauncherTheme.Field;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = LauncherTheme.Muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(LauncherTheme.Pixels(9), 0, 0, 0);
            grid.DefaultCellStyle.ForeColor = LauncherTheme.Ink;
            grid.DefaultCellStyle.Padding = new Padding(LauncherTheme.Pixels(9), 0, LauncherTheme.Pixels(3), 0);
            grid.DefaultCellStyle.SelectionBackColor = LauncherTheme.BlueTint;
            grid.DefaultCellStyle.SelectionForeColor = LauncherTheme.Ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor = LauncherTheme.AlternateRow;
            grid.RowTemplate.Height = LauncherTheme.Pixels(32);
            string[] labels = { "服务名称", "类型", "状态", "PID", "TCP 端口" };
            int[] widths = { 26, 11, 14, 16, 16 };
            for (int index = 0; index < labels.Length; index++)
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = labels[index],
                    FillWeight = widths[index], SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(RowButton("startService", "启动", "启动", 5));
            grid.Columns.Add(RowButton("stopService", "停止", "停止", 5));
            grid.Columns.Add(RowButton("actions", "操作", "操作 ▾", 7));
            grid.Columns[0].DefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
            grid.Columns[1].DefaultCellStyle.ForeColor = LauncherTheme.Muted;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.SizeChanged += (sender, args) => FitGridColumns();
            grid.CellPainting += DrawGridCell;
            grid.CellDoubleClick += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.ColumnIndex >= 0 &&
                    !(grid.Columns[args.ColumnIndex] is DataGridViewButtonColumn)) EditSelected();
            };
            grid.KeyDown += async (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                var cell = grid.CurrentCell;
                if (cell != null && cell is DataGridViewButtonCell)
                    await InvokeRowButton(cell.ColumnIndex, cell.RowIndex);
                else EditSelected();
            };
            var menu = new ContextMenuStrip();
            grid.Disposed += (sender, args) => menu.Dispose();
            var edit = menu.Items.Add("编辑服务", null, (sender, args) => EditSelected());
            var delete = menu.Items.Add("删除服务", null, async (sender, args) => await DeleteSelected());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("打开服务配置", null, (sender, args) =>
                OpenSelected((service) => config.Resolve(service.ConfigFile)));
            menu.Items.Add("打开服务日志", null, (sender, args) => OpenSelected(service =>
            {
                string external = config.Resolve(service.LogFile);
                string directory = Path.Combine(config.DirectoryPath, service.Id);
                if (File.Exists(external)) return external;
                Directory.CreateDirectory(directory);
                return directory;
            }));
            menu.Opening += (sender, args) =>
            {
                var row = SelectedRow;
                args.Cancel = row == null;
                if (row == null) return;

                edit.Enabled = delete.Enabled = !busy && !editing;
            };
            grid.ContextMenuStrip = menu;
            grid.CellContentClick += async (sender, args) => await InvokeRowButton(args.ColumnIndex, args.RowIndex);
            grid.CellMouseDown += (sender, args) =>
            {
                if (args.Button == MouseButtons.Right && args.RowIndex >= 0)
                    grid.CurrentCell = grid.Rows[args.RowIndex].Cells[0];
            };
        }

        private void FitGridColumns()
        {
            bool narrow = grid.ClientSize.Width < LauncherTheme.Pixels(680);
            string portHeading = narrow ? "端口" : "TCP 端口";
            if (grid.Columns[4].HeaderText != portHeading) grid.Columns[4].HeaderText = portHeading;
            int buttonWidth = LauncherTheme.Pixels(narrow ? 56 : 64);
            foreach (var column in grid.Columns.OfType<DataGridViewButtonColumn>())
                if (column.MinimumWidth != buttonWidth) column.MinimumWidth = buttonWidth;
            var padding = new Padding(LauncherTheme.Pixels(narrow ? 6 : 9), 0, LauncherTheme.Pixels(2), 0);
            if (grid.DefaultCellStyle.Padding != padding) grid.DefaultCellStyle.Padding = padding;
        }


        private static DataGridViewButtonColumn RowButton(string name, string header, string caption, float weight)
        {
            var column = new DataGridViewButtonColumn { Name = name, HeaderText = header, Text = caption,
                UseColumnTextForButtonValue = true, FlatStyle = FlatStyle.Flat, FillWeight = weight,
                MinimumWidth = LauncherTheme.Pixels(64), DefaultCellStyle = new DataGridViewCellStyle
                { Alignment = DataGridViewContentAlignment.MiddleCenter,
                    Padding = new Padding(LauncherTheme.Pixels(5), LauncherTheme.Pixels(4),
                        LauncherTheme.Pixels(5), LauncherTheme.Pixels(4)) } };
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            column.HeaderCell.Style.Padding = Padding.Empty;
            return column;
        }

        private async Task InvokeRowButton(int columnIndex, int rowIndex)
        {
            if (rowIndex < 0 || columnIndex < 0) return;
            var column = grid.Columns[columnIndex] as DataGridViewButtonColumn;
            if (column == null) return;
            if (column.Name == "actions")
            {
                ShowRowActions(columnIndex, rowIndex);
                return;
            }

            var item = grid.Rows[rowIndex].Tag as ServiceRow;
            bool starting = column.Name == "startService";
            if (CanRunService(item, starting)) await RunOperation(new[] { item.Service }, starting);
        }


        private void ShowRowActions(int column, int row)
        {
            grid.CurrentCell = grid.Rows[row].Cells[column];
            var cell = grid.GetCellDisplayRectangle(column, row, true);
            grid.ContextMenuStrip.Show(grid, new Point(cell.Left, cell.Bottom));
        }

        private void DrawGridCell(object sender, DataGridViewCellPaintingEventArgs args)
        {
            if (args.RowIndex < 0 || args.ColumnIndex < 0) return;
            var item = grid.Rows[args.RowIndex].Tag as ServiceRow;
            var column = grid.Columns[args.ColumnIndex] as DataGridViewButtonColumn;
            if (column != null)
            {
                bool starting = column.Name == "startService";
                bool details = column.Name == "actions";
                bool enabled = details || CanRunService(item, starting);
                bool destructive = column.Name == "stopService";
                var tint = enabled ? (destructive ? LauncherTheme.RedTint : LauncherTheme.BlueTint) : LauncherTheme.Field;
                var color = enabled ? (destructive ? LauncherTheme.Red : LauncherTheme.Blue) : LauncherTheme.Muted;
                DrawGridPill(args, column.Text, tint, color, centered: true);
                return;
            }
            if (args.ColumnIndex != 2 || item == null) return;
            Color ink = item.Active ? LauncherTheme.Green :
                item.Service.Enabled ? LauncherTheme.Amber : LauncherTheme.Muted;
            Color fill = item.Active ? LauncherTheme.GreenTint :
                item.Service.Enabled ? LauncherTheme.AmberTint : LauncherTheme.Field;
            DrawGridPill(args, item.State, fill, ink, centered: false);
        }

        private static void DrawGridPill(DataGridViewCellPaintingEventArgs args, string caption,
            Color fill, Color ink, bool centered)
        {
            args.Paint(args.ClipBounds, args.PaintParts &
                ~(DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.ContentBackground));
            var size = TextRenderer.MeasureText(args.Graphics, caption, args.CellStyle.Font);
            var cell = args.CellBounds;
            int height = Math.Min(size.Height + LauncherTheme.Pixels(4), cell.Height - LauncherTheme.Pixels(6));
            int width = Math.Min(size.Width + LauncherTheme.Pixels(14), cell.Width - LauncherTheme.Pixels(12));
            args.Handled = true;
            if (width < 1 || height < 1) return;
            int x = centered ? cell.Left + (cell.Width - width) / 2 : cell.Left + LauncherTheme.Pixels(8);
            var bounds = new Rectangle(x, cell.Top + (cell.Height - height) / 2, width, height);
            var graphicsState = args.Graphics.Save();
            args.Graphics.SetClip(args.ClipBounds);
            LauncherTheme.FillPill(args.Graphics, bounds, fill);
            TextRenderer.DrawText(args.Graphics, caption, args.CellStyle.Font, bounds, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
            args.Graphics.Restore(graphicsState);
        }


        private async Task RefreshState()
        {
            if (snapshotBusy || IsDisposed) return;
            snapshotBusy = true;
            var snapshotConfig = config;
            try
            {
                var snapshot = await Task.Run(() =>
                {
                    var ports = TcpListeners.Read();
                    return snapshotConfig.Services.Select(s => new ServiceRow(s,
                        controller.Pids(snapshotConfig, s, ports).OrderBy(pid => pid).ToArray(),
                        s.Ports.Select(port => port + (ports.ContainsKey(port) ? " ●" : " ○")).ToArray())).ToArray();
                });
                if (config != snapshotConfig || IsDisposed) return;
                serviceRows = snapshot;
                if (observeRunning && !busy)
                {
                    foreach (var row in snapshot.Where(row => row.Active))
                        keeper.Mark(row.Service, DateTime.UtcNow);
                    observeRunning = false;
                }
                string query = search.Text.Trim();
                string selected = SelectedRow == null ? "" : SelectedRow.Service.Id;
                int first = grid.FirstDisplayedScrollingRowIndex;
                var rows = snapshot.Where(item =>
                    (item.Service.Name + " " + item.Service.Id + " " + item.Service.Type)
                        .IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                if (!grid.Rows.Cast<DataGridViewRow>().Select(row => ((ServiceRow)row.Tag).Key)
                        .SequenceEqual(rows.Select(row => row.Key)))
                {
                    grid.Rows.Clear();
                    foreach (var item in rows)
                    {
                        int index = grid.Rows.Add(item.Service.Name, item.Service.Type, item.State,
                            item.Pids.Length == 0 ? "—" : string.Join(", ", item.Pids),
                            item.Ports.Length == 0 ? "—" : string.Join("   ", item.Ports));
                        var row = grid.Rows[index];
                        row.Tag = item;
                        row.Cells[3].ToolTipText = item.Pids.Length > 1 ? string.Join(", ", item.Pids) : "";
                        row.Cells[4].ToolTipText = item.Ports.Length > 1 ? string.Join("   ", item.Ports) : "";
                        if (item.Service.Id == selected) grid.CurrentCell = row.Cells[0];
                    }
                    if (first >= 0 && first < grid.Rows.Count)
                        grid.FirstDisplayedScrollingRowIndex = first;
                }
                empty.Text = config.Services.Count == 0 ? "添加服务或导入 config.json 即可开始" : "没有匹配的服务";
                empty.Visible = rows.Length == 0;
                FitServicePanel();
                running.Text = snapshot.Count(row => row.Active).ToString();
                stopped.Text = snapshot.Count(row => !row.Active && row.Service.Enabled).ToString();
                disabled.Text = snapshot.Count(row => !row.Active && !row.Service.Enabled).ToString();
                if (!busy)
                    status.Text = "配置  " + Path.GetFileName(configPath) + "        " +
                        "显示 " + rows.Length + " / " + config.Services.Count + " 项服务        " +
                        (config.KeepAlive ? "保活已开启 · " + keeper.Count + " 项" : "保活已关闭");
                tray.Text = "Dev Launcher · 运行中 " + running.Text + " / " + config.Services.Count;
                UpdateButtons();
                RenderLog();
            }
            catch (Exception error)
            {
                if (!IsDisposed) status.Text = "无法刷新状态：" + error.Message;
            }
            finally { snapshotBusy = false; }
        }

        private ServiceRow SelectedRow
        {
            get { return grid.CurrentRow == null ? null : grid.CurrentRow.Tag as ServiceRow; }
        }

        private void UpdateButtons()
        {
            startAll.Enabled = !busy && config.Services.Any(service => service.Enabled);
            stopAll.Enabled = !busy && (running.Text != "0" || keeper.Count > 0);
            addService.Enabled = !busy;
            grid.InvalidateColumn(grid.Columns["startService"].Index);
            grid.InvalidateColumn(grid.Columns["stopService"].Index);
        }

        private bool CanStop(ServiceRow row) { return row.Active || keeper.Watches(row.Service); }

        private bool CanRunService(ServiceRow row, bool starting)
        {
            return !busy && !editing && row != null &&
                (starting ? row.Service.Enabled && !row.Active : CanStop(row));
        }


        private async Task<bool> RunOperation(IEnumerable<ServiceSpec> services, bool starting, bool interactive = true)
        {
            if (busy || editing || IsDisposed) return false;
            var targets = services.Where(service => !starting || service.Enabled).ToArray();
            if (targets.Length == 0) return true;
            busy = true;
            status.Text = starting ? "正在启动服务…" : "正在停止服务…";
            UpdateButtons();
            var current = config;
            var failures = new List<string>();
            if (!starting)
            {
                foreach (var service in targets)
                {
                    keeper.Unmark(service);
                    if (startingPanel) suppressedStartup.Add(service.Id);
                }
            }
            try
            {
                foreach (var service in targets)
                {
                    try
                    {
                        if (starting)
                        {
                            await Task.Run(() => controller.StartAsync(current, service));
                            keeper.Mark(service, DateTime.UtcNow);
                        }
                        else await Task.Run(() => controller.StopAsync(current, service));
                    }
                    catch (Exception error)
                    {
                        string detail = service.Name + "：" + error.Message;
                        failures.Add(detail);
                        controller.WriteLog(current, "main", detail, true);
                    }
                }
            }
            finally
            {
                busy = false;
                if (!IsDisposed) UpdateButtons();
            }
            await RefreshState();
            if (interactive && failures.Count > 0 && !IsDisposed)
            {
                if (!Visible) RestoreWindow();
                MessageBox.Show(this, string.Join(Environment.NewLine, failures), "部分服务操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return failures.Count == 0;
        }

        private async void Import()
        {
            if (busy) return;
            editing = true;
            try
            {
                using (var picker = new OpenFileDialog { Filter = "JSON 配置文件 (*.json)|*.json", Title = "导入配置" })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    TryAction(() => ImportFile(picker.FileName));
                }
            }
            finally { editing = false; }
            await RefreshState();
        }

        internal void ImportFile(string path)
        {
            var loaded = LauncherConfig.Read(path, config.BaseDirectory);
            CommitConfig(loaded);
            controller.WriteLog(config, "main", "已导入 " + config.Services.Count + " 项服务");
        }

        private void Export()
        {
            using (var picker = new SaveFileDialog { Filter = "JSON 配置文件 (*.json)|*.json",
                FileName = "config.json", Title = "导出配置" })
            {
                if (picker.ShowDialog(this) == DialogResult.OK)
                    TryAction(() => config.Save(picker.FileName));
            }
        }

        private void RebuildFilters()
        {
            loadingFilters = true;
            filter.Items.Clear();
            filter.Items.Add("全部日志");
            filter.Items.Add("面板日志");
            foreach (var service in config.Services)
                filter.Items.Add(service.Name == service.Id ? service.Name : service.Name + "  [" + service.Id + "]");
            int widest = filter.Items.Cast<string>().Max(name => TextRenderer.MeasureText(name, filter.Font).Width);
            filter.DropDownWidth = Math.Max(filter.Width, Math.Min(LauncherTheme.Pixels(360), widest + LauncherTheme.Pixels(24)));
            filter.SelectedIndex = 0;
            loadingFilters = false;
            RenderLog(true);
        }

        private void RenderLog(bool reset = false)
        {
            int selected = filter.SelectedIndex;
            string id = selected == 1 ? "main" : selected > 1 ? config.Services[selected - 2].Id : "";
            var records = controller.ReadLog().Where(line => id.Length == 0 || line.Source == id).ToArray();
            if (!reset && records.SequenceEqual(displayed)) return;
            int selectionStart = log.SelectionStart;
            int selectionLength = log.SelectionLength;
            Point scroll = new Point();
            if (!follow.Checked && log.IsHandleCreated)
                SendMessage(log.Handle, 0x04DD, IntPtr.Zero, ref scroll);  // EM_GETSCROLLPOS
            if (reset || records.Length < displayed.Length ||
                !records.Take(displayed.Length).SequenceEqual(displayed))
            {
                log.Clear();
                displayed = new LogLine[0];
            }
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            foreach (var entry in records.Skip(displayed.Length))
            {
                log.SelectionColor = LauncherTheme.ConsoleMuted;
                log.AppendText(entry.Time.ToString("HH:mm:ss") + "   ");
                log.SelectionColor = ColorTranslator.FromHtml("#82BCFF");
                log.AppendText("[" + entry.Source + "]   ");
                log.SelectionColor = entry.Error ? ColorTranslator.FromHtml("#FFABB2") : log.ForeColor;
                log.AppendText(entry.Message + Environment.NewLine);
            }
            displayed = records;
            if (follow.Checked)
                log.ScrollToCaret();
            else if (log.IsHandleCreated)
            {
                log.Select(Math.Min(selectionStart, log.TextLength),
                    Math.Min(selectionLength, Math.Max(0, log.TextLength - selectionStart)));
                SendMessage(log.Handle, 0x04DE, IntPtr.Zero, ref scroll);  // EM_SETSCROLLPOS
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr unused, ref Point point);

        [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetCueBanner(IntPtr window, int message, IntPtr showOnFocus, string text);

        private void TryAction(Action action)
        {
            try { action(); }
            catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void OpenSelected(Func<ServiceSpec, string> path)
        {
            var row = SelectedRow;
            if (row != null) TryAction(() => Open(path(row.Service)));
        }

        private static void Open(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException("指定的文件或目录不存在：" + path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private void HideToTray()
        {
            if (tray.EnsureRegistered())
            {
                trayFailureReported = false;
                Hide();
                return;
            }
            MinimizeToTaskbar();
            ReportTrayUnavailable();
        }

        private void MinimizeToTaskbar()
        {
            WindowState = FormWindowState.Minimized;
            if (!Visible) Show();
        }

        private void ReportTrayUnavailable()
        {
            if (trayFailureReported) return;
            trayFailureReported = true;
            int error = tray.LastRegistrationError;
            string detail = error == 5 ? "（Windows 拒绝访问，错误 5）。可将 EXE 复制到普通用户目录后运行。" :
                error == 0 ? "。" : "（Windows 错误 " + error + "）。";
            controller.WriteLog(config, "main", "Windows 通知区域暂不可用" + detail +
                "可通过任务栏或再次运行 EXE 打开面板。");
            RenderLog();
        }

        private void RestoreWindow() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }

        private static FlowLayoutPanel Flow(FlowDirection direction)
        {
            return new FlowLayoutPanel { FlowDirection = direction, WrapContents = false,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        }

        private static FlowLayoutPanel Actions(Color background)
        {
            var actions = Flow(FlowDirection.RightToLeft);
            actions.Dock = DockStyle.Right;
            actions.AutoSize = true;
            actions.BackColor = background;
            return actions;
        }

        private static Button ActionButton(string text, Action action, Color? fill = null, Color? ink = null)
        {
            return new LauncherTheme.CommandButton(text, action, fill, ink);
        }

        private static void DrawBorder(object sender, PaintEventArgs args)
        {
            var bounds = ((Control)sender).ClientRectangle;
            if (bounds.Width <= 1 || bounds.Height <= 1) return;
            using (var pen = new Pen(LauncherTheme.Border))
                args.Graphics.DrawRectangle(pen, 0, 0, bounds.Width - 1, bounds.Height - 1);
        }

        private static void DrawDivider(Control control, PaintEventArgs args, int y)
        {
            if (y < 0) return;
            using (var pen = new Pen(LauncherTheme.Border))
                args.Graphics.DrawLine(pen, 0, y, control.Width, y);
        }

        private static Panel Toolbar(string text)
        {
            var bar = new Panel { Dock = DockStyle.Top, Height = 41, Padding = new Padding(10, 4, 9, 4),
                BackColor = Color.White };
            var font = new Font(LauncherTheme.UiFont, 11, FontStyle.Bold);
            bar.Controls.Add(new Label { Text = text, Dock = DockStyle.Left,
                Width = LauncherTheme.LogicalPixels(TextRenderer.MeasureText(text, font).Width) + 8, Font = font,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = LauncherTheme.Ink });
            return bar;
        }


        private sealed class ServiceRow
        {
            internal readonly ServiceSpec Service;
            internal readonly int[] Pids;
            internal readonly string[] Ports;
            internal ServiceRow(ServiceSpec service, int[] pids, string[] ports)
            { Service = service; Pids = pids; Ports = ports; }
            internal bool Active { get { return Pids.Length > 0; } }
            internal string State { get { return Active ? "运行中" : Service.Enabled ? "已停止" : "已禁用"; } }
            internal string Key { get { return Service.Id + "|" + State + "|" +
                string.Join(",", Pids) + "|" + string.Join(",", Ports); } }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.FirstOrDefault() == "--watchdog")
            {
                PanelGuard.Watch(args);
                return;
            }
            bool login = args.Contains("--startup");
            int retries = 0;
            if (args.Length >= 2 && args[0] == "--recovered") int.TryParse(args[1], out retries);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string path = Path.Combine(directory, "config.winforms.json");
            bool acquired;
            string identity = path.ToUpperInvariant();
            using (var hash = System.Security.Cryptography.SHA256.Create())
                identity = Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity)))
                    .Replace('/', '_');
            using (var mutex = new System.Threading.Mutex(true, @"Local\DevLauncher.WinForms." + identity, out acquired))
            {
                if (!acquired)
                {
                    if (!login && retries == 0 && !NotificationAreaIcon.RequestRestore(identity))
                        MessageBox.Show("面板已在运行。请从任务栏或右下角「^」托盘菜单打开。", "Dev Launcher");
                    return;
                }
                MainForm window = null;
                try
                {
                    var config = File.Exists(path) ? LauncherConfig.Read(path, directory) : LauncherConfig.Empty(directory);
                    window = new MainForm(path, config, login, retries, identity);
                    Application.Run(window);
                }
                catch (Exception error)
                {
                    PanelGuard.WriteDiagnostic(error.ToString());
                    if (!login && retries == 0 && (window == null || !window.GuardRunning))
                        MessageBox.Show(error.Message, "Dev Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}
