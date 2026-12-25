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
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(cx - size / 2f, cy - size / 2f);
                g.ScaleTransform(size / 24f, size / 24f);
                using (var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    new GlyphPainter(g, pen).Draw(glyph);
            }
            finally
            {
                g.Restore(saved);
            }
        }
    }
}
