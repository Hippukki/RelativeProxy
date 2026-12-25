// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Доступная с клавиатуры строка обзора. Поддерживает состояние выхода и индикатор пакета.
    /// </summary>
    internal sealed class OverviewCard : Button
    {
        /// <summary>
        /// Коэффициент масштаба для текста и значков.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Значок направления или предупреждения.
        /// </summary>
        Glyph icon;

        /// <summary>
        /// Название группы или профиля.
        /// </summary>
        string heading;

        /// <summary>
        /// Пояснение к названию.
        /// </summary>
        string hint;

        /// <summary>
        /// Текущее назначение или остаток пакета.
        /// </summary>
        string status;

        /// <summary>
        /// Строка времени и измерения либо объёма.
        /// </summary>
        string detail;

        /// <summary>
        /// Подтверждённая страна выхода.
        /// </summary>
        string country;

        /// <summary>
        /// Цвет индикатора состояния.
        /// </summary>
        Color accent;

        /// <summary>
        /// Израсходованная доля пакета, если известна.
        /// </summary>
        double? progress;

        /// <summary>
        /// Указатель находится над карточкой.
        /// </summary>
        bool hover;

        /// <summary>
        /// Создать интерактивную строку с общей командой для мыши и клавиатуры.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="click">Действие при активации карточки.</param>
        public OverviewCard(float scale, Action click)
        {
            this.scale = scale;
            AutoSize = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            UseMnemonic = false;
            BackColor = Theme.Ink;
            Click += (sender, args) => click();
            MouseEnter += (sender, args) => { hover = true; Invalidate(); };
            MouseLeave += (sender, args) => { hover = false; Invalidate(); };
            GotFocus += (sender, args) => Invalidate();
            LostFocus += (sender, args) => Invalidate();
        }

        /// <summary>
        /// Изменить видимые и доступные для чтения поля при смене показаний.
        /// </summary>
        /// <param name="glyph">Значок категории.</param>
        /// <param name="title">Заголовок элемента.</param>
        /// <param name="subtitle">Пояснение к названию.</param>
        /// <param name="state">Статус или назначение.</param>
        /// <param name="value">Последнее измерение или расход.</param>
        /// <param name="color">Цвет индикатора состояния.</param>
        /// <param name="code">Подтверждённая страна.</param>
        /// <param name="fraction">Израсходованная доля пакета.</param>
        public void Set(Glyph glyph, string title, string subtitle, string state, string value,
            Color color, string code = null, double? fraction = null)
        {
            if (heading == title && hint == subtitle && status == state && detail == value && icon == glyph &&
                accent == color && country == code && progress == fraction)
                return;
            icon = glyph;
            heading = title;
            hint = subtitle;
            status = state;
            detail = value;
            country = code;
            accent = color;
            progress = fraction;
            FitHeight();
            AccessibleName = title + " · " + state;
            AccessibleDescription = subtitle + " · " + value;
            Invalidate();
        }

        /// <summary>
        /// Пересчитать размеры с учётом текущего масштаба.
        /// </summary>
        /// <param name="units">Логический размер.</param>
        /// <returns>Размер в пикселях.</returns>
        int Px(int units) => (int)Math.Round(units * scale);

        /// <summary>
        /// Расположить назначение и значения под заголовком при недостатке горизонтального места.
        /// </summary>
        void FitHeight()
        {
            if (scale <= 0 || heading == null)
                return;
            int height = Width < Px(420) ? 113 : 66;
            if (icon == Glyph.Signal)
                height += 10;
            if (Height != Px(height))
                Height = Px(height);
        }

        /// <summary>
        /// Учесть смену ширины при разворачивании окна или изменении масштаба.
        /// </summary>
        /// <param name="args">Событие изменения размеров.</param>
        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            FitHeight();
        }

        /// <summary>
        /// Показать направление текстом и значком, разделяя подписи и результаты измерений.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            var graphics = eventArgs.Graphics;
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = Theme.Frame(Width, Height, scale);
            Theme.Rect(graphics, rect, Px(12), hover ? Theme.Raised : Theme.Box,
                Focused ? Theme.Mint : Theme.Stroke, Focused ? 2 * scale : scale);
            if (heading == null || Width < Px(210))
                return;
            int center = Height / 2;
            Theme.Circle(graphics, Px(32), center, Px(19), Theme.Mix(Theme.Box, accent, .13f));
            Theme.Symbol(graphics, icon, Px(32), center, Px(20), accent);
            Theme.Symbol(graphics, Glyph.Right, Width - Px(20), center, Px(17), Theme.Hint);
            int left = Px(64), right = Width - Px(40), available = right - left;
            bool stacked = Width < Px(420);
            int first = stacked ? available : Math.Min(Px(362), available * 42 / 100);
            int second = stacked ? left : left + first + Px(10);
            int valueLeft = second;
            int top = stacked ? Px(7) : center - Px(25);
            if (progress.HasValue)
                top -= Px(3);
            Theme.Write(graphics, heading, new Rectangle(left, top, first, Px(24)), Theme.Text, Px(16), true);
            Theme.Write(graphics, hint, new Rectangle(left, top + Px(26), first, Px(22)), Theme.Soft, Px(13));
            if (stacked)
                top += Px(48);
            if (country != null)
            {
                ConnectionStrip.PaintFlag(graphics, new Rectangle(second, top + Px(5), Px(21), Px(14)), country);
                second += Px(29);
            }
            int width = right - second;
            Theme.Write(graphics, status, new Rectangle(second, top, width, Px(24)), accent, Px(15), true);
            Theme.Write(graphics, detail, new Rectangle(valueLeft, top + Px(26), right - valueLeft, Px(22)), Theme.Soft, Px(13));
            if (progress.HasValue)
            {
                float start = left;
                float length = Math.Max(0, Math.Min(1, (float)progress.Value)) * available;
                float barTop = Height - Px(9);
                Theme.Line(graphics, Theme.Stroke, start, barTop, right, barTop, Px(4));
                if (length > 0)
                    Theme.Line(graphics, accent, start, barTop, start + length, barTop, Px(4));
            }
        }
    }
}
