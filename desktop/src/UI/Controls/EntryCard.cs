// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;

namespace RelativeProxy
{
    /// <summary>
    /// Переход к параметрам или действию с двумя короткими строками вместо панели отдельных кнопок.
    /// </summary>
    internal sealed class EntryCard : CardButton
    {
        /// <summary>
        /// Основная подпись.
        /// </summary>
        readonly string title;

        /// <summary>
        /// Подробности команды.
        /// </summary>
        readonly string detail;

        /// <summary>
        /// Пиктограмма раздела.
        /// </summary>
        readonly Glyph glyph;

        /// <summary>
        /// Цвет категории.
        /// </summary>
        readonly Color accent;

        /// <summary>
        /// Создать переход с доступным текстом обеих строк.
        /// </summary>
        /// <param name="scale">Масштаб окна.</param>
        /// <param name="title">Название команды.</param>
        /// <param name="detail">Пояснение к действию.</param>
        /// <param name="glyph">Символ.</param>
        /// <param name="accent">Цвет значка.</param>
        /// <param name="click">Обработчик команды.</param>
        public EntryCard(float scale, string title, string detail, Glyph glyph, Color accent, Action click)
            : base(scale, click)
        {
            this.title = title;
            this.detail = detail;
            this.glyph = glyph;
            this.accent = accent;
            AccessibleName = title;
            AccessibleDescription = detail;
        }

        /// <summary>
        /// Показать значок, текст и направление перехода.
        /// </summary>
        /// <param name="graphics">Холст команды.</param>
        protected override void DrawContent(Graphics graphics)
        {
            Tile(graphics, glyph, accent, Px(16), Px(38));
            Pair(graphics, title, detail, Px(68), Width - Px(42), Height / 2, Theme.Text);
            Theme.Symbol(graphics, Glyph.Chevron, Width - Px(21), Height / 2f, Px(16), Theme.Hint);
        }
    }
}
