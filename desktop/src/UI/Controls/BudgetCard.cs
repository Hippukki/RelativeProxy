// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Шкала расхода одного пакета и дневной график за тот же период.
    /// </summary>
    internal sealed class BudgetCard : CardButton
    {
        /// <summary>
        /// Название платного профиля.
        /// </summary>
        readonly string name;

        /// <summary>
        /// Израсходованный объём и размер пакета.
        /// </summary>
        string amount = "";

        /// <summary>
        /// Остаток, предупреждение или причина остановки.
        /// </summary>
        string message = "";

        /// <summary>
        /// Начало расчётного периода.
        /// </summary>
        string period = "";

        /// <summary>
        /// Доля использованного объёма или отсутствие измерений.
        /// </summary>
        double? fraction;

        /// <summary>
        /// Дневной расход с пропусками в дни без измерений.
        /// </summary>
        IReadOnlyList<long?> readings = Array.Empty<long?>();

        /// <summary>
        /// Цвет шкалы и сообщения при исчерпании пакета.
        /// </summary>
        Color accent;

        /// <summary>
        /// Уменьшенные отступы при невысоком окне.
        /// </summary>
        bool dense;

        /// <summary>
        /// Сохранить шкалу в области обзора при крупном масштабе.
        /// </summary>
        /// <param name="compact">Признак недостаточной высоты.</param>
        public void FitPanel(bool compact)
        {
            dense = compact;
            int units = Width < Px(465) ? 161 : dense ? 86 : 108;
            if (Height != Px(units))
                Height = Px(units);
        }

        /// <summary>
        /// Создать переход к статистике выбранного профиля.
        /// </summary>
        /// <param name="scale">Масштаб окна.</param>
        /// <param name="name">Название профиля.</param>
        /// <param name="click">Открытие раздела трафика.</param>
        public BudgetCard(float scale, string name, Action click) : base(scale, click)
        {
            this.name = name;
        }

        /// <summary>
        /// Вычислить подписи и долю расхода по согласованному снимку.
        /// </summary>
        /// <param name="limit">Настройки пакета.</param>
        /// <param name="seed">Состояние лимита.</param>
        /// <param name="days">Дневные значения с начала периода.</param>
        /// <param name="closed">Выход приостановлен.</param>
        /// <param name="unavailable">История не прочитана или не записана.</param>
        public void UpdateUsage(TrafficLimit limit, TrafficSeed seed, IReadOnlyList<long?> days,
            bool closed, bool unavailable)
        {
            bool unknown = seed.Unavailable || unavailable;
            bool exceeded = !unknown && seed.Used >= limit.Bytes;
            bool warning = !unknown && seed.Used * 100m >= limit.Bytes * (decimal)limit.Warn;
            double? next = unknown || days.Count == 0 ? (double?)null : (double)seed.Used / limit.Bytes;
            var caption = !unknown && !closed && days.Count == 0 ? "Нет данных о расходе" :
                BudgetMessage(limit, seed, closed, unknown, warning);
            string start = TrafficDates.Date(seed.Period).ToString("dd.MM", CultureInfo.InvariantCulture);
            if (fraction == next && message == caption && period == start && readings.SequenceEqual(days))
                return;
            message = caption;
            period = start;
            fraction = next;
            readings = days;
            accent = closed || exceeded ? Theme.Rose : Theme.Amber;
            amount = (next.HasValue ? TrafficDates.Format(seed.Used) + " из " : "Пакет ") + TrafficDates.Format(limit.Bytes);
            AccessibleName = name + " · " + message;
            AccessibleDescription = amount + " · с " + period + " · " + message + " · Оценка на устройстве";
            Invalidate();
        }

        /// <summary>
        /// Различить предупреждение, остановку и отсутствие измерений.
        /// </summary>
        /// <param name="limit">Настройки пакета.</param>
        /// <param name="seed">Состояние лимита.</param>
        /// <param name="closed">Профиль приостановлен.</param>
        /// <param name="unknown">Не удалось проверить расход.</param>
        /// <param name="warning">Достигнут порог уведомления.</param>
        /// <returns>Пояснение к шкале.</returns>
        static string BudgetMessage(TrafficLimit limit, TrafficSeed seed, bool closed, bool unknown, bool warning)
        {
            if (unknown)
                return closed ? "Приостановлено · архив недоступен" : "Расход неизвестен";
            if (closed)
                return "Приостановлено · лимит исчерпан";
            if (seed.Used >= limit.Bytes)
                return "Лимит исчерпан · только уведомление";
            string left = "Осталось " + TrafficDates.Format(limit.Bytes - seed.Used);
            return warning ? "Порог " + limit.Warn + "% · " + left : left;
        }

        /// <summary>
        /// Адаптировать подписи и график при узком окне.
        /// </summary>
        /// <param name="args">Событие изменения размера.</param>
        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (scale > 0)
                FitPanel(dense);
        }

        /// <summary>
        /// Нанести заголовок, шкалу, подписи и график.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        protected override void DrawContent(Graphics graphics)
        {
            bool narrow = Width < Px(465);
            int left = Px(narrow ? 14 : 21);
            int right = Width - Px(41);
            int chartWidth = narrow ? right - left : Width / 4;
            int edge = narrow ? right : right - chartWidth - Px(25);
            int top = Px(narrow ? 9 : dense ? 6 : 15);
            int usedWidth = Math.Min(Px(185), (edge - left) / 2);
            Theme.Symbol(graphics, Glyph.Chart, left + Px(9), top + Px(13), Px(18), accent);
            var heading = new Rectangle(left + Px(25), top, edge - left - usedWidth - Px(25), Px(26));
            Theme.Write(graphics, narrow ? name : "Прокси · " + name, heading, Theme.Text, Px(15), true);
            var value = new Rectangle(edge - usedWidth, top, usedWidth, Px(26));
            float size = Theme.FittedSize(graphics, amount, usedWidth, 15 * scale, 11 * scale);
            Theme.Write(graphics, amount, value, Theme.Text, size, true, Theme.Row | TextFormatFlags.Right);
            DrawMeter(graphics, left, edge, top + Px(36));
            var text = new Rectangle(left, top + Px(50), edge - left - Px(61), Px(24));
            Theme.Write(graphics, message, text, accent == Theme.Rose || message.StartsWith("Порог") ? accent : Theme.Soft,
                Theme.FittedSize(graphics, message, text.Width, 13 * scale, 11 * scale, false));
            var start = new Rectangle(edge - Px(61), text.Top, Px(61), text.Height);
            Theme.Write(graphics, "с " + period, start, Theme.Soft, Px(13), false, Theme.Row | TextFormatFlags.Right);
            var chart = new Rectangle(right - chartWidth, narrow ? Px(92) : (Height - Px(58)) / 2, chartWidth, Px(58));
            if (fraction.HasValue && readings.Count(point => point.HasValue) >= 2)
                DrawSeries(graphics, chart);
            else
                Theme.Write(graphics, fraction.HasValue ? "Один день измерений" : "Нет измерений", chart,
                    Theme.Hint, Px(12), false, Theme.Row | TextFormatFlags.HorizontalCenter);
            Theme.Symbol(graphics, Glyph.Chevron, Width - Px(20), Height / 2f, Px(16), Theme.Hint);
        }

        /// <summary>
        /// Ограничить заполнение доступной шириной даже при перерасходе.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        /// <param name="left">Начало полосы.</param>
        /// <param name="right">Конец полосы.</param>
        /// <param name="top">Верхний край полосы.</param>
        void DrawMeter(Graphics graphics, int left, int right, int top)
        {
            var track = new RectangleF(left, top, Math.Max(1, right - left), Px(6));
            Theme.Rect(graphics, track, Px(3), Theme.Outline, Color.Transparent);
            if (fraction > 0)
            {
                track.Width = Math.Max(1, (float)Math.Min(1d, fraction.Value) * track.Width);
                Theme.Rect(graphics, track, Px(3), accent, Color.Transparent);
            }
        }

        /// <summary>
        /// Соединить только соседние измерения, одиночные дни отметить точками.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        /// <param name="bounds">Область графика.</param>
        void DrawSeries(Graphics graphics, Rectangle bounds)
        {
            double maximum = Math.Max(1, readings.Max() ?? 1);
            float step = bounds.Width / (float)Math.Max(1, readings.Count - 1);
            using (var line = new Pen(accent, 2 * scale))
            using (var gradient = new LinearGradientBrush(bounds, Color.FromArgb(62, accent), Color.FromArgb(0, accent), 90f))
            {
                for (int index = 0; index < readings.Count; index++)
                {
                    if (!readings[index].HasValue)
                        continue;
                    PointF PointAt(int day) => new PointF(bounds.Left + day * step,
                        bounds.Bottom - Px(4) - (float)(readings[day].Value / maximum) * (bounds.Height - Px(8)));
                    var point = PointAt(index);
                    if (index == 0 || !readings[index - 1].HasValue)
                    {
                        Theme.Circle(graphics, point.X, point.Y, 2.5f * scale, accent);
                        continue;
                    }
                    var previous = PointAt(index - 1);
                    float midpoint = point.X - step * .5f;
                    using (var path = new GraphicsPath())
                    {
                        path.AddBezier(previous, new PointF(midpoint, previous.Y), new PointF(midpoint, point.Y), point);
                        graphics.DrawPath(line, path);
                        path.AddLine(point, new PointF(point.X, bounds.Bottom));
                        path.AddLine(point.X, bounds.Bottom, previous.X, bounds.Bottom);
                        graphics.FillPath(gradient, path);
                    }
                }
            }
        }
    }
}
