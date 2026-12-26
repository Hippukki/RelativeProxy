// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace RelativeProxy
{
    /// <summary>
    /// Слой карты на карточке подключения. Геометрия и береговая линия строятся только для нового фона.
    /// </summary>
    internal static class GlobePainter
    {
        /// <summary>
        /// Перейти от единичного диска к координатам карточки.
        /// </summary>
        /// <param name="box">Квадрат, описанный вокруг Земли.</param>
        /// <param name="point">Точка в радиусах.</param>
        /// <returns>Точка в пикселях.</returns>
        static PointF Pixel(RectangleF box, PointF point) =>
            new PointF(box.Left + box.Width * (1 + point.X) / 2, box.Top + box.Height * (1 + point.Y) / 2);

        /// <summary>
        /// Погасить метки и связи вблизи горизонта по глубине точки на сфере.
        /// </summary>
        /// <param name="pin">Точка проекции в радиусах.</param>
        /// <returns>Доля яркости от нуля до единицы.</returns>
        static float Visibility(PointF pin) =>
            Math.Min(1f, 4 * (float)Math.Sqrt(Math.Max(0, 1 - pin.X * pin.X - pin.Y * pin.Y)));

        /// <summary>
        /// Нанести освещённую поверхность, точки суши и дуги. У горизонта точки уменьшаются и гаснут.
        /// </summary>
        /// <param name="graphics">Холст кэшированного фона.</param>
        /// <param name="box">Квадрат проекции.</param>
        /// <param name="world">Общий для всех кадров атлас.</param>
        /// <param name="codes">Страны подтверждённых выходов.</param>
        /// <returns>Видимые метки для лёгкого слоя анимации.</returns>
        public static PointF[] Background(Graphics graphics, RectangleF box, Globe world, string[] codes)
        {
            if (box.IsEmpty)
                return Array.Empty<PointF>();
            float r = box.Width / 2;
            var center = Pixel(box, PointF.Empty);
            bool active = codes.Length > 0;
            using (var sea = new LinearGradientBrush(box, active ? Theme.Rgb(26, 107, 111) : Theme.Rgb(35, 67, 83),
                Theme.Rgb(12, 31, 51), 66f))
                graphics.FillEllipse(sea, box);
            PointF[] pins;
            using (var dot = new SolidBrush(Theme.Mint))
            {
                pins = world.Project(codes, (x, y, z) =>
                {
                    float size = Math.Max(.55f, r * .009f) * (.58f + .42f * z);
                    dot.Color = Color.FromArgb((int)((active ? 190 : 117) * (.15 + .85 * z)), active ? Theme.Mint : Theme.Soft);
                    graphics.FillEllipse(dot, center.X + x * r - size, center.Y + y * r - size, size * 2, size * 2);
                });
            }
            using (var rim = new Pen(Color.FromArgb(active ? 125 : 60, Theme.Mint), Math.Max(1f, r * .009f)))
                graphics.DrawEllipse(rim, box);
            // Связи иллюстративные. Не изображаем фиктивную исходную точку пользователя.
            using (var pen = new Pen(Theme.Mint, Math.Max(1f, r * .012f)))
            {
                var curve = new PointF[33];
                for (int i = 1; i < Math.Min(pins.Length, 6); i++)
                {
                    for (int j = 0; j < curve.Length; j++)
                        curve[j] = Pixel(box, Globe.Arc(pins[0], pins[i], j / 32f));
                    float opacity = Math.Min(Visibility(pins[0]), Visibility(pins[i]));
                    pen.Color = Color.FromArgb((int)(186 * opacity), 168, 255, 242);
                    graphics.DrawLines(pen, curve);
                }
            }
            foreach (var pin in pins)
            {
                var point = Pixel(box, pin);
                float opacity = Visibility(pin);
                Theme.Circle(graphics, point.X, point.Y, r * .075f, Color.FromArgb((int)(60 * opacity), Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .034f, Color.FromArgb((int)(220 * opacity), 8, 41, 54));
            }
            // Рисуем центры после всех обводок, чтобы соседние страны не закрывали друг друга.
            foreach (var pin in pins)
            {
                var point = Pixel(box, pin);
                int alpha = (int)(255 * Visibility(pin));
                Theme.Circle(graphics, point.X, point.Y, r * .023f, Color.FromArgb(alpha, Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .014f, Color.FromArgb(alpha, Color.White));
            }
            return pins;
        }

        /// <summary>
        /// Показать мягкий импульс для одного выхода или движение вдоль уже нарисованных дуг.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        /// <param name="box">Квадрат проекции.</param>
        /// <param name="pins">Видимые точки.</param>
        /// <param name="phase">Фаза одного периода от нуля до единицы.</param>
        public static void Pulse(Graphics graphics, RectangleF box, PointF[] pins, float phase)
        {
            float r = box.Width / 2;
            if (pins.Length == 1)
            {
                var pin = Pixel(box, pins[0]);
                float size = r * (.038f + .10f * phase);
                int alpha = (int)(177 * (1 - phase) * Visibility(pins[0]));
                using (var ring = new Pen(Color.FromArgb(alpha, Theme.Mint), Math.Max(1, r * .014f)))
                    graphics.DrawEllipse(ring, pin.X - size, pin.Y - size, 2 * size, 2 * size);
            }
            for (int i = 1; i < Math.Min(pins.Length, 6); i++)
            {
                float t = (phase + (i - 1) * .23f) % 1;
                var point = Pixel(box, Globe.Arc(pins[0], pins[i], t));
                double intensity = Math.Min(Visibility(pins[0]), Visibility(pins[i])) * Math.Sin(Math.PI * t);
                Theme.Circle(graphics, point.X, point.Y, r * .039f, Color.FromArgb((int)(78 * intensity), Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .014f, Color.FromArgb((int)(255 * intensity), Color.White));
            }
        }
    }
}
