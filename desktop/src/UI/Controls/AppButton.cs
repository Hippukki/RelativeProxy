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
    internal class AppButton : Button
    {
        /// <summary>
        /// Масштаб интерфейса.
        /// </summary>
        protected readonly float scale;

        /// <summary>
        /// Подсветка при перемещении указателя.
        /// </summary>
        readonly Transition highlight;

        /// <summary>
        /// Рисование подложки в том же масштабе, что у родительской карточки.
        /// </summary>
        public Action<Graphics, Rectangle> Backdrop { get; set; }

        /// <summary>
        /// Краткое состояние под названием команды, если его позволяет показать высота.
        /// </summary>
        public string Caption { get; set; }

        /// <summary>
        /// В узкой навигации сохранять доступное имя и показывать только значок.
        /// </summary>
        public bool IconOnly { get; set; }

        /// <summary>
        /// Интенсивность фона с учётом нажатия и доступности.
        /// </summary>
        protected float Highlight => !Enabled ? 0f : pressed ? 1f : highlight.Value * .65f;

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
            highlight = new Transition(this);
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
            highlight.Move(true);
            Invalidate();
            base.OnMouseEnter(eventArgs);
        }

        /// <summary>
        /// Снять подсветку при уходе указателя.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseLeave(EventArgs eventArgs)
        {
            highlight.Move(false);
            pressed = false;
            Invalidate();
            base.OnMouseLeave(eventArgs);
        }

        /// <summary>
        /// Показать нажатие кнопки.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseDown(MouseEventArgs eventArgs)
        {
            pressed = eventArgs.Button == MouseButtons.Left;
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
            if (Backdrop != null)
                Backdrop(graphics, Bounds);
            else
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
        /// <param name="foreground">Цвет текста и значка.</param>
        void ResolveColors(out Color fill, out Color stroke, out Color foreground)
        {
            BaseColors(out fill, out stroke, out foreground);
            if (!Enabled)
            {
                if (style == Surface.ChoiceOn)
                    return;
                foreground = Theme.Rgb(111, 131, 154);
                if (fill != BackColor)
                    fill = Theme.Box;
                return;
            }
            if (Highlight <= 0)
                return;

            var shade = style == Surface.Close ? Theme.Rgb(200, 61, 80) : Color.White;
            float strength = style == Surface.Close ? 1f : pressed ? .17f : .095f;
            fill = Theme.Mix(fill, shade, Highlight * strength);
            if (style == Surface.Bare || style == Surface.Link || style == Surface.Close)
                foreground = Theme.Mix(foreground, Theme.Text, Highlight);
        }

        /// <summary>
        /// Выбрать палитру команды до применения интерактивных состояний.
        /// </summary>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="stroke">Цвет рамки.</param>
        /// <param name="foreground">Цвет текста и значка.</param>
        void BaseColors(out Color fill, out Color stroke, out Color foreground)
        {
            fill = BackColor;
            stroke = Color.Transparent;
            foreground = ForeColor;
            switch (style)
            {
                case Surface.Main:
                    fill = Theme.Mint;
                    foreground = Theme.Deep;
                    break;
                case Surface.Caution:
                    fill = Theme.Amber;
                    foreground = Theme.Ink;
                    break;
                case Surface.Danger:
                    fill = Theme.Rose;
                    foreground = Theme.Ink;
                    break;
                case Surface.Connected:
                    fill = Theme.Rgb(21, 60, 67);
                    stroke = Theme.Rgb(66, 113, 111);
                    foreground = Theme.Rgb(172, 255, 235);
                    break;
                case Surface.Link:
                    foreground = Theme.Mint;
                    break;
                case Surface.Secondary:
                    fill = Theme.Rgb(21, 34, 52);
                    foreground = Theme.Text;
                    stroke = Theme.Outline;
                    break;
                case Surface.Choice:
                    foreground = Theme.Hint;
                    break;
                case Surface.ChoiceOn:
                    fill = Theme.Selection;
                    foreground = Theme.Mint;
                    break;
            }
        }

        /// <summary>
        /// Нарисовать фон, границу и индикатор фокуса.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="stroke">Цвет контура.</param>
        /// <param name="foreground">Цвет текста и значка.</param>
        void PaintFrame(Graphics graphics, Color fill, Color stroke, Color foreground)
        {
            var frame = Theme.Frame(Width, Height, scale);
            Theme.Rect(graphics, frame, (Height > 40 * scale ? 11 : 8) * scale, fill, stroke, scale);
            if (Focused && ShowFocusCues)
            {
                frame.Inflate(-3 * scale, -3 * scale);
                Theme.Rect(graphics, frame, 6 * scale, Color.Transparent, foreground, Math.Max(1f, scale));
            }
        }

        /// <summary>
        /// Разместить значок и подобрать ширину подписи.
        /// </summary>
        /// <param name="graphics">Холст кнопки.</param>
        /// <param name="foreground">Цвет текста и значка.</param>
        void PaintContent(Graphics graphics, Color foreground)
        {
            bool sidebar = TextAlign == ContentAlignment.MiddleLeft;
            int iconSize = IconSize(sidebar);
            int labelWidth = IconOnly || string.IsNullOrEmpty(Text) ? 0 :
                TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
            int gap = labelWidth == 0 || iconSize == 0 ? 0 : (int)((sidebar ? 12 : 7) * scale);
            bool aligned = !IconOnly && sidebar;
            int inset = TextInset(aligned);
            int space = Width - iconSize - gap - 2 * inset;
            float size = Font.Size;
            if (labelWidth > space && space > 0)
                size = Theme.FittedSize(graphics, Text, space, Font.Size, 11 * scale, Font.Bold);
            if (size != Font.Size)
                labelWidth = space;

            int left = aligned ? inset : Math.Max(inset, (Width - labelWidth - iconSize - gap) / 2);
            Theme.Symbol(graphics, icon, left + iconSize * .5f, Height * .5f, iconSize, foreground);
            if (labelWidth == 0)
                return;

            int start = left + iconSize + gap;
            var area = new Rectangle(start, 0, Math.Max(1, Width - start - inset), Height);
            PaintLabel(graphics, area, foreground, size, aligned);
        }

        /// <summary>
        /// Выбрать размер пиктограммы в зависимости от контекста.
        /// </summary>
        /// <param name="sidebar">Элемент боковой панели.</param>
        /// <returns>Сторона значка в пикселях или ноль без значка.</returns>
        int IconSize(bool sidebar)
        {
            if (icon == Glyph.None)
                return 0;
            int units = !sidebar && Font.Size / scale < 14 ? 17 : 19;
            return (int)Math.Round(units * scale);
        }

        /// <summary>
        /// Оставить отступ у края строки.
        /// </summary>
        /// <param name="aligned">Подпись прижата к левому краю.</param>
        /// <returns>Отступ в пикселях.</returns>
        int TextInset(bool aligned)
        {
            int units = 6;
            if (aligned)
                units = Width < scale * 180 ? 9 : 14;
            return (int)Math.Round(units * scale);
        }

        /// <summary>
        /// Разместить основное действие и вторую строку состояния.
        /// </summary>
        /// <param name="graphics">Холст кнопки.</param>
        /// <param name="area">Доступное место после значка.</param>
        /// <param name="foreground">Цвет текста.</param>
        /// <param name="size">Размер шрифта в пикселях.</param>
        /// <param name="aligned">Выравнивание по левому краю.</param>
        void PaintLabel(Graphics graphics, Rectangle area, Color foreground, float size, bool aligned)
        {
            if (!string.IsNullOrEmpty(Caption) && Height >= scale * 44)
            {
                int middle = Height / 2;
                var caption = new Rectangle(area.Left, middle, area.Width, (int)(19 * scale));
                Theme.Write(graphics, Caption, caption, Theme.Soft, 12 * scale);
                area.Height = caption.Height;
                area.Y = middle - area.Height;
            }
            if (size == Font.Size)
                Theme.Write(graphics, Text, area, foreground, Font.Size, Font.Bold || style == Surface.ChoiceOn);
            else
                Theme.Write(graphics, Text, area, foreground, size, Font.Bold,
                    aligned ? Theme.Row : Theme.Row | TextFormatFlags.HorizontalCenter);
        }

    }
}
