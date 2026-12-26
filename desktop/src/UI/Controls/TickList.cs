// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Системный список с такими же отметками, как у отдельных параметров.
    /// </summary>
    internal sealed class TickList : CheckedListBox
    {
        /// <summary>
        /// Масштаб для пиктограмм и подписей.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Подготовить строки выбора с поиском в родительской форме.
        /// </summary>
        /// <param name="factor">Масштаб интерфейса.</param>
        /// <param name="title">Доступное имя списка.</param>
        public TickList(float factor, string title)
        {
            this.factor = factor;
            AccessibleName = title;
            BackColor = Theme.Box;
            ForeColor = Theme.Text;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            CheckOnClick = true;
            Font = Theme.Font(21 * factor);
            Theme.DarkScroll(this);
        }

        /// <summary>
        /// Вывести отметку, подсветку выбора и подпись.
        /// </summary>
        /// <param name="args">Индекс элемента и его положение.</param>
        protected override void OnDrawItem(DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= Items.Count)
                return;
            var canvas = args.Graphics;
            var row = args.Bounds;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(selected ? Theme.Raised : Theme.Box))
                canvas.FillRectangle(fill, row);
            TickBox.DrawMark(canvas, row.Left + 10 * factor, row.Top + row.Height / 2f, factor,
                GetItemChecked(args.Index), Enabled, selected ? 1f : 0f);
            int indent = (int)(36 * factor);
            var text = new Rectangle(row.Left + indent, row.Top, row.Width - indent, row.Height);
            Theme.Write(canvas, GetItemText(Items[args.Index]), text, Enabled ? Theme.Text : Theme.Hint, 14 * factor);
            if (selected && Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(canvas, row, Theme.Mint, Theme.Box);
        }
    }
}
