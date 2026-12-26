// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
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
        /// География из общей поставки Windows и Android.
        /// </summary>
        readonly Globe globe = new Globe();

        /// <summary>
        /// Перерисовывать только метки видимой карточки с подтверждённым выходом.
        /// </summary>
        readonly Timer animation = new Timer { Interval = 50 };

        /// <summary>
        /// Коды стран последнего сеанса в стабильном порядке.
        /// </summary>
        Globe.Routes routes = new Globe.Routes();

        /// <summary>
        /// Координаты меток на кэшированном фоне.
        /// </summary>
        Globe.Frame frame;

        /// <summary>
        /// Границы диска после подбора масштаба для текущего кадра.
        /// </summary>
        RectangleF disc;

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
            animation.Tick += (sender, args) =>
            {
                if (Animating())
                    Invalidate(Rectangle.Ceiling(GlobeBounds()));
                else
                    animation.Stop();
            };
        }

        /// <summary>
        /// Проверить видимость и системные настройки анимации.
        /// </summary>
        /// <returns>Разрешено ли движение в активном окне.</returns>
        bool Animating()
        {
            var form = FindForm();
            return routes.Exits.Length != 0 && Visible && form != null && form == Form.ActiveForm &&
                form.WindowState != FormWindowState.Minimized && !GlobeBounds().IsEmpty &&
                !SystemInformation.HighContrast && SystemInformation.IsMenuAnimationEnabled;
        }

        /// <summary>
        /// Обновить карту только при изменении набора стран работающих серверов.
        /// </summary>
        /// <param name="settings">Настройки действующего сеанса либо отсутствие подключения.</param>
        /// <param name="decisions">Решения ядра по группам.</param>
        /// <param name="readings">Результаты измерений.</param>
        /// <param name="capped">Остановленные профили.</param>
        /// <param name="origin">Страна исходной сети при отсутствии прямого маршрута.</param>
        public void SetExits(ClientSettings settings, IEnumerable<RouteDecision> decisions,
            IReadOnlyDictionary<string, ExitReading> readings, ISet<string> capped, string origin)
        {
            var next = settings == null ? new Globe.Routes() : globe.Active(settings, decisions, readings, capped, origin);
            if (routes.Origin != next.Origin || !routes.Exits.SequenceEqual(next.Exits))
            {
                routes = next;
                frame = null;
                backdrop?.Dispose();
                backdrop = null;
                Invalidate();
            }
            animation.Enabled = Animating();
        }

        /// <summary>
        /// Оставить заголовку, пояснению и кнопке отдельное место даже в низком окне.
        /// </summary>
        /// <returns>Границы глобуса либо пустая область, когда для него нет места.</returns>
        RectangleF GlobeBounds()
        {
            int right = Height < Px(145) ? Width - Inset - Px(218) : Width;
            int text = Math.Max(Px(280), Width * 39 / 100);
            int room = Math.Min(right - Inset - text, Height * 23 / 10);
            if (room < Px(86) || Height < Px(76))
                return RectangleF.Empty;
            return new RectangleF(right - room, 0, room, Height);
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
            var map = GlobeBounds();
            if (animation.Enabled && frame != null && !map.IsEmpty)
                GlobePainter.Pulse(graphics, disc, frame, uptime.ElapsedMilliseconds % 3400 / 3400f);
            bool compact = Height < Px(175);
            int marker = Px(compact ? 20 : 29);
            int available = Width - Inset * 2;
            int width = Math.Max(1, Math.Min(available, Math.Max(Px(385), Width * 56 / 100)));
            if (!map.IsEmpty)
                width = Math.Min(width, (int)map.Left - Inset - Px(6));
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
                var area = GlobeBounds();
                if (!area.IsEmpty)
                {
                    if (frame == null)
                        frame = globe.Project(routes);
                    disc = frame.Fit(area);
                    GlobePainter.Background(graphics, disc, frame, area, left, right);
                }
                graphics.Restore(state);
                graphics.DrawPath(border, path);
            }
        }

        /// <summary>
        /// Остановить таймер и освободить фон.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                backdrop?.Dispose();
                animation.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
