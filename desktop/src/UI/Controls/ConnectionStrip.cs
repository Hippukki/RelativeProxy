using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class ConnectionStrip : Control
    {
        readonly float scale;
        readonly string[] labels = { "Внешний IP", "Страна", "Пинг до прокси" };
        readonly Glyph[] icons = { Glyph.Globe, Glyph.Pin, Glyph.Signal };
        readonly string[] values = new string[3];
        bool online;
        const string Missing = "Нет данных", Pending = "…";

        public ConnectionStrip(float uiScale)
        {
            scale = uiScale;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            TabStop = false;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "Параметры соединения";
            Reset(false);
        }
        public void Reset(bool ready)
        {
            online = ready;
            for (int i = 0; i < values.Length; i++)
                values[i] = online ? Pending : "—";
            RefreshInfo();
        }
        public void SetExit(ExitInfo info)
        {
            if (!online)
                return;
            values[0] = info?.Address ?? Missing;
            values[1] = Countries.Name(info?.Country) ?? Missing;
            RefreshInfo();
        }
        public void SetLatency(string raw)
        {
            if (!online)
                return;
            int ms;
            values[2] = int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ms) && ms > 0 && ms <= 60000
                ? ms + " мс" : Missing;
            RefreshInfo();
        }
        void RefreshInfo()
        {
            AccessibleDescription = labels[0] + " " + values[0] + ", " + labels[1] + " " + values[1] + ", " + labels[2] + " " + values[2];
            Invalidate();
        }
        int P(float n)
        {
            return (int)Math.Round(n * scale);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Rect(g, Theme.Frame(Width, Height, scale), 14 * scale, Theme.Box, Theme.Stroke, scale);
            bool stacked = Height > P(145);
            bool ipv6 = values[0].IndexOf(':') >= 0;
            int first = (int)(Width * (ipv6 ? .41 : .36)), last = (int)(Width * .71);
            int[] split = stacked ? new[] { 0, Height / 3, Height * 2 / 3, Height } : new[] { 0, first, last, Width };
            for (int i = 0; i < 3; i++)
            {
                if (i > 0)
                {
                    if (stacked)
                        Theme.Line(g, Theme.Stroke, P(21), split[i], Width - P(21), split[i], scale);
                    else
                        Theme.Line(g, Theme.Stroke, split[i], P(16), split[i], Height - P(16), scale);
                }
                var area = stacked ? new Rectangle(0, split[i], Width, split[i + 1] - split[i]) :
                    new Rectangle(split[i], 0, split[i + 1] - split[i], Height);
                PaintMetric(g, i, area, stacked);
            }
        }
        void PaintMetric(Graphics g, int i, Rectangle area, bool stacked)
        {
            string value = values[i];
            bool known = online && value != Missing && value != Pending;
            bool narrow = !stacked && area.Width < P(200);
            int left = area.Left + P(stacked ? 24 : narrow ? 13 : 19);
            int middle = area.Top + area.Height / 2;
            Color accent = known ? Theme.Mint : Theme.Hint;
            if (stacked)
            {
                Theme.Circle(g, left + P(19), middle, P(19), Theme.Mix(Theme.Box, accent, .09f));
                Theme.Symbol(g, icons[i], left + P(19), middle, P(20), accent);
                left += P(55);
            }
            int width = area.Right - left - P(narrow ? 8 : 16);
            int offset = stacked ? 0 : P(24);
            int labelY = middle - P(stacked ? 14 : 12);
            if (!stacked)
                Theme.Symbol(g, icons[i], left + P(8), labelY, P(16), accent);
            var labelArea = new Rectangle(left + offset, labelY - P(10), width - offset, P(20));
            Theme.Write(g, labels[i], labelArea, Theme.Soft,
                Theme.FittedSize(g, labels[i], labelArea.Width, 13 * scale, 11 * scale, false));
            var color = known ? Theme.Text : Theme.Hint;
            float size = Theme.FittedSize(g, value, width, (known ? (stacked ? 20 : 18) : 16) * scale, 12 * scale);
            var textArea = new Rectangle(left, middle - P(2), width, P(stacked ? 29 : 26));
            using (var f = Theme.Font(size, true))
            {
                if (TextRenderer.MeasureText(g, value, f, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width <= width)
                {
                    TextRenderer.DrawText(g, value, f, textArea, color, Theme.Row);
                    return;
                }
            }
            // Long IPv6 and country names wrap at a delimiter instead of losing the suffix.
            char separator = i == 0 ? ':' : ' ';
            int cut = -1;
            for (int j = 1; j < value.Length - 1; j++)
                if (value[j] == separator && (cut < 0 || Math.Abs(j - value.Length / 2) < Math.Abs(cut - value.Length / 2)))
                    cut = j;
            if (cut < 0)
            {
                Theme.Write(g, value, textArea, color, size, true);
                return;
            }
            string first = value.Substring(0, cut + 1).TrimEnd(), second = value.Substring(cut + 1);
            int row = Math.Min(P(15), Math.Max(1, (area.Bottom - middle - P(3)) / 2));
            size = Math.Min(Theme.FittedSize(g, first, width, 12 * scale, 9 * scale),
                          Theme.FittedSize(g, second, width, 12 * scale, 9 * scale));
            size = Math.Min(size, row * .8f);
            Theme.Write(g, first, new Rectangle(left, middle - P(1), width, row), color, size, true);
            Theme.Write(g, second, new Rectangle(left, middle - P(1) + row, width, row), color, size, true);
        }
    }
}
