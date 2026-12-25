// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Кнопка с масштабируемым значком и индикацией состояния.
    /// </summary>
    internal sealed class AppButton : Button
    {
        /// <summary>
        /// Масштаб интерфейса.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Признак наведения указателя.
        /// </summary>
        bool hover;

        /// <summary>
        /// Признак нажатия кнопки.
        /// </summary>
        bool pressed;

        /// <summary>
        /// Текущий вариант оформления.
        /// </summary>
        Surface style;

        /// <summary>
        /// Текущий значок.
        /// </summary>
        Glyph icon;

        /// <summary>
        /// Оформление кнопки с обновлением при изменении.
        /// </summary>
        public Surface Style
        {
            get
            {
                return style;
            }
            set
            {
                style = value;
                Invalidate();
            }
        }

        /// <summary>
        /// Значок рядом с подписью.
        /// </summary>
        public Glyph IconGlyph
        {
            get
            {
                return icon;
            }
            set
            {
                icon = value;
                Invalidate();
            }
        }

        /// <summary>
        /// Создать кнопку с указанными подписью и оформлением.
        /// </summary>
        /// <param name="uiScale">Масштаб интерфейса.</param>
        /// <param name="text">Текст элемента.</param>
        /// <param name="surface">Оформление кнопки.</param>
        /// <param name="glyph">Значок.</param>
        /// <param name="size">Размер в пикселях.</param>
        /// <param name="bold">Признак полужирного начертания.</param>
        public AppButton(float uiScale, string text, Surface surface, Glyph glyph, int size = 14, bool bold = true)
        {
            scale = uiScale;
            Text = text;
            style = surface;
            icon = glyph;
            AutoSize = false;
            UseMnemonic = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            BackColor = Theme.Ink;
            ForeColor = Theme.Soft;
            Font = Theme.Font(size * uiScale, bold);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        /// <summary>
        /// Подсветить элемент при наведении.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseEnter(EventArgs eventArgs)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(eventArgs);
        }

        /// <summary>
        /// Снять подсветку при уходе указателя.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseLeave(EventArgs eventArgs)
        {
            hover = pressed = false;
            Invalidate();
            base.OnMouseLeave(eventArgs);
        }

        /// <summary>
        /// Показать нажатие кнопки.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseDown(MouseEventArgs eventArgs)
        {
            pressed = true;
            Invalidate();
            base.OnMouseDown(eventArgs);
        }

        /// <summary>
        /// Снять состояние нажатия кнопки.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseUp(MouseEventArgs eventArgs)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(eventArgs);
        }

        /// <summary>
        /// Показать получение фокуса.
        /// </summary>
        /// <param name="eventArgs">Данные события.</param>
        protected override void OnGotFocus(EventArgs eventArgs)
        {
            base.OnGotFocus(eventArgs);
            Invalidate();
        }

        /// <summary>
        /// Обновить элемент после потери фокуса.
        /// </summary>
        /// <param name="eventArgs">Данные события.</param>
        protected override void OnLostFocus(EventArgs eventArgs)
        {
            base.OnLostFocus(eventArgs);
            Invalidate();
        }

        /// <summary>
        /// Нарисовать фон, рамку, значок и подпись кнопки.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            var graphics = eventArgs.Graphics;
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ResolveColors(out var fill, out var stroke, out var foreground);
            PaintFrame(graphics, fill, stroke, foreground);
            PaintContent(graphics, foreground);
        }

        /// <summary>
        /// Подобрать цвета для текущего состояния кнопки.
        /// </summary>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="stroke">Цвет контура.</param>
        /// <param name="fg">Цвет текста и значка.</param>
        void ResolveColors(out Color fill, out Color stroke, out Color fg)
        {
            fill = BackColor;
            stroke = Color.Transparent;
            fg = ForeColor;
            switch (style)
            {
                case Surface.Main:
                    fill = Theme.Mint;
                    fg = Theme.Deep;
                    break;
                case Surface.Caution:
                    fill = Theme.Amber;
                    fg = Theme.Ink;
                    break;
                case Surface.Danger:
                    fill = Theme.Rose;
                    fg = Theme.Ink;
                    break;
                case Surface.Secondary:
                    fill = Theme.Box;
                    fg = Theme.Text;
                    stroke = Theme.Stroke;
                    break;
                case Surface.Choice:
                    fg = Theme.Hint;
                    break;
                case Surface.ChoiceOn:
                    fill = Theme.Rgb(26, 67, 68);
                    fg = Theme.Mint;
                    break;
            }
            if (!Enabled)
            {
                if (style != Surface.ChoiceOn)
                {
                    fg = Theme.Rgb(111, 131, 154);
                    if (fill != BackColor)
                        fill = Theme.Box;
                }
            }
            else if (hover || pressed)
            {
                fill = style == Surface.Close ? Theme.Rgb(170, 58, 77) : Theme.Mix(
                    fill, pressed ? Theme.Hint : Color.White, pressed ? .20f : .08f);
                if (style == Surface.Bare || style == Surface.Close)
                    fg = Theme.Text;
            }
        }

        /// <summary>
        /// Нарисовать фон, границу и индикатор фокуса.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="stroke">Цвет контура.</param>
        /// <param name="fg">Цвет текста и значка.</param>
        void PaintFrame(Graphics graphics, Color fill, Color stroke, Color fg)
        {
            var frame = Theme.Frame(Width, Height, scale);
            Theme.Rect(graphics, frame, (Height > 40 * scale ? 11 : 8) * scale, fill, stroke, scale);
            if (Focused && ShowFocusCues)
            {
                frame.Inflate(-3 * scale, -3 * scale);
                Theme.Rect(graphics, frame, 6 * scale, Color.Transparent, fg, Math.Max(1f, scale));
            }
        }

        /// <summary>
        /// Разместить значок и подогнать подпись по ширине.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="fg">Цвет текста и значка.</param>
        void PaintContent(Graphics graphics, Color fg)
        {
            int labelWidth = string.IsNullOrEmpty(Text) ? 0 : TextRenderer.MeasureText(
                graphics, Text, Font, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
            bool choice = style == Surface.ChoiceOn || style == Surface.Choice;
            int iconUnits = Font.Size / scale < 14 ? 17 : 19;
            int iconSize = icon == Glyph.None ? 0 : (int)Math.Round((choice ? 15 : iconUnits) * scale);
            int gap = labelWidth > 0 && iconSize > 0 ? (int)(7 * scale) : 0;
            bool aligned = TextAlign == ContentAlignment.MiddleLeft;
            int pad = (int)Math.Round((aligned ? 12 : 6) * scale);
            int room = Width - iconSize - gap - 2 * pad;
            float size = labelWidth > room && room > 0
                ? Theme.FittedSize(graphics, Text, room, Font.Size, 11 * scale, Font.Bold)
                : Font.Size;
            if (size != Font.Size)
                labelWidth = room;
            int left = aligned ? pad : Math.Max(pad, (Width - labelWidth - iconSize - gap) / 2);
            Theme.Symbol(graphics, icon, left + iconSize * .5f, Height * .5f, iconSize, fg);
            if (labelWidth > 0)
            {
                int start = left + iconSize + gap;
                var area = new Rectangle(start, 0, Math.Max(1, Width - start - pad), Height);
                if (size == Font.Size)
                    TextRenderer.DrawText(graphics, Text, Font, area, fg, Theme.Row);
                else
                    Theme.Write(graphics, Text, area, fg, size, Font.Bold, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
        }
    }
}
