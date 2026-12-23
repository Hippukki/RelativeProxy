// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Панель состояния туннеля с картой и пояснением.
    /// </summary>
    internal sealed class TunnelStatus : Control
    {
        /// <summary>
        /// Масштаб панели.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Заголовок состояния.
        /// </summary>
        string title = "";

        /// <summary>
        /// Пояснение к состоянию.
        /// </summary>
        string detail = "";

        /// <summary>
        /// Подпись текущего режима.
        /// </summary>
        string category = "";

        /// <summary>
        /// Цвет признака состояния.
        /// </summary>
        Color accent = Theme.Hint;

        /// <summary>
        /// Изображение фона для текущего размера панели.
        /// </summary>
        Bitmap art;

        /// <summary>
        /// Создать панель состояния.
        /// </summary>
        /// <param name="s">Масштаб интерфейса.</param>
        public TunnelStatus(float s)
        {
            scale = s;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            AccessibleRole = AccessibleRole.StatusBar;
            TabStop = false;
        }

        /// <summary>
        /// Обновить режим, заголовок и пояснение.
        /// </summary>
        /// <param name="code">Код состояния.</param>
        /// <param name="heading">Заголовок.</param>
        /// <param name="body">Пояснение.</param>
        /// <param name="warning">Признак предупреждения.</param>
        public void Set(string code, string heading, string body, bool warning)
        {
            title = heading;
            detail = body;
            bool failed = code == "HELD" || code == "UNSAFE" || code == "ERROR";
            accent = failed ? Theme.Rose : warning ? Theme.Amber : code == "ONLINE" || code == "TEST" ? Theme.Mint :
                code == "OFF" ? Theme.Soft : Theme.Sky;
            category = code == "TEST" ? "ПРОВЕРКА ПРОКСИ" : warning ? "ТРЕБУЕТ ВНИМАНИЯ" : "РЕЖИМ TUN";
            AccessibleName = title;
            AccessibleDescription = detail;
            Invalidate();
        }

        /// <summary>
        /// Перевести размер в пиксели.
        /// </summary>
        /// <param name="n">Размер в единицах макета.</param>
        /// <returns>Масштабированный размер.</returns>
        int P(float n)
        {
            return (int)Math.Round(n * scale);
        }

        /// <summary>
        /// Признак вертикальной компоновки.
        /// </summary>
        bool Stacked
        {
            get
            {
                return Width < P(550) && Height > P(155);
            }
        }

        /// <summary>
        /// Высота карты в текущей компоновке.
        /// </summary>
        float WorldHeight
        {
            get
            {
                return Stacked ? Math.Min(Height * .58f, P(136)) : Math.Min(Height, Width * .239f);
            }
        }

        /// <summary>
        /// Обновить фон при изменении размера и нарисовать состояние.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (art == null || art.Size != ClientSize)
            {
                if (art != null)
                    art.Dispose();
                art = new Bitmap(Width, Height);
                using (var canvas = Graphics.FromImage(art))
                    PaintArt(canvas);
            }
            g.DrawImageUnscaled(art, 0, 0);
            bool compact = Height < P(140);
            int pad = P(compact ? 18 : 24), lineY = P(compact ? 19 : 26);
            int width = Stacked ? Width - 2 * pad : Width - pad - (int)(WorldHeight * 1.52f);
            Theme.Circle(g, pad + P(7), lineY, 8 * scale, Color.FromArgb(32, accent));
            Theme.Circle(g, pad + P(7), lineY, 4 * scale, accent);
            Theme.Write(g, category, new Rectangle(pad + P(22), lineY - P(11), width - P(22), P(22)), accent, 11.5f * scale, true);
            float size = Theme.FittedSize(g, title, width, (compact ? 24 : 29) * scale, 17 * scale);
            int y = lineY + P(compact ? 9 : 11), titleHeight = P(compact ? 32 : 40);
            Theme.Write(g, title, new Rectangle(pad, y, width, titleHeight), Theme.Text, size, true);
            int bodyY = y + titleHeight + P(compact ? 2 : 6);
            var box = new Rectangle(pad, bodyY, Stacked ? width - P(34) : width, Height - bodyY - P(compact ? 6 : 11));
            float bodySize = compact ? 13.5f : 15;
            while (bodySize > 11)
            {
                using (var f = Theme.Font(bodySize * scale))
                    if (TextRenderer.MeasureText(g, detail, f, new Size(box.Width, 10000), Theme.Base | TextFormatFlags.WordBreak).Height <= box.Height)
                        break;
                bodySize -= .5f;
            }
            Theme.Write(g, detail, box, Theme.Rgb(198, 218, 231), bodySize * scale, false, Theme.Wrap);
        }

        /// <summary>
        /// Сохранённое изображение карты высокого разрешения.
        /// </summary>
        Bitmap world;

        /// <summary>
        /// Нарисовать фон панели и видимую часть карты.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        void PaintArt(Graphics g)
        {
            g.Clear(Theme.Ink);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (world == null)
            {
                float density = Math.Max(2, scale * 1.5f);
                world = new Bitmap((int)Math.Ceiling(240 * density), (int)Math.Ceiling(152 * density));
                using (var c = Graphics.FromImage(world))
                {
                    c.SmoothingMode = SmoothingMode.AntiAlias;
                    c.ScaleTransform(density, density);
                    c.TranslateTransform(-308, 0);
                    for (int y = 8; y < 150; y += 13)
                        for (int x = 320; x < 555; x += 13)
                            Theme.Circle(c, x, y, .7f, Color.FromArgb((x - 280) / 5, Theme.Soft));
                    DrawWorld(c);
                }
            }
            var frame = Theme.Frame(Width, Height, scale);
            using (var path = Theme.Round(frame, 17 * scale))
            using (var fill = new LinearGradientBrush(new Point(-1, 0), new Point(Width + 1, Height),
                    Theme.Rgb(22, 34, 53), Theme.Rgb(14, 62, 70)))
            {
                g.FillPath(fill, path);
                var state = g.Save();
                g.SetClip(path);
                float factor = WorldHeight / 138f;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(world, new RectangleF(Width - 240 * factor, Height - WorldHeight, 240 * factor, 152 * factor));
                if (Stacked)
                {
                    var color = Theme.Rgb(18, 48, 62);
                    using (var fog = new LinearGradientBrush(new Point(0, 0), new Point(0, Height + 1), color, color))
                    {
                        fog.InterpolationColors = new ColorBlend(4)
                        {
                            Positions = new[] { 0f, .3f, .62f, 1f },
                            Colors = new[]{Color.FromArgb(0,color),Color.FromArgb(80,color),
                                Color.FromArgb(190,color),Color.FromArgb(0,color)}
                        };
                        g.FillRectangle(fog, 0, 0, Width, Height);
                    }
                }
                g.Restore(state);
                using (var edge = new Pen(Theme.Rgb(37, 66, 79), scale))
                    g.DrawPath(edge, path);
            }
        }
        // Очертания материков заданы парами долготы и широты.

        /// <summary>
        /// Контуры материков в географических координатах.
        /// </summary>
        static readonly int[][] Shapes ={
            new[]{-17,15, -12,27, -5,36, 10,37, 15,33, 23,32, 32,31, 39,18, 45,11, 51,12, 49,5,
                  42,-2, 39,-12, 35,-18, 35,-25, 26,-34, 17,-34, 11,-17, 14,-4, 8,4, -5,5, -12,9},
            new[]{-9,36, -10,43, -1,44, -5,49, 5,52, 12,55, 22,54, 27,60, 39,64, 46,68, 61,66,
                  69,73, 82,70, 96,77, 117,74, 123,69, 156,69, 162,60, 150,55, 143,50, 140,44,
                  133,42, 127,34, 120,39, 121,30, 109,20, 109,12, 105,9, 100,15, 103,3, 98,8, 92,22,
                  85,19, 77,7, 71,19, 62,25, 55,26, 48,31, 51,25, 57,23, 55,17, 44,12, 36,29, 34,35,
                  26,36, 32,41, 38,41, 41,45, 33,45, 28,43, 26,40, 23,38, 22,35, 18,41, 12,45, 17,39,
                  16,37, 10,44, 5,43, 1,42, -3,36},
            new[]{5,58, 12,65, 20,70, 30,71, 41,67, 25,66, 27,61, 21,59, 20,64, 16,56, 12,55, 10,59},
            new[]{-7,50, -3,52, -6,57, -3,59, 2,52}, new[]{-11,51, -9,55, -6,54, -6,51},
            new[]{-24,64, -21,67, -13,66, -14,63}, new[]{-54,59, -66,70, -75,79, -40,83, -19,80, -24,69},
            new[]{-82,12, -62,9, -49,1, -35,-6, -45,-22, -66,-53, -73,-46, -80,-12},
            new[]{47,-14,50,-12,48,-23,44,-25}, new[]{47,46, 51,48, 54,40, 52,36,48,39}
        };

        /// <summary>
        /// Проверить попадание точки в контур суши.
        /// </summary>
        /// <param name="lon">Долгота.</param>
        /// <param name="lat">Широта.</param>
        /// <returns>Истина для точки на суше.</returns>
        static bool Land(double lon, double lat)
        {
            bool land = false;
            foreach (var shape in Shapes)
            {
                bool inside = false;
                for (int i = 0, j = shape.Length - 2; i < shape.Length; j = i, i += 2)
                    if ((shape[i + 1] > lat) != (shape[j + 1] > lat) &&
                        lon < (shape[j] - shape[i]) * (lat - shape[i + 1]) / (shape[j + 1] - shape[i + 1]) + shape[i])
                        inside = !inside;
                if (inside)
                    land = !land;
            }
            return land;
        }

        /// <summary>
        /// Нарисовать карту по географическим контурам.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        static void DrawWorld(Graphics g)
        {
            const float cx = 459, cy = 124, r = 106;
            const double deg = Math.PI / 180;
            double sin = Math.Sin(24 * deg), cos = Math.Cos(24 * deg);
            var ice = Theme.Rgb(91, 246, 217);
            for (int i = 21; i > 0; i--)
                Theme.Circle(g, cx, cy, r + i, Color.FromArgb(3, ice));
            using (var ocean = new LinearGradientBrush(new Point(351, 16), new Point(568, 159),
                Theme.Rgb(21, 101, 103), Theme.Rgb(11, 38, 56)))
                g.FillEllipse(ocean, cx - r, cy - r, 2 * r, 2 * r);
            using (var rim = new Pen(Color.FromArgb(96, ice), 1f))
                g.DrawEllipse(rim, cx - r, cy - r, 2 * r, 2 * r);
            for (double lat = -64; lat < 89; lat += 1.95)
            {
                double cl = Math.Cos(lat * deg), sl = Math.Sin(lat * deg);
                for (double lon = -123; lon < 190; lon += 1.95 / cl)
                {
                    double y = sl * cos - cl * Math.Cos((lon - 26) * deg) * sin;
                    double z = sl * sin + cl * Math.Cos((lon - 26) * deg) * cos;
                    double x = cl * Math.Sin((lon - 26) * deg);
                    if (z <= .04)
                        continue;
                    float sx = (float)(cx + r * (x * .966 - y * .259)), sy = (float)(cy - r * (y * .966 + x * .259));
                    if (sy > 140 || sx > 550)
                        continue;
                    bool land = Land(lon, lat);
                    int alpha = (int)((land ? 160 : 38) * (.48 + .52 * z) * (1.12 - .0035 * sy));
                    Theme.Circle(g, sx, sy, (float)((land ? 1.18 : .70) * (.62 + z * .38)), Color.FromArgb(alpha, ice));
                }
            }
            using (var arc = new Pen(Color.FromArgb(190, ice), 1.35f))
            {
                g.DrawBezier(arc, 364, 110, 391, 65, 433, 50, 463, 69);
                g.DrawBezier(arc, 463, 69, 486, 24, 521, 8, 557, 23);
                arc.Color = Color.FromArgb(137, ice);
                arc.Width = 1f;
                g.DrawBezier(arc, 397, 143, 405, 88, 487, 75, 517, 99);
                g.DrawBezier(arc, 463, 69, 427, 12, 377, 7, 353, 61);
                arc.DashPattern = new float[] { 3, 4 };
                g.DrawBezier(arc, 463, 69, 487, 58, 509, 71, 517, 99);
            }
            foreach (var pt in new[] { new Point(364, 110), new Point(463, 69), new Point(517, 99), new Point(353, 61) })
            {
                for (int d = 12; d > 3; d -= 2)
                    Theme.Circle(g, pt.X, pt.Y, d, Color.FromArgb(24, ice));
                Theme.Circle(g, pt.X, pt.Y, 3.8f, Theme.Mint);
                Theme.Circle(g, pt.X, pt.Y, 2.1f, Color.White);
            }
        }

        /// <summary>
        /// Освободить изображения панели.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && art != null)
            {
                art.Dispose();
                art = null;
            }
            if (disposing && world != null)
            {
                world.Dispose();
                world = null;
            }
            base.Dispose(disposing);
        }
    }
}
