// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Дневные значения одного направления. Пропущенные измерения обозначаются отдельным знаком.
    /// </summary>
    internal sealed class TrafficChart : Control
    {
        /// <summary>
        /// Дни слева направо вместе с пропусками.
        /// </summary>
        readonly TrafficDay[] days;

        /// <summary>
        /// Направление фактического соединения.
        /// </summary>
        readonly string direction;

        /// <summary>
        /// Выбранный профиль либо все профили направления.
        /// </summary>
        readonly string profile;

        /// <summary>
        /// Цвет столбцов, дублируемый текстовым названием над графиком.
        /// </summary>
        readonly Color color;

        /// <summary>
        /// Масштаб окна.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Индекс дня, выбранного мышью или клавиатурой.
        /// </summary>
        int selected;

        /// <summary>
        /// Создать доступный для клавиатуры график расхода.
        /// </summary>
        /// <param name="days">Дневные значения выбранного интервала.</param>
        /// <param name="direction">Направление сравнения на диаграмме.</param>
        /// <param name="profile">Фильтр подключения или отсутствие ограничения.</param>
        /// <param name="color">Цвет столбцов.</param>
        /// <param name="factor">Масштаб интерфейса.</param>
        public TrafficChart(TrafficDay[] days, string direction, string profile, Color color, float factor)
        {
            this.days = days;
            this.direction = direction;
            this.profile = profile;
            this.color = color;
            this.factor = factor;
            selected = days.Length - 1;
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            BackColor = Theme.Box;
            AccessibleName = "Дневной расход. Выберите день стрелками влево и вправо.";
        }

        /// <summary>
        /// Зарезервировать стрелки для перехода между днями.
        /// </summary>
        /// <param name="keyData">Клавиша и модификаторы.</param>
        /// <returns>Истина для обрабатываемой графиком клавиши.</returns>
        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);

        /// <summary>
        /// Показать точное значение соседнего дня.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnKeyDown(KeyEventArgs eventArgs)
        {
            base.OnKeyDown(eventArgs);
            if (eventArgs.KeyCode == Keys.Left || eventArgs.KeyCode == Keys.Right)
            {
                selected = Math.Max(0, Math.Min(days.Length - 1, selected + (eventArgs.KeyCode == Keys.Left ? -1 : 1)));
                eventArgs.Handled = true;
                Invalidate();
            }
        }

        /// <summary>
        /// Выбрать день по горизонтальной координате.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnMouseDown(MouseEventArgs eventArgs)
        {
            base.OnMouseDown(eventArgs);
            Focus();
            float pad = 14 * factor;
            selected = Math.Max(0, Math.Min(days.Length - 1, (int)((eventArgs.X - pad) * days.Length / Math.Max(1f, Width - pad * 2))));
            Invalidate();
        }

        /// <summary>
        /// Изобразить значения без подстановки нулей за дни без измерений.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            if (days.Length == 0)
                return;
            var totals = days.Select(day =>
            {
                var rows = day.Rows.Where(row => row.Direction == direction && (profile == null || profile == row.Profile)).ToArray();
                return rows.Length == 0 ? (long?)null : rows.Sum(row => row.Total);
            }).ToArray();
            float pad = 14 * factor, bottom = Height - 40 * factor;
            float dx = Math.Max(1f, Width - 2 * pad) / days.Length;
            float width = Math.Max(2, Math.Min(38 * factor, dx * .65f));
            long max = Math.Max(1L, totals.Max() ?? 1L);
            using (var fill = new SolidBrush(color))
            using (var muted = new SolidBrush(Theme.Mix(Theme.Box, color, .58f)))
            using (var missing = new SolidBrush(Theme.Hint))
            {
                for (int dayIndex = 0; dayIndex < days.Length; dayIndex++)
                {
                    float barLeft = pad + dx * (dayIndex + .5f) - width * .5f;
                    if (totals[dayIndex] == null)
                        eventArgs.Graphics.FillRectangle(missing, barLeft + width * .3f, bottom - 2 * factor, width * .4f, 2 * factor);
                    else
                    {
                        float height = Math.Max(1, (float)totals[dayIndex].Value / max * (bottom - pad));
                        eventArgs.Graphics.FillRectangle(selected == dayIndex ? fill : muted, barLeft, bottom - height, width, height);
                    }
                }
            }
            var date = TrafficDates.Date(days[selected].Day).ToString("d MMMM", CultureInfo.GetCultureInfo("ru-RU"));
            string detail = date + " · " + TrafficDates.Format(totals[selected]);
            if (AccessibleDescription != detail)
                AccessibleDescription = detail;
            Theme.Write(eventArgs.Graphics, detail, new Rectangle((int)pad, (int)bottom, Width - (int)(2 * pad), Height - (int)bottom),
                Theme.Text, 14 * factor, true);
            if (Focused)
                ControlPaint.DrawFocusRectangle(eventArgs.Graphics, ClientRectangle, Theme.Mint, Theme.Box);
        }
    }
}
