// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Верхняя карточка состояния с командой подключения и временем сеанса.
    /// </summary>
    internal sealed class TunnelStatus : Control
    {
        /// <summary>
        /// Масштаб интерфейса.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Время работы с первой подтверждённой проверки, в том числе при смене выхода.
        /// </summary>
        readonly Stopwatch uptime = new Stopwatch();

        /// <summary>
        /// Иллюстрация прототипа с прозрачным фоном.
        /// </summary>
        readonly Bitmap orbit;

        /// <summary>
        /// Фон текущего размера. Смена секунд не требует заново масштабировать иллюстрацию.
        /// </summary>
        Bitmap backdrop;

        /// <summary>
        /// Краткий заголовок состояния.
        /// </summary>
        string title = "";

        /// <summary>
        /// Причина ошибки или назначение общего маршрута.
        /// </summary>
        string detail = "";

        /// <summary>
        /// Текст индикатора с последним показанным временем.
        /// </summary>
        string caption = "";

        /// <summary>
        /// Тон индикатора и карточки.
        /// </summary>
        Color accent = Theme.Hint;

        /// <summary>
        /// Подготовить изображение и доступное описание области состояния.
        /// </summary>
        /// <param name="scale">Масштаб окна.</param>
        public TunnelStatus(float scale)
        {
            this.scale = scale;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            TabStop = false;
            using (var stream = typeof(TunnelStatus).Assembly.GetManifestResourceStream("RelativeProxy.orbit.png"))
            using (var source = Image.FromStream(stream))
                orbit = new Bitmap(source);
        }

        /// <summary>
        /// Обновить карточку при изменении состояния сеанса.
        /// </summary>
        /// <param name="code">Код сетевого процесса.</param>
        /// <param name="heading">Заголовок состояния.</param>
        /// <param name="body">Безопасное пояснение для пользователя.</param>
        /// <param name="warning">Требуется ли внимание пользователя.</param>
        public void Set(string code, string heading, string body, bool warning)
        {
            title = heading;
            detail = body;
            AccessibleName = title;
            AccessibleDescription = detail;
            if (code == "ONLINE" || code == "PARTIAL")
                uptime.Start();
            else if (SessionStatus.IsTerminal(code) || code == "OFF" || code == "HELD" || code == "UNSAFE")
                uptime.Reset();
            RefreshClock();

            Color next = IndicatorColor(code, warning);
            if (next != accent)
            {
                accent = next;
                backdrop?.Dispose();
                backdrop = null;
            }
            Invalidate(true);
        }

        /// <summary>
        /// Выбрать цвет подтверждения, ожидания или ошибки.
        /// </summary>
        /// <param name="code">Код состояния.</param>
        /// <param name="warning">Признак предупреждения.</param>
        /// <returns>Цвет индикатора.</returns>
        static Color IndicatorColor(string code, bool warning)
        {
            if (code == "HELD" || code == "UNSAFE" || code == "ERROR")
                return Theme.Rose;
            if (warning)
                return Theme.Amber;
            if (code == "ONLINE" || code == "TEST")
                return Theme.Mint;
            return code == "OFF" ? Theme.Soft : Theme.Sky;
        }

        /// <summary>
        /// Вывести прошедшее время только для начавшегося сеанса.
        /// </summary>
        public void RefreshClock()
        {
            var elapsed = uptime.Elapsed;
            string next = uptime.IsRunning
                ? $"TUN   /   {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}" : "TUN";
            if (next == caption)
                return;
            caption = next;
            Invalidate(new Rectangle(0, 0, Px(230), Px(44)));
        }

        /// <summary>
        /// Перевести длину в физические пиксели.
        /// </summary>
        /// <param name="units">Длина при 100%.</param>
        /// <returns>Длина на текущем экране.</returns>
        int Px(float units) => (int)Math.Round(units * scale);

        /// <summary>
        /// Отступ от левого края, общий для подписей и кнопки.
        /// </summary>
        public int Inset => Px(Width < Px(540) ? 17 : 26);

        /// <summary>
        /// Отрисовать заголовок, индикатор и пояснение над основной кнопкой.
        /// </summary>
        /// <param name="args">Контекст перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            var graphics = args.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            PaintBehind(graphics, ClientRectangle);
            bool compact = Height < Px(175);
            int marker = Px(compact ? 20 : 29);
            int available = Width - Inset * 2;
            int width = Math.Max(1, Math.Min(available, Math.Max(Px(385), Width * 56 / 100)));
            bool horizontal = Height < Px(145);
            if (horizontal && Controls.Count > 0)
                width = Math.Min(width, Controls[0].Left - Inset - Px(12));
            Theme.Circle(graphics, Inset + Px(5), marker, Px(8), Color.FromArgb(29, accent));
            Theme.Circle(graphics, Inset + Px(5), marker, Px(3.5f), accent);
            Theme.Write(graphics, caption, new Rectangle(Inset + Px(19), marker - Px(11), width - Px(19), Px(22)),
                accent, 12 * scale, true);

            var header = new Rectangle(Inset, marker + Px(compact ? 8 : 13), width, Px(compact ? 32 : 41));
            float size = Theme.FittedSize(graphics, title, width, (compact ? 25 : 32) * scale, 16 * scale);
            Theme.Write(graphics, title, header, Theme.Text, size, true);
            int top = header.Bottom + Px(compact ? 1 : 4);
            int bottom = Px(horizontal ? 9 : compact ? 56 : 68);
            var description = new Rectangle(Inset, top, width, Math.Max(Px(18), Height - bottom - top));
            Theme.Write(graphics, detail, description, Theme.Rgb(190, 204, 220), 13 * scale, false,
                Theme.Wrap | TextFormatFlags.TextBoxControl);
        }

        /// <summary>
        /// Нарисовать общий фон для карточки и скруглённых углов кнопки.
        /// </summary>
        /// <param name="graphics">Холст элемента.</param>
        /// <param name="bounds">Его границы относительно карточки.</param>
        public void PaintBehind(Graphics graphics, Rectangle bounds)
        {
            if (Width <= 0 || Height <= 0)
                return;
            if (backdrop?.Size != ClientSize)
            {
                backdrop?.Dispose();
                backdrop = new Bitmap(Width, Height);
                using (var canvas = Graphics.FromImage(backdrop))
                    PaintBackdrop(canvas);
            }
            graphics.DrawImage(backdrop, new Rectangle(Point.Empty, bounds.Size), bounds, GraphicsUnit.Pixel);
        }

        /// <summary>
        /// Сформировать градиент и обрезать рисунок по контуру карточки.
        /// </summary>
        /// <param name="graphics">Холст кэша.</param>
        void PaintBackdrop(Graphics graphics)
        {
            graphics.Clear(Theme.Ink);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool warning = accent == Theme.Amber || accent == Theme.Rose;
            bool idle = accent == Theme.Soft;
            var left = warning ? Theme.Rgb(47, 39, 41) : idle ? Theme.Rgb(29, 42, 60) : Theme.Rgb(21, 43, 60);
            var right = warning ? Theme.Rgb(19, 42, 54) : idle ? Theme.Rgb(22, 36, 54) : Theme.Rgb(11, 72, 79);
            var edge = warning ? Theme.Rgb(101, 75, 58) : idle ? Theme.Outline : Theme.Rgb(36, 81, 92);
            using (var path = Theme.Round(Theme.Frame(Width, Height, scale), Px(17)))
            using (var fill = new LinearGradientBrush(ClientRectangle, left, right, 14f))
            using (var border = new Pen(edge, scale))
            {
                graphics.FillPath(fill, path);
                var state = graphics.Save();
                graphics.SetClip(path);
                DrawOrbit(graphics, idle ? .38f : warning ? .62f : 1f);
                graphics.Restore(state);
                graphics.DrawPath(border, path);
            }
        }

        /// <summary>
        /// Сохранить пропорции планеты и контраст текста в узком окне.
        /// </summary>
        /// <param name="graphics">Холст фона.</param>
        /// <param name="opacity">Непрозрачность иллюстрации.</param>
        void DrawOrbit(Graphics graphics, float opacity)
        {
            int width = Math.Min(Width * 58 / 100, Height * orbit.Width / orbit.Height);
            int height = width * orbit.Height / orbit.Width;
            if (width < 1 || height < 1)
                return;
            if (Width < Px(610) || Height < Px(145))
                opacity *= .47f;
            var bounds = new Rectangle(Width - width, Height - height, width, height);
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(orbit, bounds, 0, 0, orbit.Width, orbit.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        /// <summary>
        /// Освободить исходную иллюстрацию и кэш.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                backdrop?.Dispose();
                orbit?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
