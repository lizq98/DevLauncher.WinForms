using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DevLauncher.WinForms
{
    internal static class LauncherTheme
    {
        internal static readonly FontFamily UiFont = FindUiFont();
        internal const float UiFontSize = 9f;
        private static readonly float DisplayScale = GetDisplayScale();
        internal static readonly Color Ink = ColorTranslator.FromHtml("#182337");
        internal static readonly Color Muted = ColorTranslator.FromHtml("#52647B");
        internal static readonly Color Canvas = ColorTranslator.FromHtml("#F1F4F8");
        internal static readonly Color Field = ColorTranslator.FromHtml("#F0F4F8");
        internal static readonly Color AlternateRow = ColorTranslator.FromHtml("#FAFCFE");
        internal static readonly Color BlueTint = ColorTranslator.FromHtml("#E8F0FD");
        internal static readonly Color GreenTint = ColorTranslator.FromHtml("#E5F5ED");
        internal static readonly Color AmberTint = ColorTranslator.FromHtml("#FFF1DC");
        internal static readonly Color RedTint = ColorTranslator.FromHtml("#FCEBED");
        internal static readonly Color Border = ColorTranslator.FromHtml("#DDE5EF");
        internal static readonly Color Blue = ColorTranslator.FromHtml("#2358C5");
        internal static readonly Color Green = ColorTranslator.FromHtml("#136A50");
        internal static readonly Color Amber = ColorTranslator.FromHtml("#87521A");
        internal static readonly Color Red = ColorTranslator.FromHtml("#A13248");
        internal static readonly Color Console = ColorTranslator.FromHtml("#101A2B");
        internal static readonly Color ConsoleText = ColorTranslator.FromHtml("#E4EDF9");
        internal static readonly Color ConsoleMuted = ColorTranslator.FromHtml("#ADC0D9");

        private static FontFamily FindUiFont()
        {
            foreach (string name in new[] { "Microsoft YaHei UI", "Microsoft JhengHei UI" })
            {
                try { return new FontFamily(name); }
                catch (ArgumentException) { }
            }
            return SystemFonts.MessageBoxFont.FontFamily;
        }

        private static float GetDisplayScale()
        {
            using (var graphics = Graphics.FromHwnd(IntPtr.Zero))
                return graphics.DpiX / 96f;
        }

        internal static int Pixels(int logicalPixels)
        {
            return (int)Math.Round(logicalPixels * DisplayScale);
        }

        internal static int LogicalPixels(int devicePixels)
        {
            return (int)Math.Ceiling(devicePixels / DisplayScale);
        }

        internal static GraphicsPath RoundRectangle(Rectangle bounds, int radius)
        {
            int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            var path = new GraphicsPath();
            if (diameter < 2)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillPill(Graphics graphics, Rectangle bounds, Color color)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var mode = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundRectangle(bounds, bounds.Height / 2))
            using (var brush = new SolidBrush(color))
                graphics.FillPath(brush, path);
            graphics.SmoothingMode = mode;
        }


        internal sealed class StatusBadge : Control
        {
            private const TextFormatFlags MeasureFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            private readonly string caption;
            private readonly Color tint;

            internal StatusBadge(string caption, Color ink, Color tint)
            {
                this.caption = caption;
                this.tint = tint;
                ForeColor = ink;
                AccessibleRole = AccessibleRole.StaticText;
                AutoSize = true;
                Margin = new Padding(0, 3, 6, 0);
                Text = "0";
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer, true);
            }

            private string DisplayText { get { return caption + "  " + Text; } }

            public override Size GetPreferredSize(Size proposedSize)
            {
                var measured = TextRenderer.MeasureText(DisplayText, Font, Size.Empty, MeasureFlags);
                return new Size(measured.Width + Pixels(27), Math.Max(Pixels(25), measured.Height + Pixels(4)));
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                AccessibleName = DisplayText;
                if (Parent != null) Parent.PerformLayout(this, "PreferredSize");
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                FillPill(e.Graphics, Rectangle.Inflate(ClientRectangle, 0, -1), tint);
                int dot = Pixels(5);
                using (var brush = new SolidBrush(ForeColor))
                    e.Graphics.FillEllipse(brush, Pixels(7), (Height - dot) / 2, dot, dot);
                var textBounds = new Rectangle(Pixels(17), 0, Math.Max(0, Width - Pixels(22)), Height);
                TextRenderer.DrawText(e.Graphics, DisplayText, Font, textBounds, ForeColor,
                    MeasureFlags | TextFormatFlags.VerticalCenter);
            }
        }


        internal sealed class CommandButton : Button
        {
            private bool hover;
            private bool pressed;

            internal CommandButton(string text, Action action, Color? fill, Color? ink)
            {
                Text = text;
                AutoSize = true;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
                MinimumSize = new Size(0, 28);
                Padding = new Padding(8, 2, 8, 2);
                Margin = new Padding(5, 2, 0, 2);
                BackColor = fill ?? Field;
                ForeColor = ink ?? Ink;
                if (action != null) Click += (sender, args) => action();
            }

            public override Size GetPreferredSize(Size proposedSize)
            {
                var textSize = TextRenderer.MeasureText(Text, Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                return new Size(textSize.Width + Padding.Horizontal + Pixels(8),
                    Math.Max(MinimumSize.Height, textSize.Height + Padding.Vertical + Pixels(4)));
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hover = false;
                pressed = false;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                pressed = e.Button == MouseButtons.Left;
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                pressed = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent == null ? SystemColors.Control : Parent.BackColor);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color fill = !Enabled ? Field :
                    pressed ? ControlPaint.Dark(BackColor, .18f) :
                    hover ? ControlPaint.Light(BackColor, .13f) : BackColor;
                var bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
                if (bounds.Width < 1 || bounds.Height < 1) return;
                using (var path = RoundRectangle(bounds, Math.Max(5, Height / 6)))
                using (var brush = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(brush, path);
                    if (Focused && ShowFocusCues)
                        using (var ring = new Pen(BackColor == Blue ? Color.White : Blue,
                            1.5f * DisplayScale))
                            e.Graphics.DrawPath(ring, path);
                }
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                    Enabled ? ForeColor : ColorTranslator.FromHtml("#65748A"),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }
}
