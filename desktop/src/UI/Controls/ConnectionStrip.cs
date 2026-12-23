// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Панель показателей подключения.
    /// </summary>
    internal sealed class ConnectionStrip : Control
    {
        /// <summary>
        /// Масштаб панели.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Подписи показателей.
        /// </summary>
        readonly string[] labels = { "Внешний IP", "Страна", "Пинг до прокси" };

        /// <summary>
        /// Значки IP, страны и задержки.
        /// </summary>
        readonly Glyph[] icons = { Glyph.Globe, Glyph.Pin, Glyph.Signal };

        /// <summary>
        /// Текущие значения для отображения.
        /// </summary>
        readonly string[] values = new string[3];

        /// <summary>
        /// Признак подтверждённого подключения.
        /// </summary>
        bool online;

        /// <summary>
        /// Текст при недоступном измерении.
        /// </summary>
        const string Missing = "Нет данных";

        /// <summary>
        /// Текст на время ожидания данных.
        /// </summary>
        const string Pending = "…";

        /// <summary>
        /// Создать панель с пустыми показателями.
        /// </summary>
        /// <param name="uiScale">Масштаб интерфейса.</param>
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

        /// <summary>
        /// Сбросить показания при смене состояния туннеля.
        /// </summary>
        /// <param name="ready">Признак ожидания новых данных после подключения.</param>
        public void Reset(bool ready)
        {
            online = ready;
            for (int i = 0; i < values.Length; i++)
                values[i] = online ? Pending : "—";
            RefreshInfo();
        }

        /// <summary>
        /// Показать внешний адрес и страну.
        /// </summary>
        /// <param name="info">Сведения о выходе или <see langword="null"/> при сбое.</param>
        public void SetExit(ExitInfo info)
        {
            if (!online)
                return;
            values[0] = info?.Address ?? Missing;
            values[1] = Countries.Name(info?.Country) ?? Missing;
            RefreshInfo();
        }

        /// <summary>
        /// Показать время установки TCP-соединения.
        /// </summary>
        /// <param name="raw">Задержка в миллисекундах из канала сеанса.</param>
        public void SetLatency(string raw)
        {
            if (!online)
                return;
            int ms;
            values[2] = int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ms) && ms > 0 && ms <= 60000
                ? ms + " мс" : Missing;
            RefreshInfo();
        }

        /// <summary>
        /// Обновить описание для программ чтения с экрана и перерисовать панель.
        /// </summary>
        void RefreshInfo()
        {
            AccessibleDescription = labels[0] + " " + values[0] + ", " + labels[1] + " " + values[1] + ", " + labels[2] + " " + values[2];
            Invalidate();
        }

        /// <summary>
        /// Перевести размер панели в пиксели.
        /// </summary>
        /// <param name="n">Размер в единицах макета.</param>
        /// <returns>Размер с учётом масштаба.</returns>
        int P(float n)
        {
            return (int)Math.Round(n * scale);
        }

        /// <summary>
        /// Расположить показатели в строку или столбец.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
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

        /// <summary>
        /// Нарисовать значок, подпись и значение показателя.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="i">Индекс показателя.</param>
        /// <param name="area">Область показателя.</param>
        /// <param name="stacked">Признак вертикальной компоновки.</param>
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
            PaintValue(g, i, new Rectangle(left, middle, width, area.Bottom - middle), stacked, known);
        }

        /// <summary>
        /// Вписать значение в одну или две строки.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="i">Индекс показателя.</param>
        /// <param name="area">Область показателя.</param>
        /// <param name="stacked">Признак вертикальной компоновки.</param>
        /// <param name="known">Признак наличия измерения.</param>
        void PaintValue(Graphics g, int i, Rectangle area, bool stacked, bool known)
        {
            string value = values[i];
            int left = area.Left, middle = area.Top, width = area.Width;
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
            int cut = FindBreak(value, i == 0 ? ':' : ' ');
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

        /// <summary>
        /// Найти разделитель около середины длинной строки.
        /// </summary>
        /// <param name="value">Текст показателя.</param>
        /// <param name="separator">Разделитель частей адреса или названия.</param>
        /// <returns>Индекс разделителя или −1 при отсутствии переноса.</returns>
        static int FindBreak(string value, char separator)
        {
            int cut = -1;
            for (int j = 1; j < value.Length - 1; j++)
                if (value[j] == separator && (cut < 0 || Math.Abs(j - value.Length / 2) < Math.Abs(cut - value.Length / 2)))
                    cut = j;
            return cut;
        }
    }
}
