// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Информационная карточка с переносом текста и высотой по содержимому.
    /// </summary>
    internal sealed class InfoCard : Control
    {
        /// <summary>
        /// Масштаб текста и отступов.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Краткая категория или название группы.
        /// </summary>
        string category;

        /// <summary>
        /// Основной результат.
        /// </summary>
        string heading;

        /// <summary>
        /// Пояснение, включая последствия выбора.
        /// </summary>
        string description;

        /// <summary>
        /// Цвет статуса и пиктограммы.
        /// </summary>
        Color accent;

        /// <summary>
        /// Флаг подтверждённого выхода при наличии страны.
        /// </summary>
        string country;

        /// <summary>
        /// Назначение пиктограммы.
        /// </summary>
        Glyph glyph;

        /// <summary>
        /// Область верхней подписи.
        /// </summary>
        Rectangle captionArea;

        /// <summary>
        /// Область результата.
        /// </summary>
        Rectangle headingArea;

        /// <summary>
        /// Многострочное пояснение.
        /// </summary>
        Rectangle detailArea;

        /// <summary>
        /// Создать блок без перехвата фокуса клавиатуры.
        /// </summary>
        /// <param name="factor">Масштаб интерфейса.</param>
        public InfoCard(float factor)
        {
            this.factor = factor;
            DoubleBuffered = true;
            ResizeRedraw = true;
            AccessibleRole = AccessibleRole.StaticText;
            BackColor = Theme.Ink;
            TabStop = false;
        }

        /// <summary>
        /// Обновить данные карточки и пересчитать переносы.
        /// </summary>
        /// <param name="title">Видимое название результата.</param>
        /// <param name="detail">Пояснение к нему.</param>
        /// <param name="color">Цвет статуса.</param>
        /// <param name="icon">Пиктограмма.</param>
        /// <param name="label">Категория над заголовком.</param>
        /// <param name="code">Код флага страны.</param>
        public void Set(string title, string detail, Color color, Glyph icon = Glyph.Info, string label = null, string code = null)
        {
            heading = title;
            description = detail;
            accent = color;
            country = code;
            glyph = icon;
            category = label;
            AccessibleName = string.IsNullOrEmpty(label) ? title : label + " · " + title;
            AccessibleDescription = detail;
            Measure();
            Invalidate();
        }

        /// <summary>
        /// Перевести длину в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при масштабе 100%.</param>
        /// <returns>Размер на этом экране.</returns>
        int Px(int units) => (int)Math.Round(factor * units);

        /// <summary>
        /// Подобрать высоту строки с учётом переносов.
        /// </summary>
        /// <param name="text">Отображаемое значение.</param>
        /// <param name="left">Отступ от края в пикселях.</param>
        /// <param name="top">Верхний край.</param>
        /// <param name="size">Размер шрифта до масштабирования.</param>
        /// <param name="bold">Полужирное начертание.</param>
        /// <returns>Область текста на холсте.</returns>
        Rectangle Area(string text, int left, int top, int size, bool bold)
        {
            int width = Math.Max(1, Width - left - Px(16));
            if (string.IsNullOrEmpty(text))
                return new Rectangle(left, top, width, 0);
            using (var font = Theme.Font(Px(size), bold))
            {
                var fit = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), Theme.Wrap);
                return new Rectangle(left, top, width, fit.Height + Px(2));
            }
        }

        /// <summary>
        /// Перенести длинные названия и описания после изменения ширины.
        /// </summary>
        void Measure()
        {
            if (factor <= 0 || Width < Px(90))
                return;
            int left = Px(16);
            int headerInset = string.IsNullOrEmpty(category) && glyph != Glyph.None ? Px(42) : left;
            captionArea = Area(category, Px(42), Px(13), 12, true);
            int top = captionArea.Bottom + (captionArea.Height == 0 ? 0 : Px(7));
            headingArea = Area(heading, country == null ? headerInset : Px(52), top, 16, true);
            int detailTop = headingArea.Bottom + (headingArea.Height == 0 ? 0 : Px(5));
            detailArea = Area(description, headerInset, detailTop, 14, false);
            int desired = detailArea.Bottom + Px(13);
            if (Height != desired)
                Height = desired;
        }

        /// <summary>
        /// Уточнить размеры по области, отведённой родителем.
        /// </summary>
        /// <param name="args">Событие изменения размера.</param>
        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            Measure();
        }

        /// <summary>
        /// Вывести пиктограмму, результат и пояснение в едином блоке.
        /// </summary>
        /// <param name="args">Контекст перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            var canvas = args.Graphics;
            canvas.Clear(BackColor);
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            var fill = Theme.Mix(Theme.Ink, accent, .105f);
            Theme.Rect(canvas, Theme.Frame(Width, Height, factor), Px(13), fill, Theme.Mix(Theme.Ink, accent, .27f), factor);
            Theme.Symbol(canvas, glyph, Px(23), Px(23), Px(17), accent);
            if (captionArea.Height > 0)
                Theme.Write(canvas, category, captionArea, accent, Px(12), true, Theme.Wrap);
            if (country != null)
                ConnectionStrip.PaintFlag(canvas, new Rectangle(Px(16), headingArea.Top + Px(3), Px(25), Px(16)), country);
            if (headingArea.Height > 0)
                Theme.Write(canvas, heading, headingArea, Theme.Text, Px(16), true, Theme.Wrap);
            if (detailArea.Height > 0)
                Theme.Write(canvas, description, detailArea, Theme.Mix(Theme.Text, accent, .24f), Px(14), false, Theme.Wrap);
        }
    }
}
