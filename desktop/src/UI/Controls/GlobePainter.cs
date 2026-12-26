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
        /// <param name="box">Увеличенный диск в правой части карточки.</param>
        /// <param name="frame">Видимые страны и дуги.</param>
        public static void Background(Graphics graphics, RectangleF box, Globe.Frame frame)
        {
            float r = box.Width / 2;
            var center = Pixel(box, PointF.Empty);
            bool active = frame.Pins.Length > 0;
            using (var sea = new LinearGradientBrush(box, active ? Theme.Rgb(26, 107, 111) : Theme.Rgb(35, 67, 83),
                Theme.Rgb(12, 31, 51), 66f))
                graphics.FillEllipse(sea, box);
            using (var dot = new SolidBrush(Theme.Mint))
                foreach (var p in frame.Land)
                {
                    float z = (float)Math.Sqrt(Math.Max(0, 1 - p.X * p.X - p.Y * p.Y));
                    float size = Math.Max(.55f, r * .009f) * (.58f + .42f * z);
                    dot.Color = Color.FromArgb((int)((active ? 190 : 117) * (.15 + .85 * z)), active ? Theme.Mint : Theme.Soft);
                    graphics.FillEllipse(dot, center.X + p.X * r - size, center.Y + p.Y * r - size, size * 2, size * 2);
                }
            using (var rim = new Pen(Color.FromArgb(active ? 125 : 60, Theme.Mint), Math.Max(1f, r * .009f)))
                graphics.DrawEllipse(rim, box);
            using (var pen = new Pen(Theme.Mint) { LineJoin = LineJoin.Round })
            {
                var curve = new PointF[65];
                foreach (var link in frame.Links)
                {
                    for (int j = 0; j < curve.Length; j++)
                        curve[j] = Pixel(box, link.At((float)j / (curve.Length - 1)));
                    float opacity = Math.Min(Visibility(link.Start), Visibility(link.End));
                    var color = link.Proxy ? Theme.Amber : Theme.Sky;
                    // Мягкий ореол и тонкий светлый центр входят в кэш карты.
                    pen.Width = Math.Max(1f, r * .072f);
                    pen.Color = Color.FromArgb((int)(12 * opacity), color);
                    graphics.DrawLines(pen, curve);
                    pen.Width = Math.Max(1f, r * .04f);
                    pen.Color = Color.FromArgb((int)(30 * opacity), color);
                    graphics.DrawLines(pen, curve);
                    pen.Width = Math.Max(1f, r * .013f);
                    pen.Color = Color.FromArgb((int)(245 * opacity), color);
                    graphics.DrawLines(pen, curve);
                }
                if (frame.Links.Length > 0)
                {
                    var point = Pixel(box, frame.Links[0].Start);
                    float radius = r * .049f;
                    pen.Width = Math.Max(1f, r * .01f);
                    pen.Color = Theme.Mint;
                    graphics.DrawEllipse(pen, point.X - radius, point.Y - radius, radius * 2, radius * 2);
                }
            }
            foreach (var pin in frame.Pins)
            {
                var point = Pixel(box, pin);
                float opacity = Visibility(pin);
                Theme.Circle(graphics, point.X, point.Y, r * .075f, Color.FromArgb((int)(60 * opacity), Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .034f, Color.FromArgb((int)(220 * opacity), 8, 41, 54));
            }
            // Рисуем центры после всех обводок, чтобы соседние страны не закрывали друг друга.
            foreach (var pin in frame.Pins)
            {
                var point = Pixel(box, pin);
                int alpha = (int)(255 * Visibility(pin));
                Theme.Circle(graphics, point.X, point.Y, r * .023f, Color.FromArgb(alpha, Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .014f, Color.FromArgb(alpha, Color.White));
            }
        }

        /// <summary>
        /// Подсветить все видимые метки и провести импульсы по активным дугам.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        /// <param name="box">Квадрат проекции.</param>
        /// <param name="frame">Видимые точки и дуги.</param>
        /// <param name="phase">Фаза одного периода от нуля до единицы.</param>
        public static void Pulse(Graphics graphics, RectangleF box, Globe.Frame frame, float phase)
        {
            float r = box.Width / 2;
            float size = r * (.038f + .10f * phase);
            using (var ring = new Pen(Theme.Mint, Math.Max(1, r * .014f)))
                foreach (var pin in frame.Pins)
                {
                    var center = Pixel(box, pin);
                    int alpha = (int)(177 * (1 - phase) * Visibility(pin));
                    ring.Color = Color.FromArgb(alpha, Theme.Mint);
                    graphics.DrawEllipse(ring, center.X - size, center.Y - size, 2 * size, 2 * size);
                }

            for (int i = 0; i < frame.Links.Length; i++)
            {
                var link = frame.Links[i];
                float t = (phase + i * .23f) % 1;
                var point = Pixel(box, link.At(t));
                double intensity = Math.Min(Visibility(link.Start), Visibility(link.End)) * Math.Sin(Math.PI * t);
                var color = link.Proxy ? Theme.Amber : Theme.Sky;
                Theme.Circle(graphics, point.X, point.Y, r * .039f, Color.FromArgb((int)(108 * intensity), color));
                Theme.Circle(graphics, point.X, point.Y, r * .014f, Color.FromArgb((int)(255 * intensity), Color.White));
            }
        }
    }
}
