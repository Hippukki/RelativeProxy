// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Флажок со стандартной ролью Windows, мятной отметкой и заметным фокусом.
    /// </summary>
    internal sealed class TickBox : CheckBox
    {
        /// <summary>
        /// Масштаб окна.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Плавная подсветка области ввода.
        /// </summary>
        readonly Transition hover;

        /// <summary>
        /// Подготовить флажок для формы или списка.
        /// </summary>
        /// <param name="factor">Масштаб интерфейса.</param>
        /// <param name="title">Описание выбора.</param>
        /// <param name="selected">Начальная отметка.</param>
        public TickBox(float factor, string title, bool selected)
        {
            this.factor = factor;
            Text = AccessibleName = title;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            AutoSize = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Checked = selected;
            Font = Theme.Font(14 * factor);
            ForeColor = Theme.Text;
            BackColor = Theme.Ink;
            hover = new Transition(this);
            MouseEnter += (sender, args) => hover.Move(true);
            MouseLeave += (sender, args) => hover.Move(false);
            CheckedChanged += (sender, args) => Invalidate();
            GotFocus += (sender, args) => Invalidate();
            LostFocus += (sender, args) => Invalidate();
        }

        /// <summary>
        /// Нарисовать флажок с переносом описания и рамкой фокуса.
        /// </summary>
        /// <param name="args">Контекст перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            var canvas = args.Graphics;
            canvas.Clear(BackColor);
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            int indent = (int)Math.Round(31 * factor);
            var area = new Rectangle(indent, 0, Math.Max(1, Width - indent - 2), Height);
            var flags = Theme.Wrap | TextFormatFlags.VerticalCenter | TextFormatFlags.TextBoxControl;
            var size = TextRenderer.MeasureText(canvas, Text, Font, area.Size, flags);
            int top = Math.Max(0, (Height - size.Height) / 2);
            area.Y = top;
            area.Height -= top;
            TextRenderer.DrawText(canvas, Text, Font, area, Enabled ? ForeColor : Theme.Hint, flags);
            DrawMark(canvas, 4 * factor, Height / 2f, factor, Checked, Enabled, hover.Value);
            if (Focused && ShowFocusCues)
                Theme.Rect(canvas, Theme.Frame(Width, Height, factor), 5 * factor, Color.Transparent, Theme.Mint, factor);
        }

        /// <summary>
        /// Нарисовать отдельный квадрат выбора в списке либо форме.
        /// </summary>
        /// <param name="canvas">Холст элемента.</param>
        /// <param name="left">Координата левого края.</param>
        /// <param name="center">Центр строки.</param>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="selected">Текущая отметка.</param>
        /// <param name="enabled">Можно изменить выбор.</param>
        /// <param name="hover">Интенсивность наведения.</param>
        public static void DrawMark(Graphics canvas, float left, float center, float scale, bool selected, bool enabled, float hover)
        {
            var background = selected ? Theme.Mint : Theme.Raised;
            if (!enabled)
                background = Theme.Mix(background, Theme.Box, .55f);
            var border = selected ? background : Theme.Mix(Theme.Hint, Theme.Mint, hover);
            var box = new RectangleF(left, center - 8 * scale, 16 * scale, 16 * scale);
            Theme.Rect(canvas, box, 4 * scale, background, border, scale);
            if (!selected)
                return;
            Theme.Line(canvas, Theme.Deep, left + 3 * scale, center, left + 7 * scale, center + 4 * scale, scale * 2);
            Theme.Line(canvas, Theme.Deep, left + 7 * scale, center + 4 * scale, left + 13 * scale, center - 4 * scale, scale * 2);
        }
    }
}
