// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Палитра и средства рисования интерфейса.
    /// </summary>
    internal static class Theme
    {
        /// <summary>
        /// Основной фон.
        /// </summary>
        public static readonly Color Ink = Rgb(12, 18, 30);

        /// <summary>
        /// Фон панелей.
        /// </summary>
        public static readonly Color Box = Rgb(20, 29, 44);

        /// <summary>
        /// Фон выделенных элементов.
        /// </summary>
        public static readonly Color Raised = Rgb(30, 43, 61);

        /// <summary>
        /// Цвет границ.
        /// </summary>
        public static readonly Color Stroke = Rgb(47, 62, 81);

        /// <summary>
        /// Основной цвет текста.
        /// </summary>
        public static readonly Color Text = Rgb(244, 248, 255);

        /// <summary>
        /// Цвет второстепенного текста.
        /// </summary>
        public static readonly Color Soft = Rgb(189, 203, 222);

        /// <summary>
        /// Цвет подсказок.
        /// </summary>
        public static readonly Color Hint = Rgb(143, 161, 185);

        /// <summary>
        /// Цвет основного действия и успешного состояния.
        /// </summary>
        public static readonly Color Mint = Rgb(64, 238, 197);

        /// <summary>
        /// Цвет текста на ярком фоне.
        /// </summary>
        public static readonly Color Deep = Rgb(4, 45, 43);

        /// <summary>
        /// Цвет предупреждения.
        /// </summary>
        public static readonly Color Amber = Rgb(255, 191, 110);

        /// <summary>
        /// Цвет ошибки.
        /// </summary>
        public static readonly Color Rose = Rgb(255, 134, 148);

        /// <summary>
        /// Цвет информационного акцента.
        /// </summary>
        public static readonly Color Sky = Rgb(112, 187, 255);

        /// <summary>
        /// Создать непрозрачный цвет.
        /// </summary>
        /// <param name="r">Красная составляющая.</param>
        /// <param name="g">Зелёная составляющая.</param>
        /// <param name="b">Синяя составляющая.</param>
        /// <returns>Цвет RGB.</returns>
        public static Color Rgb(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }

        /// <summary>
        /// Смешать два цвета.
        /// </summary>
        /// <param name="a">Начальный цвет.</param>
        /// <param name="b">Конечный цвет.</param>
        /// <param name="t">Доля конечного цвета от нуля до единицы.</param>
        /// <returns>Промежуточный цвет.</returns>
        public static Color Mix(Color a, Color b, float t)
        {
            return Rgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>
        /// Создать шрифт интерфейса.
        /// </summary>
        /// <param name="size">Размер в пикселях.</param>
        /// <param name="bold">Признак полужирного начертания.</param>
        /// <returns>Шрифт, который нужно освободить после рисования.</returns>
        public static Font Font(float size, bool bold = false)
        {
            return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        /// <summary>
        /// Подобрать масштаб по плотности экрана и рабочей области.
        /// </summary>
        /// <param name="width">Ширина макета.</param>
        /// <param name="height">Высота макета.</param>
        /// <returns>Коэффициент масштабирования.</returns>
        public static float Scale(int width, int height)
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Min(g.DpiX / 96f, Math.Min((area.Width - 16) / (float)width, (area.Height - 16) / (float)height));
        }

        /// <summary>
        /// Построить контур со скруглёнными углами.
        /// </summary>
        /// <param name="r">Границы фигуры.</param>
        /// <param name="radius">Радиус скругления.</param>
        /// <returns>Замкнутый графический контур.</returns>
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(Math.Min(r.Width, r.Height), radius * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// Вычислить границы рамки с учётом толщины линии.
        /// </summary>
        /// <param name="w">Ширина области.</param>
        /// <param name="h">Высота области.</param>
        /// <param name="stroke">Толщина обводки.</param>
        /// <returns>Контурный прямоугольник внутри элемента.</returns>
        public static RectangleF Frame(int w, int h, float stroke)
        {
            float m = (1 + Math.Max(1f, stroke)) / 2;
            return new RectangleF(m, m, Math.Max(1, w - 1 - 2 * m), Math.Max(1, h - 1 - 2 * m));
        }

        /// <summary>
        /// Нарисовать прямоугольник со скруглением.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="r">Границы фигуры.</param>
        /// <param name="radius">Радиус углов.</param>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="border">Цвет рамки.</param>
        /// <param name="stroke">Толщина обводки.</param>
        public static void Rect(Graphics g, RectangleF r, float radius, Color fill, Color border, float stroke = 1f)
        {
            using (var path = Round(r, radius))
            {
                if (fill.A > 0)
                    using (var b = new SolidBrush(fill))
                        g.FillPath(b, path);
                if (border.A > 0)
                    using (var p = new Pen(border, stroke))
                        g.DrawPath(p, path);
            }
        }

        /// <summary>
        /// Нарисовать заполненный круг.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="x">Координата по горизонтали.</param>
        /// <param name="y">Координата по вертикали.</param>
        /// <param name="radius">Радиус в пикселях.</param>
        /// <param name="color">Цвет рисования.</param>
        public static void Circle(Graphics g, float x, float y, float radius, Color color)
        {
            using (var b = new SolidBrush(color))
                g.FillEllipse(b, x - radius, y - radius, 2 * radius, 2 * radius);
        }

        /// <summary>
        /// Провести отрезок.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="c">Цвет линии.</param>
        /// <param name="x">Начальная абсцисса.</param>
        /// <param name="y">Начальная ордината.</param>
        /// <param name="x2">Конечная абсцисса.</param>
        /// <param name="y2">Конечная ордината.</param>
        /// <param name="weight">Толщина линии.</param>
        public static void Line(Graphics g, Color c, float x, float y, float x2, float y2, float weight = 1f)
        {
            using (var p = new Pen(c, weight))
                g.DrawLine(p, x, y, x2, y2);
        }

        /// <summary>
        /// Базовые параметры вывода текста без полей и мнемоник.
        /// </summary>
        public const TextFormatFlags Base = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        /// <summary>
        /// Однострочный вывод с многоточием.
        /// </summary>
        public const TextFormatFlags Row = Base | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        /// <summary>
        /// Перенос текста по словам.
        /// </summary>
        public const TextFormatFlags Wrap = Base | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;

        /// <summary>
        /// Нарисовать текст в заданных границах.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="value">Текст для вывода.</param>
        /// <param name="bounds">Область текста.</param>
        /// <param name="c">Цвет символов.</param>
        /// <param name="size">Размер шрифта в пикселях.</param>
        /// <param name="bold">Полужирное начертание.</param>
        /// <param name="flags">Параметры расположения и переноса.</param>
        public static void Write(Graphics g, string value, Rectangle bounds, Color c, float size,
            bool bold = false, TextFormatFlags flags = Row)
        {
            using (var f = Font(size, bold))
                TextRenderer.DrawText(g, value, f, bounds, c, flags);
        }

        /// <summary>
        /// Подобрать размер шрифта по ширине строки.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="value">Измеряемый текст.</param>
        /// <param name="width">Доступная ширина.</param>
        /// <param name="size">Исходный размер шрифта.</param>
        /// <param name="min">Минимальный размер шрифта.</param>
        /// <param name="bold">Полужирное начертание.</param>
        /// <returns>Размер шрифта в пикселях.</returns>
        public static float FittedSize(Graphics g, string value, int width, float size, float min, bool bold = true)
        {
            while (size > min)
            {
                using (var f = Font(size, bold))
                {
                    int measured = TextRenderer.MeasureText(g, value, f, Size.Empty, Base | TextFormatFlags.SingleLine).Width;
                    if (measured <= width)
                        break;
                    size = Math.Max(min, Math.Min(size - .5f, size * (width - 2f) / measured));
                }
            }
            return size;
        }

        /// <summary>
        /// Нарисовать значок относительно его центра.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="glyph">Вид значка.</param>
        /// <param name="cx">Абсцисса центра.</param>
        /// <param name="cy">Ордината центра.</param>
        /// <param name="size">Сторона значка в пикселях.</param>
        /// <param name="color">Цвет линий.</param>
        public static void Symbol(Graphics g, Glyph glyph, float cx, float cy, float size, Color color)
        {
            if (glyph == Glyph.None)
                return;
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx - size / 2f, cy - size / 2f);
            g.ScaleTransform(size / 24f, size / 24f);
            using (var p = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                Action<float, float, float, float> line = (x, y, x2, y2) => g.DrawLine(p, x, y, x2, y2);
                Action<float, float, float, float> box = (x, y, w, h) => Rect(
                    g, new RectangleF(x, y, w, h), 2, Color.Transparent, color, 1.8f);
                switch (glyph)
                {
                    case Glyph.Logo:
                        p.Width = 2.8f;
                        line(3, 19, 9, 19);
                        g.DrawArc(p, 6, 13, 6, 6, 0, 90);
                        line(12, 16, 12, 8);
                        g.DrawArc(p, 12, 5, 6, 6, 180, 90);
                        line(15, 5, 21, 5);
                        Circle(g, 3, 19, 2.9f, color);
                        Circle(g, 21, 5, 2.9f, color);
                        Rect(g, new RectangleF(8.5f, 8.5f, 7, 7), 1.6f, Mint, Color.Transparent);
                        break;
                    case Glyph.Apps:
                        box(3, 3, 7, 7);
                        box(14, 3, 7, 7);
                        box(3, 14, 7, 7);
                        box(14, 14, 7, 7);
                        break;
                    case Glyph.Plus:
                        line(4, 12, 20, 12);
                        line(12, 4, 12, 20);
                        break;
                    case Glyph.Left:
                        line(20, 12, 4, 12);
                        line(10, 6, 4, 12);
                        line(10, 18, 4, 12);
                        break;
                    case Glyph.Right:
                        line(4, 12, 20, 12);
                        line(14, 6, 20, 12);
                        line(14, 18, 20, 12);
                        break;
                    case Glyph.Routes:
                        line(3, 18, 7, 18);
                        line(7, 18, 16, 6);
                        line(16, 6, 21, 6);
                        line(17, 2, 21, 6);
                        line(21, 6, 17, 10);
                        line(3, 6, 7, 6);
                        line(7, 6, 9, 9);
                        line(15, 15, 17, 18);
                        line(17, 18, 21, 18);
                        line(17, 14, 21, 18);
                        line(21, 18, 17, 22);
                        break;
                    case Glyph.Minimize:
                        line(5, 12, 19, 12);
                        break;
                    case Glyph.Maximize:
                        box(4, 4, 16, 16);
                        break;
                    case Glyph.Restore:
                        box(4, 8, 12, 12);
                        line(8, 5, 8, 4);
                        line(8, 4, 20, 4);
                        line(20, 4, 20, 16);
                        line(20, 16, 19, 16);
                        break;
                    case Glyph.Expand:
                    case Glyph.Collapse:
                        int outer = glyph == Glyph.Expand ? 3 : 9, inner = 12 - outer;
                        foreach (int x in new[] { outer, 24 - outer })
                            foreach (int y in new[] { outer, 24 - outer })
                            {
                                line(x, y, x < 12 ? inner : 24 - inner, y);
                                line(x, y, x, y < 12 ? inner : 24 - inner);
                            }
                        break;
                    case Glyph.Globe:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        g.DrawEllipse(p, 8, 2, 8, 20);
                        line(2, 12, 22, 12);
                        break;
                    case Glyph.Pin:
                        g.DrawEllipse(p, 9, 7, 6, 6);
                        g.DrawBezier(p, 12, 22, 8, 18, 4, 15, 4, 10);
                        g.DrawArc(p, 4, 2, 16, 16, 180, 180);
                        g.DrawBezier(p, 20, 10, 20, 15, 16, 18, 12, 22);
                        break;
                    case Glyph.Signal:
                        p.Width = 2.7f;
                        for (int i = 0; i < 4; i++)
                            line(4 + 5 * i, 19, 4 + 5 * i, 16 - i * 4);
                        break;
                    case Glyph.Close:
                        line(5, 5, 19, 19);
                        line(5, 19, 19, 5);
                        break;
                    case Glyph.Info:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(12, 11, 12, 16);
                        Circle(g, 12, 7.5f, 1.2f, color);
                        break;
                    case Glyph.Server:
                        box(2, 3, 20, 7);
                        box(2, 14, 20, 7);
                        Circle(g, 6, 6.5f, 1, color);
                        Circle(g, 6, 17.5f, 1, color);
                        break;
                    case Glyph.Port:
                        line(10, 3, 6, 21);
                        line(18, 3, 14, 21);
                        line(4, 8, 21, 8);
                        line(3, 16, 20, 16);
                        break;
                    case Glyph.User:
                        g.DrawEllipse(p, 8, 3, 8, 8);
                        g.DrawArc(p, 4, 14, 16, 12, 180, 180);
                        break;
                    case Glyph.Key:
                        g.DrawEllipse(p, 12, 2, 10, 10);
                        line(13, 11, 3, 21);
                        line(4, 20, 7, 23);
                        line(8, 16, 10, 18);
                        break;
                    case Glyph.Eye:
                    case Glyph.EyeOff:
                        g.DrawBezier(p, 1.5f, 12, 7, 2, 17, 2, 22.5f, 12);
                        g.DrawBezier(p, 1.5f, 12, 7, 22, 17, 22, 22.5f, 12);
                        g.DrawEllipse(p, 9, 9, 6, 6);
                        if (glyph == Glyph.EyeOff)
                        {
                            using (var clear = new Pen(Box, 4))
                                g.DrawLine(clear, 3, 2, 22, 21);
                            line(3, 3, 21, 21);
                        }
                        break;
                    case Glyph.Lock:
                        box(5, 10, 14, 11);
                        g.DrawArc(p, 8, 2, 8, 8, 180, 180);
                        line(8, 6, 8, 10);
                        line(16, 6, 16, 10);
                        line(12, 14, 12, 17);
                        break;
                    case Glyph.Edit:
                        g.DrawPolygon(p, new[] { new Point(3, 21), new Point(4, 16), new Point(17, 3),
                            new Point(21, 7), new Point(8, 20) });
                        line(14, 6, 18, 10);
                        break;
                    case Glyph.Remove:
                        line(3, 6, 21, 6);
                        line(9, 3, 15, 3);
                        line(5, 6, 6, 21);
                        line(6, 21, 18, 21);
                        line(18, 21, 19, 6);
                        line(10, 10, 10, 17);
                        line(14, 10, 14, 17);
                        break;
                    case Glyph.Pulse:
                        g.DrawLines(p, new[] { new Point(1, 12), new Point(6, 12), new Point(10, 3),
                            new Point(14, 21), new Point(18, 12), new Point(23, 12) });
                        break;
                    case Glyph.Power:
                        p.Width = 2.25f;
                        line(12, 2, 12, 11);
                        g.DrawArc(p, 3, 3, 18, 18, -48, 276);
                        break;
                    case Glyph.Shield:
                        g.DrawLines(p, new[] { new Point(3, 11), new Point(3, 6), new Point(12, 2),
                            new Point(21, 6), new Point(21, 11) });
                        g.DrawBezier(p, 3, 11, 3, 16, 7, 20, 12, 22);
                        g.DrawBezier(p, 21, 11, 21, 16, 17, 20, 12, 22);
                        line(8, 12, 11, 15);
                        line(11, 15, 16, 9);
                        break;
                    case Glyph.Undo:
                        g.DrawArc(p, 3, 3, 18, 18, -155, 286);
                        line(3, 3, 3, 9);
                        line(3, 9, 9, 9);
                        break;
                    case Glyph.Warn:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(12, 7, 12, 13);
                        Circle(g, 12, 17, 1.2f, color);
                        break;
                    case Glyph.Done:
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        line(7, 12, 11, 16);
                        line(11, 16, 17, 9);
                        break;
                    case Glyph.File:
                        box(4, 2, 16, 20);
                        line(8, 7, 16, 7);
                        line(8, 12, 16, 12);
                        line(8, 17, 13, 17);
                        break;
                    case Glyph.Copy:
                        box(8, 8, 13, 13);
                        line(16, 4, 16, 2);
                        line(16, 2, 2, 2);
                        line(2, 2, 2, 16);
                        line(2, 16, 4, 16);
                        break;
                    case Glyph.Folder:
                        g.DrawPolygon(p, new[] { new Point(2, 4), new Point(9, 4), new Point(12, 7),
                            new Point(22, 7), new Point(22, 20), new Point(2, 20) });
                        line(2, 10, 22, 10);
                        break;
                }
            }
            g.Restore(saved);
        }
    }
}
