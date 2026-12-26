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
        /// <param name="box">Границы проекции Земли.</param>
        /// <param name="point">Точка в радиусах.</param>
        /// <returns>Точка в пикселях.</returns>
        static PointF Pixel(RectangleF box, PointF point) =>
            new PointF(box.Left + box.Width * (1 + point.X) / 2, box.Top + box.Height * (1 + point.Y) / 2);

        /// <summary>
        /// Приглушить метки у горизонта, сохраняя контраст выбранной страны.
        /// </summary>
        /// <param name="pin">Точка проекции в радиусах.</param>
        /// <returns>Доля яркости от нуля до единицы.</returns>
        static float Visibility(PointF pin) =>
            Math.Max(.55f, Math.Min(1f, 5 * (float)Math.Sqrt(Math.Max(0, 1 - pin.X * pin.X - pin.Y * pin.Y))));

        /// <summary>
        /// Нанести освещённую поверхность, точки суши и дуги. У горизонта точки уменьшаются и гаснут.
        /// </summary>
        /// <param name="graphics">Холст кэшированного фона.</param>
        /// <param name="box">Увеличенный диск в правой части карточки.</param>
        /// <param name="frame">Видимые страны и дуги.</param>
        /// <param name="area">Место справа от текста.</param>
        /// <param name="left">Начальный цвет фона карточки.</param>
        /// <param name="right">Конечный цвет фона карточки.</param>
        public static void Background(Graphics graphics, RectangleF box, Globe.Frame frame, RectangleF area,
            Color left, Color right)
        {
            float r = box.Width / 2;
            float width = graphics.VisibleClipBounds.Right;
            graphics.SetClip(area, CombineMode.Intersect);
            bool active = frame.Pins.Length > 0;
            using (var sea = new LinearGradientBrush(box, active ? Theme.Rgb(19, 96, 103) : Theme.Rgb(35, 67, 83),
                Theme.Rgb(12, 39, 59), 90f))
            {
                sea.Blend = new Blend { Factors = new[] { 0f, 1f, 1f }, Positions = new[] { 0f, .6f, 1f } };
                graphics.FillEllipse(sea, box);
            }
            using (var mesh = new GraphicsPath())
            using (var ink = new Pen(Color.FromArgb(active ? 30 : 17, active ? Theme.Mint : Theme.Soft), Math.Max(.7f, r * .0025f)))
            {
                foreach (var line in frame.Grid)
                {
                    mesh.StartFigure();
                    for (int i = 1; i < line.Length; i++)
                    {
                        if (line[i - 1] is PointF a && line[i] is PointF b)
                            mesh.AddLine(Pixel(box, a), Pixel(box, b));
                        else
                            mesh.StartFigure();
                    }
                }
                graphics.DrawPath(ink, mesh);
            }
            using (var dot = new SolidBrush(Theme.Mint))
                foreach (var p in frame.Land)
                {
                    float z = (float)Math.Sqrt(Math.Max(0, 1 - p.X * p.X - p.Y * p.Y));
                    float size = Math.Max(.55f, r * .0047f) * (.64f + .43f * z);
                    dot.Color = Color.FromArgb((int)((active ? 202 : 110) * (.46 + .54 * z)), active ? Theme.Mint : Theme.Soft);
                    var center = Pixel(box, p);
                    graphics.FillEllipse(dot, center.X - size, center.Y - size, size * 2, size * 2);
                }
            if (active)
                using (var glow = new Pen(Color.FromArgb(18, Theme.Mint), r * .029f))
                    graphics.DrawEllipse(glow, box);
            using (var rim = new Pen(Color.FromArgb(active ? 170 : 60, Theme.Mint), Math.Max(1f, r * .0045f)))
                graphics.DrawEllipse(rim, box);

            // Смягчаем срез только у фона. Сами дуги и метки всегда остаются яркими.
            if (box.Left < area.Left)
                Fade(graphics, area.Left, r * .44f, area.Height, Theme.Mix(left, right, area.Left / width));
            if (box.Right > area.Right && area.Right < width - 1)
                Fade(graphics, area.Right, -r * .26f, area.Height, Theme.Mix(left, right, area.Right / width));
            using (var pen = new Pen(Theme.Mint) { LineJoin = LineJoin.Round })
            {
                foreach (var link in frame.Links)
                {
                    var curve = Array.ConvertAll(link.Points, p => Pixel(box, p));
                    float opacity = Math.Min(Visibility(link.Start), Visibility(link.End));
                    var color = link.Proxy ? Theme.Amber : Theme.Sky;
                    // Мягкий ореол и тонкий светлый центр входят в кэш карты.
                    pen.Width = Math.Max(1f, r * .032f);
                    pen.Color = Color.FromArgb((int)(12 * opacity), color);
                    graphics.DrawLines(pen, curve);
                    pen.Width = Math.Max(1f, r * .016f);
                    pen.Color = Color.FromArgb((int)(30 * opacity), color);
                    graphics.DrawLines(pen, curve);
                    pen.Width = Math.Max(1f, r * .0065f);
                    pen.Color = Color.FromArgb((int)(245 * opacity), color);
                    graphics.DrawLines(pen, curve);
                }
                if (frame.Links.Length > 0)
                {
                    var point = Pixel(box, frame.Links[0].Start);
                    float radius = r * .030f;
                    pen.Width = Math.Max(1f, r * .005f);
                    pen.Color = Theme.Mint;
                    graphics.DrawEllipse(pen, point.X - radius, point.Y - radius, radius * 2, radius * 2);
                }
            }
            foreach (var pin in frame.Pins)
            {
                var point = Pixel(box, pin);
                float opacity = Visibility(pin);
                float glow = r * .086f;
                using (var shape = new GraphicsPath())
                {
                    shape.AddEllipse(point.X - glow, point.Y - glow, glow * 2, glow * 2);
                    using (var light = new PathGradientBrush(shape))
                    {
                        light.CenterColor = Color.FromArgb((int)(160 * opacity), Theme.Mint);
                        light.SurroundColors = new[] { Color.FromArgb(0, Theme.Mint) };
                        graphics.FillPath(light, shape);
                    }
                }
                Theme.Circle(graphics, point.X, point.Y, r * .020f, Color.FromArgb((int)(220 * opacity), 8, 41, 54));
            }
            // Рисуем центры после всех обводок, чтобы соседние страны не закрывали друг друга.
            foreach (var pin in frame.Pins)
            {
                var point = Pixel(box, pin);
                int alpha = (int)(255 * Visibility(pin));
                Theme.Circle(graphics, point.X, point.Y, r * .015f, Color.FromArgb(alpha, Theme.Mint));
                Theme.Circle(graphics, point.X, point.Y, r * .0095f, Color.FromArgb(alpha, Color.White));
            }
        }

        /// <summary>
        /// Плавно свести край увеличенной планеты к фону карточки.
        /// </summary>
        /// <param name="graphics">Холст кэшированного фона.</param>
        /// <param name="edge">Координата среза в пикселях.</param>
        /// <param name="span">Ширина перехода со знаком направления.</param>
        /// <param name="height">Высота карты.</param>
        /// <param name="color">Цвет карточки у среза.</param>
        static void Fade(Graphics graphics, float edge, float span, float height, Color color)
        {
            var strip = new RectangleF(Math.Min(edge, edge + span), 0, Math.Abs(span), height);
            using (var fade = new LinearGradientBrush(strip, color, Color.FromArgb(0, color), span > 0 ? 0f : 180f))
            {
                // На границе сглаживания GDI+ захватывает соседний пиксель. Продлеваем цвет фона и туда.
                fade.WrapMode = WrapMode.TileFlipX;
                strip.Inflate(2f, 1f);
                graphics.FillRectangle(fade, strip);
            }
        }

        /// <summary>
        /// Подсветить все видимые метки и провести импульсы по активным дугам.
        /// </summary>
        /// <param name="graphics">Холст карточки.</param>
        /// <param name="box">Границы проекции.</param>
        /// <param name="frame">Видимые точки и дуги.</param>
        /// <param name="phase">Фаза одного периода от нуля до единицы.</param>
        public static void Pulse(Graphics graphics, RectangleF box, Globe.Frame frame, float phase)
        {
            float r = box.Width / 2;
            using (var ring = new Pen(Theme.Mint, Math.Max(1, r * .005f)))
                foreach (var pin in frame.Pins)
                {
                    var center = Pixel(box, pin);
                    bool origin = frame.Links.Length > 0 && frame.Links[0].Start == pin;
                    float wave = (2 * phase + (origin ? 0f : .46f)) % 1;
                    float size = r * (.020f + .054f * wave);
                    int alpha = (int)(190 * (1 - wave) * Visibility(pin));
                    ring.Color = Color.FromArgb(alpha, Theme.Mint);
                    graphics.DrawEllipse(ring, center.X - size, center.Y - size, 2 * size, 2 * size);
                }

            for (int i = 0; i < frame.Links.Length; i++)
            {
                var link = frame.Links[i];
                float t = (phase + i * .42f) % 1;
                var point = Pixel(box, link.At(t));
                double intensity = Math.Min(Visibility(link.Start), Visibility(link.End)) * Math.Sin(Math.PI * t);
                var color = link.Proxy ? Theme.Amber : Theme.Sky;
                Theme.Circle(graphics, point.X, point.Y, r * .03f, Color.FromArgb((int)(108 * intensity), color));
                Theme.Circle(graphics, point.X, point.Y, r * .010f, Color.FromArgb((int)(255 * intensity), Color.White));
            }
        }
    }
}
