using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    // Keep the borderless title bar. The maximized window respects the taskbar,
    // F11 uses the current monitor, and Esc returns to the preceding window mode.
    internal class DesktopWindow : AppWindow
    {
        enum DisplayMode
        {
            Normal, Maximized, Full
        }
        DisplayMode mode, previous;
        Rectangle normalBounds;
        readonly AppButton minimize, maximize, fullScreen, close;
        protected int TitleHeight
        {
            get
            {
                return Math.Min(72, Math.Max(54, (int)(ClientSize.Height / scale * .096f)));
            }
        }
        protected override int DragHeight
        {
            get
            {
                return mode == DisplayMode.Normal ? TitleHeight : 0;
            }
        }
        protected int WindowButtonLeft
        {
            get
            {
                return fullScreen.Left;
            }
        }
        protected DesktopWindow() : base(760, 812, Theme.Scale(620, 644))
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Px(620), Px(644));
            ClientSize = new Size(Math.Min(Px(760), area.Width - 16), Math.Min(Px(812), area.Height - 16));
            minimize = ButtonAt("", 0, 0, 40, 38, Hide, Surface.Bare, Glyph.Minimize);
            maximize = ButtonAt("", 0, 0, 40, 38, ToggleMaximize, Surface.Bare, Glyph.Maximize);
            fullScreen = ButtonAt("", 0, 0, 40, 38, ToggleFull, Surface.Bare, Glyph.Expand);
            close = ButtonAt("", 0, 0, 40, 38, Hide, Surface.Close, Glyph.Close);
            fullScreen.TabIndex = 21;
            minimize.TabIndex = 22;
            maximize.TabIndex = 23;
            close.TabIndex = 24;
            minimize.AccessibleName = "Свернуть в трей";
            close.AccessibleName = "Закрыть в трей";
            UpdateGlyphs();
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        }
        protected virtual void Hint(Control c, string label)
        {
            c.AccessibleName = label;
        }
        protected void WindowHints()
        {
            Hint(minimize, minimize.AccessibleName);
            Hint(close, close.AccessibleName);
            Hint(maximize, maximize.AccessibleName);
            Hint(fullScreen, fullScreen.AccessibleName);
        }
        void UpdateGlyphs()
        {
            bool wide = mode == DisplayMode.Maximized, full = mode == DisplayMode.Full;
            maximize.IconGlyph = wide ? Glyph.Restore : Glyph.Maximize;
            maximize.AccessibleName = wide ? "Вернуть размер окна" : "Развернуть";
            fullScreen.IconGlyph = full ? Glyph.Collapse : Glyph.Expand;
            fullScreen.AccessibleName = full ? "Выйти из полноэкранного режима (Esc)" : "На весь экран (F11)";
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (close == null)
                return;
            int end = ClientSize.Width - Px(16), y = (Px(TitleHeight) - Px(38)) / 2;
            close.SetBounds(end - Px(40), y, Px(40), Px(38));
            maximize.SetBounds(end - Px(82), y, Px(40), Px(38));
            minimize.SetBounds(end - Px(124), y, Px(40), Px(38));
            fullScreen.SetBounds(end - Px(182), y, Px(40), Px(38));
        }
        protected void RestoreFromTray()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            if (mode != DisplayMode.Normal)
                SizeToMonitor();
            else
                Bounds = VisibleBounds(Bounds);
        }
        Rectangle VisibleBounds(Rectangle target)
        {
            var area = Screen.FromRectangle(target).WorkingArea;
            target.Width = Math.Min(target.Width, area.Width);
            target.Height = Math.Min(target.Height, area.Height);
            target.X = Math.Min(area.Right - target.Width, Math.Max(area.Left, target.X));
            target.Y = Math.Min(area.Bottom - target.Height, Math.Max(area.Top, target.Y));
            return target;
        }
        void SizeToMonitor()
        {
            var screen = Screen.FromControl(this);
            Bounds = mode == DisplayMode.Full ? screen.Bounds : screen.WorkingArea;
        }
        void SetMode(DisplayMode next)
        {
            if (mode == next)
                return;
            if (mode == DisplayMode.Normal)
                normalBounds = Bounds;
            mode = next;
            if (mode == DisplayMode.Normal)
                Bounds = VisibleBounds(normalBounds);
            else
                SizeToMonitor();
            UpdateGlyphs();
            WindowHints();
            Invalidate(true);
        }
        void ToggleMaximize()
        {
            SetMode(mode == DisplayMode.Maximized ? DisplayMode.Normal : DisplayMode.Maximized);
        }
        void ToggleFull()
        {
            if (mode == DisplayMode.Full)
                SetMode(previous);
            else
            {
                previous = mode;
                SetMode(DisplayMode.Full);
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == Keys.F11 || (keys == Keys.Escape && mode == DisplayMode.Full))
            {
                ToggleFull();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y < Px(TitleHeight) && mode != DisplayMode.Normal)
            {
                if (mode == DisplayMode.Full)
                    ToggleFull();
                else
                    ToggleMaximize();
                return;
            }
            base.OnMouseDoubleClick(e);
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, WM_NCLBUTTONDBLCLK = 0xA3, WM_DISPLAYCHANGE = 0x7e;
            if (m.Msg == WM_NCLBUTTONDBLCLK && m.WParam == (IntPtr)2 && maximize != null)
            {
                ToggleMaximize();
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (close == null)
                return;
            if (m.Msg == WM_DISPLAYCHANGE && WindowState == FormWindowState.Normal)
            {
                if (mode == DisplayMode.Normal)
                    Bounds = VisibleBounds(Bounds);
                else
                    SizeToMonitor();
            }
            if (m.Msg != WM_NCHITTEST || mode != DisplayMode.Normal)
                return;
            var point = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
            if (!ClientRectangle.Contains(point))
                return;
            int margin = Px(7);
            bool left = point.X < margin, right = point.X >= Width - margin;
            bool top = point.Y < margin, bottom = point.Y >= Height - margin;
            // Windows hit test values HTLEFT..HTBOTTOMRIGHT.
            if (top)
                m.Result = (IntPtr)(left ? 13 : right ? 14 : 12);
            else if (bottom)
                m.Result = (IntPtr)(left ? 16 : right ? 17 : 15);
            else if (left || right)
                m.Result = (IntPtr)(left ? 10 : 11);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int x = minimize.Left - Px(9), y = Px(TitleHeight / 2f);
            Theme.Line(e.Graphics, Theme.Stroke, x, y - Px(10), x, y + Px(10), Math.Max(1f, scale));
        }
    }
}
