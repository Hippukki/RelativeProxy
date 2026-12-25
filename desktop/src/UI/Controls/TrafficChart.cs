// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// График дневного расхода с предварительным просмотром и закреплением выбранной даты.
    /// </summary>
    internal sealed class TrafficChart : Control
    {
        /// <summary>
        /// Даты с короткой подписью для оси.
        /// </summary>
        readonly string[] dates;

        /// <summary>
        /// Измеренные объёмы с пропусками в дни без наблюдений.
        /// </summary>
        readonly long?[] totals;

        /// <summary>
        /// Название выбранного выхода.
        /// </summary>
        readonly string title;

        /// <summary>
        /// Цвет выбранного направления.
        /// </summary>
        readonly Color color;

        /// <summary>
        /// Масштаб окна.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Входящий объём за весь интервал.
        /// </summary>
        readonly long down;

        /// <summary>
        /// Исходящий объём за весь интервал.
        /// </summary>
        readonly long up;

        /// <summary>
        /// Текстовый итог, если дата не выделена.
        /// </summary>
        readonly string summary;

        /// <summary>
        /// Индекс закреплённого дня или минус один для всего периода.
        /// </summary>
        int selected = -1;

        /// <summary>
        /// Временная подсветка под указателем.
        /// </summary>
        int hovered = -1;

        /// <summary>
        /// Подготовить суммы до перерисовки, сохранив пропуски в истории.
        /// </summary>
        /// <param name="days">Дни выбранного периода.</param>
        /// <param name="direction">Тип выхода.</param>
        /// <param name="profile">Фильтр сервера или все выходы данного типа.</param>
        /// <param name="title">Подпись графика.</param>
        /// <param name="color">Цвет направления.</param>
        /// <param name="factor">Масштаб окна.</param>
        public TrafficChart(TrafficDay[] days, string direction, string profile, string title, Color color, float factor)
        {
            this.title = title;
            this.color = color;
            this.factor = factor;
            dates = new string[days.Length];
            totals = new long?[days.Length];
            for (int index = 0; index < days.Length; index++)
            {
                dates[index] = TrafficDates.Date(days[index].Day).ToString("d MMM", CultureInfo.GetCultureInfo("ru-RU"));
                foreach (var row in days[index].Rows)
                {
                    if (row.Direction != direction || profile != null && profile != row.Profile)
                        continue;
                    totals[index] = checked((totals[index] ?? 0L) + row.Total);
                    down = checked(down + row.Down);
                    up = checked(up + row.Up);
                }
            }
            summary = totals.Any(total => total.HasValue) ? TrafficDates.Format(checked(up + down)) : "Нет данных";
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = days.Length > 1;
            BackColor = Theme.Ink;
            AccessibleName = title + " · " + summary + (TabStop ? ". Выберите день стрелками, Esc — весь период." : "");
        }

        /// <summary>
        /// Преобразовать размер в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при 100%.</param>
        /// <returns>Размер на текущем экране.</returns>
        int Px(int units) => (int)Math.Round(units * factor);

        /// <summary>
        /// Передать управление графику при просмотре дат.
        /// </summary>
        /// <param name="keyData">Нажатая клавиша.</param>
        /// <returns>Истина для навигации по графику.</returns>
        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Left || keyData == Keys.Right ||
            keyData == Keys.Home || keyData == Keys.End || keyData == Keys.Escape || base.IsInputKey(keyData);

        /// <summary>
        /// Изменить закреплённый день независимо от положения мыши.
        /// </summary>
        /// <param name="args">Событие клавиатуры.</param>
        protected override void OnKeyDown(KeyEventArgs args)
        {
            base.OnKeyDown(args);
            switch (args.KeyCode)
            {
                case Keys.Left:
                    selected = selected < 0 ? dates.Length - 1 : Math.Max(0, selected - 1);
                    break;
                case Keys.Right:
                    selected = Math.Min(dates.Length - 1, selected + 1);
                    break;
                case Keys.Home:
                    selected = 0;
                    break;
                case Keys.End:
                    selected = dates.Length - 1;
                    break;
                case Keys.Escape:
                    selected = -1;
                    break;
                default:
                    return;
            }
            hovered = -1;
            args.Handled = true;
            Invalidate();
        }

        /// <summary>
        /// Определить день под указателем только внутри поля столбцов.
        /// </summary>
        /// <param name="at">Точка относительно графика.</param>
        /// <returns>Индекс дня либо минус один вне поля.</returns>
        int DayAt(Point at)
        {
            int pad = Px(21);
            if (dates.Length < 2 || at.X < pad || at.X >= Width - pad || at.Y < Px(55) || at.Y > Height - Px(45))
                return -1;
            return (at.X - pad) * dates.Length / Math.Max(1, Width - 2 * pad);
        }

        /// <summary>
        /// Предварительно показать расход при наведении.
        /// </summary>
        /// <param name="args">Положение указателя.</param>
        protected override void OnMouseMove(MouseEventArgs args)
        {
            base.OnMouseMove(args);
            int next = DayAt(args.Location);
            if (next == hovered)
                return;
            hovered = next;
            Cursor = hovered < 0 ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        /// <summary>
        /// Вернуться к ранее закреплённому значению.
        /// </summary>
        /// <param name="args">Событие ухода мыши.</param>
        protected override void OnMouseLeave(EventArgs args)
        {
            base.OnMouseLeave(args);
            hovered = -1;
            Invalidate();
        }

        /// <summary>
        /// Зафиксировать дату или снять выделение повторным нажатием.
        /// </summary>
        /// <param name="args">Позиция мыши.</param>
        protected override void OnMouseDown(MouseEventArgs args)
        {
            base.OnMouseDown(args);
            Focus();
            int day = DayAt(args.Location);
            selected = day == selected ? -1 : day;
            hovered = -1;
            Invalidate();
        }

        /// <summary>
        /// Показать заголовок, шкалу, подписи дат и суммы в обоих направлениях.
        /// </summary>
        /// <param name="args">Холст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            if (dates.Length == 0 || Width < Px(150))
                return;
            int day = hovered >= 0 ? hovered : selected;
            var canvas = args.Graphics;
            canvas.Clear(BackColor);
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = Px(21);
            Theme.Rect(canvas, Theme.Frame(Width, Height, factor), Px(15), Theme.Box,
                Focused && ShowFocusCues ? Theme.Mint : Theme.Stroke, factor);
            string value = day < 0 ? summary : dates[day] + " · " + TrafficDates.Format(totals[day]);
            if (AccessibleDescription != value)
                AccessibleDescription = value;
            int right = Math.Min(Px(206), Width / 2);
            var heading = new Rectangle(pad, Px(14), Width - pad * 2 - right, Px(29));
            Theme.Write(canvas, title, heading, Theme.Text, Px(17), true);
            var amount = new Rectangle(heading.Right, heading.Top, right, heading.Height);
            Theme.Write(canvas, value, amount, color, Px(15), true, Theme.Row | TextFormatFlags.Right);
            if (totals.All(total => total == null))
            {
                Theme.Write(canvas, "Нет измерений за этот период", new Rectangle(pad, Px(50), Width - pad * 2, Height - Px(65)),
                    Theme.Soft, Px(14), false, Theme.Row | TextFormatFlags.HorizontalCenter);
                return;
            }
            if (dates.Length > 1)
                DrawBars(canvas, pad, day);
            else
                DrawSplit(canvas, pad);
            DrawTotals(canvas, pad);
        }

        /// <summary>
        /// Сопоставить полученные и отправленные данные, когда известен только один день.
        /// </summary>
        /// <param name="canvas">Холст карточки.</param>
        /// <param name="pad">Внутренний отступ.</param>
        void DrawSplit(Graphics canvas, int pad)
        {
            var track = new RectangleF(pad, Px(57), Width - pad * 2, Px(11));
            Theme.Rect(canvas, track, Px(6), Theme.Mix(Theme.Box, color, .36f), Color.Transparent);
            if (down == 0)
                return;
            track.Width *= (float)down / (down + up);
            Theme.Rect(canvas, track, Px(6), color, Color.Transparent);
        }

        /// <summary>
        /// Нарисовать столбцы и несколько дат без наложений.
        /// </summary>
        /// <param name="canvas">Холст графика.</param>
        /// <param name="pad">Отступ от края в пикселях.</param>
        /// <param name="active">Выбранная дата либо минус один.</param>
        void DrawBars(Graphics canvas, int pad, int active)
        {
            int bottom = Height - Px(75);
            int height = bottom - Px(59);
            float step = (Width - 2f * pad) / dates.Length;
            float width = Math.Max(2, Math.Min(Px(50), step * .7f));
            long maximum = Math.Max(1L, totals.Max() ?? 1L);
            for (int line = 0; line <= 4; line++)
            {
                float vertical = bottom - line * height / 4f;
                Theme.Line(canvas, Theme.Stroke, pad, vertical, Width - pad, vertical, factor);
            }
            var regular = Theme.Mix(Theme.Box, color, .72f);
            for (int index = 0; index < dates.Length; index++)
            {
                float center = pad + step * (index + .5f);
                if (!totals[index].HasValue)
                {
                    Theme.Circle(canvas, center, bottom - Px(2), Px(1), Theme.Hint);
                    continue;
                }
                float measured = Math.Max(factor, (float)totals[index].Value / maximum * height);
                Theme.Rect(canvas, new RectangleF(center - width / 2, bottom - measured, width, measured),
                    Px(4), index == active ? color : regular, Color.Transparent);
            }
            int labels = Math.Min(dates.Length, Width < Px(510) ? 3 : 5);
            for (int position = 0; position < labels; position++)
            {
                int index = (int)Math.Round((dates.Length - 1) * position / (labels - 1d));
                int left = (int)(pad + step * (index + .5f)) - Px(32);
                left = Math.Max(Px(6), Math.Min(Width - Px(70), left));
                var area = new Rectangle(left, bottom + Px(5), Px(64), Px(20));
                Theme.Write(canvas, dates[index], area, Theme.Soft, Px(12), false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
        }

        /// <summary>
        /// Отделить общие суммы периода от показателя выбранного дня.
        /// </summary>
        /// <param name="canvas">Холст карточки.</param>
        /// <param name="pad">Внутренний отступ.</param>
        void DrawTotals(Graphics canvas, int pad)
        {
            int width = Width / 2 - pad;
            var area = new Rectangle(pad, Height - Px(39), width, Px(24));
            string received = "↓  Получено  " + TrafficDates.Format(down);
            string sent = "↑  Отправлено  " + TrafficDates.Format(up);
            Theme.Write(canvas, received, area, Theme.Text, Theme.FittedSize(canvas, received, width, Px(14), Px(11)), true);
            area.Offset(width, 0);
            Theme.Write(canvas, sent, area, Theme.Text, Theme.FittedSize(canvas, sent, width, Px(14), Px(11)),
                true, Theme.Row | TextFormatFlags.Right);
        }
    }
}
