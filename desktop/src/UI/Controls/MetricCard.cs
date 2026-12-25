// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;

namespace RelativeProxy
{
    /// <summary>
    /// Переключатель направления с итогом периода и видимой отметкой выбора.
    /// </summary>
    internal sealed class MetricCard : CardButton
    {
        /// <summary>
        /// Название направления.
        /// </summary>
        readonly string title;

        /// <summary>
        /// Форматированный объём или отсутствие данных.
        /// </summary>
        readonly string total;

        /// <summary>
        /// Уточнение о выходе, в том числе о нескольких серверах.
        /// </summary>
        readonly string source;

        /// <summary>
        /// Цвет выбранного направления.
        /// </summary>
        readonly Color accent;

        /// <summary>
        /// К данной карточке относится график.
        /// </summary>
        readonly bool selected;

        /// <summary>
        /// Рамка выбранной метрики.
        /// </summary>
        protected override Color Border => selected ? accent : Theme.Stroke;

        /// <summary>
        /// Подготовить показатель выбранного периода.
        /// </summary>
        /// <param name="scale">Масштаб окна.</param>
        /// <param name="title">Направление.</param>
        /// <param name="total">Объём на устройстве.</param>
        /// <param name="source">Подпись источника.</param>
        /// <param name="accent">Цвет направления.</param>
        /// <param name="selected">Признак активной карточки.</param>
        /// <param name="click">Выбор направления.</param>
        public MetricCard(float scale, string title, string total, string source, Color accent, bool selected, Action click)
            : base(scale, click)
        {
            this.title = title;
            this.total = total;
            this.source = source;
            this.accent = accent;
            this.selected = selected;
            AccessibleName = title + " · " + total + (selected ? " · Выбрано" : "");
            AccessibleDescription = source;
        }

        /// <summary>
        /// Выделить итог и оставить подпись второстепенной.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        protected override void DrawContent(Graphics graphics)
        {
            bool small = Width < Px(184);
            int pad = Px(small ? 11 : 17);
            int width = Width - pad * 2;
            int center = Height / 2;
            var mark = new Rectangle(pad, center - Px(35), Px(9), Px(9));
            Theme.Rect(graphics, mark, Px(3), accent, Color.Transparent);
            Theme.Write(graphics, title, new Rectangle(pad + Px(16), center - Px(42), width - Px(16), Px(22)),
                accent, Px(small ? 12 : 14), selected);
            float size = Theme.FittedSize(graphics, total, width, Px(24), Px(14));
            Theme.Write(graphics, total, new Rectangle(pad, center - Px(17), width, Px(34)), Theme.Text, size, true);
            Theme.Write(graphics, source, new Rectangle(pad, center + Px(20), width, Px(21)), Theme.Soft, Px(13));
        }
    }
}
