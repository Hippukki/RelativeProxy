// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Интерактивная карточка. Соседние строки разделены линией и имеют общий внешний контур.
    /// </summary>
    internal abstract class CardButton : AppButton
    {
        /// <summary>
        /// Скруглять верхние углы первой строки.
        /// </summary>
        readonly bool first;

        /// <summary>
        /// Скруглять нижние углы последней строки.
        /// </summary>
        readonly bool last;

        /// <summary>
        /// Подготовить кнопку с клавиатурным фокусом и общей анимацией наведения.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="click">Основная команда.</param>
        /// <param name="first">Начало списка.</param>
        /// <param name="last">Конец списка.</param>
        protected CardButton(float scale, Action click, bool first = true, bool last = true)
            : base(scale, "", Surface.Bare, Glyph.None)
        {
            this.first = first;
            this.last = last;
            Click += (sender, args) => click();
        }

        /// <summary>
        /// Преобразовать размер в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при масштабе 100%.</param>
        /// <returns>Размер на текущем экране.</returns>
        protected int Px(float units) => (int)Math.Round(units * scale);

        /// <summary>
        /// Цвет контура вне фокуса.
        /// </summary>
        protected virtual Color Border => Theme.Stroke;

        /// <summary>
        /// Цвет панели внутри контура.
        /// </summary>
        protected virtual Color Fill => Theme.Box;

        /// <summary>
        /// Нарисовать фон строки, разделитель и рамку клавиатурного фокуса.
        /// </summary>
        /// <param name="args">Контекст перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            if (Width < 4 || Height < 4)
                return;
            var graphics = args.Graphics;
            graphics.Clear(Theme.Ink);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int extra = Px(16);
            var frame = Theme.Frame(Width, Height, scale);
            var background = frame;
            if (!first)
            {
                background.Y -= extra;
                background.Height += extra;
            }
            if (!last)
                background.Height += extra;
            var color = Theme.Mix(Fill, Theme.Rgb(34, 55, 79), Highlight);
            Theme.Rect(graphics, background, Px(15), color, Border, scale);
            if (!first)
                Theme.Line(graphics, Theme.Stroke, frame.Left, 0, frame.Right, 0, Math.Max(1f, 1.5f * scale));
            if (Focused && ShowFocusCues)
            {
                frame.Inflate(-scale, -scale);
                Theme.Rect(graphics, frame, Px(10), Color.Transparent, Theme.Mint, 1.6f * scale);
            }
            if (Width >= Px(60))
                DrawContent(graphics);
        }

        /// <summary>
        /// Нарисовать содержимое строки после фона.
        /// </summary>
        /// <param name="graphics">Холст текущей кнопки.</param>
        protected abstract void DrawContent(Graphics graphics);

        /// <summary>
        /// Нарисовать цветной значок в скруглённом квадрате.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        /// <param name="glyph">Символ назначения.</param>
        /// <param name="accent">Цвет направления.</param>
        /// <param name="left">Отступ от левого края в пикселях.</param>
        /// <param name="size">Сторона квадрата в пикселях.</param>
        /// <param name="middle">Центр строки по вертикали или середина всей карточки.</param>
        protected void Tile(Graphics graphics, Glyph glyph, Color accent, int left, int size, int? middle = null)
        {
            int center = middle ?? Height / 2;
            var tile = new Rectangle(left, center - size / 2, size, size);
            Theme.Rect(graphics, tile, size * .29f, Theme.Mix(Fill, accent, .14f), Color.Transparent);
            Theme.Symbol(graphics, glyph, left + size / 2f, center, size * .54f, accent);
        }

        /// <summary>
        /// Выровнять две строки текста относительно середины карточки.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        /// <param name="title">Крупное значение.</param>
        /// <param name="detail">Пояснение второй строкой.</param>
        /// <param name="left">Левый край в пикселях.</param>
        /// <param name="right">Правый край в пикселях.</param>
        /// <param name="middle">Вертикальный центр в пикселях.</param>
        /// <param name="color">Цвет заголовка.</param>
        /// <param name="size">Размер заголовка при масштабе 100%.</param>
        protected void Pair(Graphics graphics, string title, string detail, int left, int right, int middle,
            Color color, float size = 15)
        {
            if (right <= left)
                return;
            bool single = string.IsNullOrEmpty(detail);
            var header = new Rectangle(left, middle - Px(single ? 12 : 22), right - left, Px(23));
            Theme.Write(graphics, title, header, color, size * scale, true);
            if (!single)
                Theme.Write(graphics, detail, new Rectangle(left, middle + Px(2), right - left, Px(20)), Theme.Soft, 13 * scale);
        }
    }
}
