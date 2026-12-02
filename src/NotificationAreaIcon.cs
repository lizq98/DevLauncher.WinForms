using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DevLauncher.WinForms
{
    internal sealed class NotificationAreaIcon : NativeWindow, IDisposable
    {
        private const int Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
        private const uint IconFlags = 0x01 | 0x02 | 0x04 | 0x80; // NIF_MESSAGE, NIF_ICON, NIF_TIP, NIF_SHOWTIP
        private const int NotifyMessage = 0x8001, RestoreMessage = 0x8002;
        private const int IconId = 1, ContextMenu = 0x007B, LeftUp = 0x0202, RightUp = 0x0205;
        private const int Select = 0x0400, KeySelect = 0x0401;
        private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private readonly Timer retry = new Timer { Interval = 200 };
        private readonly Icon icon;
        private readonly Action restore;
        private readonly ContextMenuStrip menu;
        private string text = "Dev Launcher · WinForms";
        private int attempts;
        private bool registered, version4;

        internal event Action Unavailable;
        internal int LastRegistrationError { get; private set; }

        internal NotificationAreaIcon(string identity, Icon icon, ContextMenuStrip menu, Action restore)
        {
            this.icon = icon ?? SystemIcons.Application;
            this.menu = menu;
            this.restore = restore;
            CreateHandle(new CreateParams { Caption = WindowName(identity) });
            retry.Tick += (sender, args) =>
            {
                attempts++;
                if (Register()) retry.Stop();
                else if (attempts >= 15)
                {
                    retry.Stop();
                    if (Unavailable != null) Unavailable();
                }
            };
            menu.Closed += OnMenuClosed;
        }

        private static string WindowName(string identity) { return "DevLauncher.WinForms.Tray." + identity; }

        internal static bool RequestRestore(string identity)
        {
            IntPtr window = FindWindow(null, WindowName(identity));
            if (window == IntPtr.Zero) return false;
            uint process;
            GetWindowThreadProcessId(window, out process);
            if (process != 0) AllowSetForegroundWindow(process);
            return PostMessage(window, RestoreMessage, IntPtr.Zero, IntPtr.Zero);
        }

        internal bool EnsureRegistered()
        {
            if (Handle == IntPtr.Zero) return false;
            if (registered && Send(Modify)) return true;
            registered = false;
            if (Register())
            {
                retry.Stop();
                return true;
            }
            if (!retry.Enabled)
            {
                attempts = 0;
                retry.Start();
            }
            return false;
        }

        internal string Text
        {
            set
            {
                if (text == value) return;
                text = value;
                if (registered) EnsureRegistered();
            }
        }

        private bool Register()
        {
            ClearLastError(0);
            registered = Send(Add);
            LastRegistrationError = registered ? 0 : Marshal.GetLastWin32Error();
            if (registered) version4 = Send(SetVersion, 4);
            return registered;
        }

        private bool Send(int command, uint version = 0)
        {
            var data = new IconData
            {
                Size = Marshal.SizeOf(typeof(IconData)),
                Window = Handle,
                Id = IconId,
                Flags = command == Add || command == Modify ? IconFlags : 0u,
                Callback = NotifyMessage,
                Icon = icon.Handle,
                Tip = text.Length < 128 ? text : text.Substring(0, 127),
                Version = version
            };
            return Shell_NotifyIcon(command, ref data);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == RestoreMessage)
            {
                restore();
                return;
            }
            if (message.Msg == TaskbarCreated && TaskbarCreated != 0)
            {
                retry.Stop();
                registered = false;
                EnsureRegistered();
                return;
            }
            if (message.Msg == NotifyMessage)
            {
                int code = (int)(message.LParam.ToInt64() & 0xffff);
                long id = version4 ? (message.LParam.ToInt64() >> 16) & 0xffff : message.WParam.ToInt64();
                if (id != IconId) return;
                if (code == LeftUp || code == Select || code == KeySelect) restore();
                if (code == (version4 ? ContextMenu : RightUp))
                {
                    SetForegroundWindow(Handle);
                    menu.Show(Cursor.Position);
                }
                return;
            }
            base.WndProc(ref message);
        }

        private void OnMenuClosed(object sender, ToolStripDropDownClosedEventArgs args)
        {
            if (Handle == IntPtr.Zero) return;
            PostMessage(Handle, 0, IntPtr.Zero, IntPtr.Zero);
            if (registered && args.CloseReason != ToolStripDropDownCloseReason.ItemClicked) Send(SetFocus);
        }

        public void Dispose()
        {
            retry.Dispose();
            menu.Closed -= OnMenuClosed;
            if (Handle == IntPtr.Zero) return;
            if (registered) Send(Delete);
            registered = false;
            DestroyHandle();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct IconData
        {
            internal int Size;
            internal IntPtr Window;
            internal uint Id, Flags, Callback;
            internal IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
            internal uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
            internal uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
            internal uint InfoFlags;
            internal Guid Guid;
            internal IntPtr BalloonIcon;
        }

        [DllImport("kernel32.dll", EntryPoint = "SetLastError", ExactSpelling = true)]
        private static extern void ClearLastError(uint error);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW",
            ExactSpelling = true, SetLastError = true)]
        private static extern bool Shell_NotifyIcon(int command, ref IconData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string caption);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(uint process);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
