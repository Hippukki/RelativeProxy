// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Интерактивная строка события в журнале подключений.
    /// </summary>
    internal sealed class EventRow : Button
    {
        /// <summary>
        /// Масштаб интерфейса.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Отображаемое событие.
        /// </summary>
        JournalEntry entry;

        /// <summary>
        /// Признак наведения указателя.
        /// </summary>
        bool hover;

        /// <summary>
        /// Создать строку с переходом к подробностям.
        /// </summary>
        /// <param name="scale">Масштаб окна.</param>
        public EventRow(float scale)
        {
            this.scale = scale;
            BackColor = Theme.Box;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            MouseEnter += (s, e) => { hover = true; Invalidate(); };
            MouseLeave += (s, e) => { hover = false; Invalidate(); };
            Click += (s, e) =>
            {
                if (entry != null)
                    using (var dialog = new JournalDetails(entry))
                        dialog.ShowDialog(FindForm());
            };
        }

        /// <summary>
        /// Показать событие или скрыть незанятую строку.
        /// </summary>
        /// <param name="value">Событие или <see langword="null"/> для пустой строки.</param>
        public void Bind(JournalEntry value)
        {
            entry = value;
            Visible = entry != null;
            if (entry != null)
                AccessibleName = entry.Time + " " + entry.Level + " " + entry.Title + " " + entry.Detail;
            Invalidate();
        }

        /// <summary>
        /// Перевести размер макета в пиксели.
        /// </summary>
        /// <param name="n">Размер в единицах макета.</param>
        /// <returns>Размер с учётом масштаба.</returns>
        int Px(int n) => (int)Math.Round(n * scale);

        /// <summary>
        /// Рассчитать границы элемента строки.
        /// </summary>
        /// <param name="x">Левый край.</param>
        /// <param name="y">Верхний край.</param>
        /// <param name="w">Ширина.</param>
        /// <param name="h">Высота.</param>
        /// <returns>Прямоугольник в пикселях.</returns>
        Rectangle Area(int x, int y, int w, int h) => new Rectangle(Px(x), Px(y), Px(w), Px(h));

        /// <summary>
        /// Нарисовать время, уровень и описание события.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            if (entry == null)
                return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(hover || (Focused && ShowFocusCues) ? Theme.Raised : Theme.Box);
            Theme.Line(g, Theme.Stroke, Px(16), 0, Width - Px(16), 0, scale);
            Theme.Write(g, entry.Time, Area(16, 0, 111, 57), Theme.Soft, 13 * scale);
            Color accent = entry.Level == "ERROR" ? Theme.Rose : entry.Level == "WARNING" ? Theme.Amber : Theme.Mint;
            Theme.Rect(g, Area(126, 16, 99, 25), 7 * scale, Theme.Mix(Theme.Box, accent, .11f), Color.Transparent);
            Theme.Write(g, entry.Level, Area(126, 16, 99, 25), accent, 12 * scale, true,
                Theme.Row | TextFormatFlags.HorizontalCenter);
            Theme.Write(g, entry.Title, Area(256, 4, 436, 25), Theme.Text, 15 * scale, true);
            Theme.Write(g, entry.Detail, Area(256, 28, 436, 24), Theme.Hint, 13 * scale);
            Theme.Symbol(g, Glyph.Right, Px(707), Px(28), Px(15), Theme.Hint);
        }
    }
}
