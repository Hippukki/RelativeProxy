// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Переключатель с подписью и индикацией фокуса.
    /// </summary>
    internal sealed class Toggle : CheckBox
    {
        /// <summary>
        /// Масштаб переключателя.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Признак наведения указателя.
        /// </summary>
        bool hover;

        /// <summary>
        /// Смещение бегунка и изменение цвета при переключении.
        /// </summary>
        readonly Transition slide;

        /// <summary>
        /// Создать переключатель.
        /// </summary>
        /// <param name="uiScale">Масштаб интерфейса.</param>
        /// <param name="label">Подпись переключателя.</param>
        public Toggle(float uiScale, string label)
        {
            scale = uiScale;
            slide = new Transition(this);
            AutoSize = false;
            Text = label;
            BackColor = Theme.Ink;
            ForeColor = Theme.Soft;
            Font = Theme.Font(14 * scale);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        }

        /// <summary>
        /// Подсветить элемент при наведении.
        /// </summary>
        /// <param name="e">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        /// <summary>
        /// Снять подсветку при уходе указателя.
        /// </summary>
        /// <param name="e">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        /// <summary>
        /// Показать получение фокуса.
        /// </summary>
        /// <param name="e">Данные события.</param>
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        /// <summary>
        /// Обновить элемент после потери фокуса.
        /// </summary>
        /// <param name="e">Данные события.</param>
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        /// <summary>
        /// Обновить изображение при переключении.
        /// </summary>
        /// <param name="e">Данные события.</param>
        protected override void OnCheckedChanged(EventArgs e)
        {
            Invalidate();
            slide?.Move(Checked);
            base.OnCheckedChanged(e);
        }

        /// <summary>
        /// Нарисовать переключатель, подпись и фокус.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var fill = Theme.Mix(Theme.Rgb(59, 76, 98), Theme.Mint, slide.Value);
            if (!Enabled)
                fill = Theme.Mix(fill, Theme.Ink, .39f);
            if (Enabled && hover)
                fill = Theme.Mix(fill, Color.White, .14f);
            float mid = Height / 2f;
            Theme.Rect(g, new RectangleF(scale, mid - 10 * scale, 36 * scale, 20 * scale), 10 * scale, fill, Color.Transparent);
            Theme.Circle(g, (11 + 16 * slide.Value) * scale, mid, 7 * scale, Theme.Mix(Theme.Text, Theme.Deep, slide.Value));
            int x = (int)(47 * scale);
            var textArea = new Rectangle(x, 0, Width - x, Height);
            Theme.Write(g, Text, textArea, Enabled ? Theme.Soft : Theme.Hint,
                Theme.FittedSize(g, Text, textArea.Width, 14 * scale, 12 * scale, false));
            if (Focused && ShowFocusCues)
                Theme.Rect(g, new RectangleF(1, 1, Width - 2, Height - 2), 6 * scale, Color.Transparent, Theme.Soft);
        }
    }
}
