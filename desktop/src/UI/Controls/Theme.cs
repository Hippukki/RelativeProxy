using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal enum Glyph
    {
        None, Logo, Minimize, Close, Info, Server, Port, User, Key, Eye, EyeOff,
        Lock, Edit, Remove, Pulse, Power, Shield, Undo, Warn, Done, File, Copy, Folder,
        Maximize, Restore, Expand, Collapse, Globe, Pin, Signal, Apps, Routes, Plus, Left, Right
    }
    internal enum Surface
    {
        Main, Secondary, Bare, Choice, ChoiceOn, Danger, Caution, Close
    }

    internal static class Theme
    {
        public static readonly Color Ink = Rgb(12, 18, 30), Box = Rgb(20, 29, 44), Raised = Rgb(30, 43, 61),
            Stroke = Rgb(47, 62, 81), Text = Rgb(244, 248, 255), Soft = Rgb(189, 203, 222), Hint = Rgb(143, 161, 185),
            Mint = Rgb(64, 238, 197), Deep = Rgb(4, 45, 43), Amber = Rgb(255, 191, 110), Rose = Rgb(255, 134, 148),
            Sky = Rgb(112, 187, 255);
        public static Color Rgb(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }
        public static Color Mix(Color a, Color b, float t)
        {
            return Rgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        public static Font Font(float size, bool bold = false)
        {
            return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        public static float Scale(int width, int height)
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Min(g.DpiX / 96f, Math.Min((area.Width - 16) / (float)width, (area.Height - 16) / (float)height));
        }
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(Math.Min(r.Width, r.Height), radius * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        // GDI+ centers the stroke on the path. Account for the last pixel on both axes.
        public static RectangleF Frame(int w, int h, float stroke)
        {
            float m = (1 + Math.Max(1f, stroke)) / 2;
            return new RectangleF(m, m, Math.Max(1, w - 1 - 2 * m), Math.Max(1, h - 1 - 2 * m));
        }
        public static void Rect(Graphics g, RectangleF r, float radius, Color fill, Color border, float stroke = 1f)
        {
            using (var path = Round(r, radius))
            {
                if (fill.A > 0)
                    using (var b = new SolidBrush(fill))
                        g.FillPath(b, path);
                if (border.A > 0)
                    using (var p = new Pen(border, stroke))
                        g.DrawPath(p, path);
            }
        }
        public static void Circle(Graphics g, float x, float y, float radius, Color color)
        {
            using (var b = new SolidBrush(color))
                g.FillEllipse(b, x - radius, y - radius, 2 * radius, 2 * radius);
        }
        public static void Line(Graphics g, Color c, float x, float y, float x2, float y2, float weight = 1f)
        {
            using (var p = new Pen(c, weight))
                g.DrawLine(p, x, y, x2, y2);
        }
        public const TextFormatFlags Base = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        public const TextFormatFlags Row = Base | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags Wrap = Base | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;
        public static void Write(Graphics g, string value, Rectangle bounds, Color c, float size, bool bold = false, TextFormatFlags flags = Row)
        {
            using (var f = Font(size, bold))
                TextRenderer.DrawText(g, value, f, bounds, c, flags);
        }
        public static float FittedSize(Graphics g, string value, int width, float size, float min, bool bold = true)
        {
            using (var f = Font(size, bold))
            {
                int measured = TextRenderer.MeasureText(g, value, f, Size.Empty, Base | TextFormatFlags.SingleLine).Width;
                return measured <= width ? size : Math.Max(min, size * (width - 2f) / measured);
            }
        }
        public static void Symbol(Graphics g, Glyph glyph, float cx, float cy, float size, Color color)
        {
            if (glyph == Glyph.None)
                return;
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx - size / 2f, cy - size / 2f);
            g.ScaleTransform(size / 24f, size / 24f);
            using (var p = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                Action<float, float, float, float> line = (x, y, x2, y2) => g.DrawLine(p, x, y, x2, y2);
                Action<float, float, float, float> box = (x, y, w, h) => Rect(g, new RectangleF(x, y, w, h), 2, Color.Transparent, color, 1.8f);
                switch (glyph)
                {
                    case Glyph.Logo:
                        p.Width = 2.8f;
                        line(3, 19, 9, 19);
                        g.DrawArc(p, 6, 13, 6, 6, 0, 90);
                        line(12, 16, 12, 8);
                        g.DrawArc(p, 12, 5, 6, 6, 180, 90);
                        line(15, 5, 21, 5);
                        Circle(g, 3, 19, 2.9f, color);
                        Circle(g, 21, 5, 2.9f, color);
                        Rect(g, new RectangleF(8.5f, 8.5f, 7, 7), 1.6f, Mint, Color.Transparent);
                        break;
                    case Glyph.Apps:
                        box(3, 3, 7, 7);
                        box(14, 3, 7, 7);
                        box(3, 14, 7, 7);
                        box(14, 14, 7, 7);
                        break;
                    case Glyph.Plus:
                        line(4, 12, 20, 12);
                        line(12, 4, 12, 20);
                        break;
                    case Glyph.Left:
                        line(20, 12, 4, 12);
                        line(10, 6, 4, 12);
                        line(10, 18, 4, 12);
                        break;
                    case Glyph.Right:
                        line(4, 12, 20, 12);
                        line(14, 6, 20, 12);
                        line(14, 18, 20, 12);
                        break;
                    case Glyph.Routes:
                        line(3, 18, 7, 18);
                        line(7, 18, 16, 6);
                        line(16, 6, 21, 6);
                        line(17, 2, 21, 6);
                        line(21, 6, 17, 10);
                        line(3, 6, 7, 6);
                        line(7, 6, 9, 9);
                        line(15, 15, 17, 18);
                        line(17, 18, 21, 18);
                        line(17, 14, 21, 18);
                        line(21, 18, 17, 22);
                        break;
                    case Glyph.Minimize:
                        line(5, 12, 19, 12);
                        break;
                    case Glyph.Maximize:
                        box(4, 4, 16, 16);
                        break;
                    case Glyph.Restore:
                        box(4, 8, 12, 12);
                        line(8, 5, 8, 4);
                        line(8, 4, 20, 4);
                        line(20, 4, 20, 16);
                        line(20, 16, 19, 16);
                        break;
                    case Glyph.Expand:
                    case Glyph.Collapse:
                        int outer = glyph == Glyph.Expand ? 3 : 9, inner = 12 - outer;
                        foreach (int x in new[] { outer, 24 - outer })
                            foreach (int y in new[] { outer, 24 - outer })
                            {
                                line(x, y, x < 12 ? inner : 24 - inner, y);
                                line(x, y, x, y < 12 ? inner : 24 - inner);
                            }
                        break;
                    case Glyph.Globe:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        g.DrawEllipse(p, 8, 2, 8, 20);
                        line(2, 12, 22, 12);
                        break;
                    case Glyph.Pin:
                        g.DrawEllipse(p, 9, 7, 6, 6);
                        g.DrawBezier(p, 12, 22, 8, 18, 4, 15, 4, 10);
                        g.DrawArc(p, 4, 2, 16, 16, 180, 180);
                        g.DrawBezier(p, 20, 10, 20, 15, 16, 18, 12, 22);
                        break;
                    case Glyph.Signal:
                        p.Width = 2.7f;
                        for (int i = 0; i < 4; i++)
                            line(4 + 5 * i, 19, 4 + 5 * i, 16 - i * 4);
                        break;
                    case Glyph.Close:
                        line(5, 5, 19, 19);
                        line(5, 19, 19, 5);
                        break;
                    case Glyph.Info:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(12, 11, 12, 16);
                        Circle(g, 12, 7.5f, 1.2f, color);
                        break;
                    case Glyph.Server:
                        box(2, 3, 20, 7);
                        box(2, 14, 20, 7);
                        Circle(g, 6, 6.5f, 1, color);
                        Circle(g, 6, 17.5f, 1, color);
                        break;
                    case Glyph.Port:
                        line(10, 3, 6, 21);
                        line(18, 3, 14, 21);
                        line(4, 8, 21, 8);
                        line(3, 16, 20, 16);
                        break;
                    case Glyph.User:
                        g.DrawEllipse(p, 8, 3, 8, 8);
                        g.DrawArc(p, 4, 14, 16, 12, 180, 180);
                        break;
                    case Glyph.Key:
                        g.DrawEllipse(p, 12, 2, 10, 10);
                        line(13, 11, 3, 21);
                        line(4, 20, 7, 23);
                        line(8, 16, 10, 18);
                        break;
                    case Glyph.Eye:
                    case Glyph.EyeOff:
                        g.DrawBezier(p, 1.5f, 12, 7, 2, 17, 2, 22.5f, 12);
                        g.DrawBezier(p, 1.5f, 12, 7, 22, 17, 22, 22.5f, 12);
                        g.DrawEllipse(p, 9, 9, 6, 6);
                        if (glyph == Glyph.EyeOff)
                        {
                            using (var clear = new Pen(Box, 4))
                                g.DrawLine(clear, 3, 2, 22, 21);
                            line(3, 3, 21, 21);
                        }
                        break;
                    case Glyph.Lock:
                        box(5, 10, 14, 11);
                        g.DrawArc(p, 8, 2, 8, 8, 180, 180);
                        line(8, 6, 8, 10);
                        line(16, 6, 16, 10);
                        line(12, 14, 12, 17);
                        break;
                    case Glyph.Edit:
                        g.DrawPolygon(p, new[] { new Point(3, 21), new Point(4, 16), new Point(17, 3), new Point(21, 7), new Point(8, 20) });
                        line(14, 6, 18, 10);
                        break;
                    case Glyph.Remove:
                        line(3, 6, 21, 6);
                        line(9, 3, 15, 3);
                        line(5, 6, 6, 21);
                        line(6, 21, 18, 21);
                        line(18, 21, 19, 6);
                        line(10, 10, 10, 17);
                        line(14, 10, 14, 17);
                        break;
                    case Glyph.Pulse:
                        g.DrawLines(p, new[] { new Point(1, 12), new Point(6, 12), new Point(10, 3), new Point(14, 21), new Point(18, 12), new Point(23, 12) });
                        break;
                    case Glyph.Power:
                        p.Width = 2.25f;
                        line(12, 2, 12, 11);
                        g.DrawArc(p, 3, 3, 18, 18, -48, 276);
                        break;
                    case Glyph.Shield:
                        g.DrawLines(p, new[] { new Point(3, 11), new Point(3, 6), new Point(12, 2), new Point(21, 6), new Point(21, 11) });
                        g.DrawBezier(p, 3, 11, 3, 16, 7, 20, 12, 22);
                        g.DrawBezier(p, 21, 11, 21, 16, 17, 20, 12, 22);
                        line(8, 12, 11, 15);
                        line(11, 15, 16, 9);
                        break;
                    case Glyph.Undo:
                        g.DrawArc(p, 3, 3, 18, 18, -155, 286);
                        line(3, 3, 3, 9);
                        line(3, 9, 9, 9);
                        break;
                    case Glyph.Warn:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(12, 7, 12, 13);
                        Circle(g, 12, 17, 1.2f, color);
                        break;
                    case Glyph.Done:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(7, 12, 11, 16);
                        line(11, 16, 17, 9);
                        break;
                    case Glyph.File:
                        box(4, 2, 16, 20);
                        line(8, 7, 16, 7);
                        line(8, 12, 16, 12);
                        line(8, 17, 13, 17);
                        break;
                    case Glyph.Copy:
                        box(8, 8, 13, 13);
                        line(16, 4, 16, 2);
                        line(16, 2, 2, 2);
                        line(2, 2, 2, 16);
                        line(2, 16, 4, 16);
                        break;
                    case Glyph.Folder:
                        g.DrawPolygon(p, new[] { new Point(2, 4), new Point(9, 4), new Point(12, 7), new Point(22, 7), new Point(22, 20), new Point(2, 20) });
                        line(2, 10, 22, 10);
                        break;
                }
            }
            g.Restore(saved);
        }
    }

    // Borderless client area. Windows still handles mouse capture, dragging and Alt+F4.
    internal class AppWindow : Form
    {
        protected readonly float scale;
        protected int Px(float n)
        {
            return (int)Math.Round(n * scale);
        }
        protected Rectangle Area(float x, float y, float w, float h)
        {
            return Rectangle.FromLTRB(Px(x), Px(y), Px(x + w), Px(y + h));
        }
        protected T Place<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.Bounds = Area(x, y, w, h);
            Controls.Add(c);
            return c;
        }
        protected AppButton ButtonAt(string label, int x, int y, int w, int h, Action action,
            Surface surface = Surface.Bare, Glyph glyph = Glyph.None, int size = 14, bool bold = true)
        {
            var button = Place(new AppButton(scale, label, surface, glyph, size, bold), x, y, w, h);
            button.Click += (s, e) => action();
            return button;
        }
        protected virtual int DragHeight
        {
            get
            {
                return 58;
            }
        }
        protected AppWindow(int width, int height, float uiScale = 0)
        {
            scale = uiScale == 0 ? Theme.Scale(width, height) : uiScale;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            AutoSize = false;
            MaximizeBox = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            Text = Program.Title;
            Font = Theme.Font(Px(14));
            ClientSize = new Size(Px(width), Px(height));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84 && m.Result == (IntPtr)1 && DragHeight > 0)
            {
                var point = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if (point.Y >= 0 && point.Y < Px(DragHeight))
                    m.Result = (IntPtr)2;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Stroke))
                e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    internal sealed class AppButton : Button
    {
        readonly float scale;
        bool hover, pressed;
        Surface style;
        Glyph icon;
        public Surface Style
        {
            get
            {
                return style;
            }
            set
            {
                style = value;
                Invalidate();
            }
        }
        public Glyph IconGlyph
        {
            get
            {
                return icon;
            }
            set
            {
                icon = value;
                Invalidate();
            }
        }
        public AppButton(float s, string text, Surface surface, Glyph glyph, int size = 14, bool bold = true)
        {
            scale = s;
            Text = text;
            style = surface;
            icon = glyph;
            AutoSize = false;
            UseMnemonic = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            BackColor = Theme.Ink;
            ForeColor = Theme.Soft;
            Font = Theme.Font(size * s, bold);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            hover = pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            // ButtonBase may suppress WM_ERASEBKGND and OnPaintBackground on Windows.
            // Every state, including disabled and transparent-looking corners, owns all pixels.
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = BackColor, stroke = Color.Transparent, fg = ForeColor;
            switch (style)
            {
                case Surface.Main:
                    fill = Theme.Mint;
                    fg = Theme.Deep;
                    break;
                case Surface.Caution:
                    fill = Theme.Amber;
                    fg = Theme.Ink;
                    break;
                case Surface.Danger:
                    fill = Theme.Rose;
                    fg = Theme.Ink;
                    break;
                case Surface.Secondary:
                    fill = Theme.Box;
                    fg = Theme.Text;
                    stroke = Theme.Stroke;
                    break;
                case Surface.Choice:
                    fg = Theme.Hint;
                    break;
                case Surface.ChoiceOn:
                    fill = Theme.Rgb(26, 67, 68);
                    fg = Theme.Mint;
                    break;
            }
            if (!Enabled)
            {
                if (style != Surface.ChoiceOn)
                {
                    fg = Theme.Rgb(111, 131, 154);
                    if (fill != BackColor)
                        fill = Theme.Box;
                }
            }
            else if (hover || pressed)
            {
                fill = style == Surface.Close ? Theme.Rgb(170, 58, 77) : Theme.Mix(fill, pressed ? Theme.Hint : Color.White, pressed ? .20f : .08f);
                if (style == Surface.Bare || style == Surface.Close)
                    fg = Theme.Text;
            }
            var frame = Theme.Frame(Width, Height, scale);
            Theme.Rect(g, frame, (Height > 40 * scale ? 11 : 8) * scale, fill, stroke, scale);
            if (Focused && ShowFocusCues)
            {
                frame.Inflate(-3 * scale, -3 * scale);
                Theme.Rect(g, frame, 6 * scale, Color.Transparent, fg, Math.Max(1f, scale));
            }
            int labelWidth = string.IsNullOrEmpty(Text) ? 0 : TextRenderer.MeasureText(g, Text, Font, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
            int iconSize = icon == Glyph.None ? 0 : (int)Math.Round((style == Surface.ChoiceOn || style == Surface.Choice ? 15 : Font.Size / scale < 14 ? 17 : 19) * scale);
            int gap = labelWidth > 0 && iconSize > 0 ? (int)(7 * scale) : 0;
            int pad = (int)Math.Round(6 * scale);
            int room = Width - iconSize - gap - 2 * pad;
            float size = labelWidth > room && room > 0 ? Math.Max(11 * scale, Font.Size * (room - 1f) / labelWidth) : Font.Size;
            if (size != Font.Size)
                labelWidth = room;
            int left = Math.Max(pad, (Width - labelWidth - iconSize - gap) / 2);
            Theme.Symbol(g, icon, left + iconSize * .5f, Height * .5f, iconSize, fg);
            if (labelWidth > 0)
            {
                int start = left + iconSize + gap;
                var area = new Rectangle(start, 0, Math.Max(1, Width - start - pad), Height);
                if (size == Font.Size)
                    TextRenderer.DrawText(g, Text, Font, area, fg, Theme.Row);
                else
                    Theme.Write(g, Text, area, fg, size, Font.Bold, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
        }
    }
}
