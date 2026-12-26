// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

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
        public static readonly Color Ink = Rgb(12, 19, 32);

        /// <summary>
        /// Фон панелей.
        /// </summary>
        public static readonly Color Box = Rgb(19, 30, 46);

        /// <summary>
        /// Фон выделенных элементов.
        /// </summary>
        public static readonly Color Raised = Rgb(27, 43, 64);

        /// <summary>
        /// Цвет границ.
        /// </summary>
        public static readonly Color Stroke = Rgb(37, 51, 72);

        /// <summary>
        /// Основной цвет текста.
        /// </summary>
        public static readonly Color Text = Rgb(243, 247, 255);

        /// <summary>
        /// Цвет второстепенного текста.
        /// </summary>
        public static readonly Color Soft = Rgb(161, 177, 200);

        /// <summary>
        /// Цвет подсказок.
        /// </summary>
        public static readonly Color Hint = Rgb(137, 158, 185);

        /// <summary>
        /// Цвет основного действия и успешного состояния.
        /// </summary>
        public static readonly Color Mint = Rgb(81, 229, 196);

        /// <summary>
        /// Цвет текста на ярком фоне.
        /// </summary>
        public static readonly Color Deep = Rgb(6, 40, 37);

        /// <summary>
        /// Цвет предупреждения.
        /// </summary>
        public static readonly Color Amber = Rgb(255, 199, 136);

        /// <summary>
        /// Цвет ошибки.
        /// </summary>
        public static readonly Color Rose = Rgb(255, 165, 154);

        /// <summary>
        /// Цвет информационного акцента.
        /// </summary>
        public static readonly Color Sky = Rgb(119, 183, 255);

        /// <summary>
        /// Фон постоянной боковой панели.
        /// </summary>
        public static readonly Color Sidebar = Rgb(15, 25, 41);

        /// <summary>
        /// Контур полей ввода и кнопок.
        /// </summary>
        public static readonly Color Outline = Rgb(49, 67, 91);

        /// <summary>
        /// Выбранная строка навигации.
        /// </summary>
        public static readonly Color Selection = Rgb(23, 51, 56);

        /// <summary>
        /// Подложка заголовка группы подключений.
        /// </summary>
        public static readonly Color Subhead = Rgb(23, 37, 57);

        /// <summary>
        /// Назначить системное оформление окну элемента управления.
        /// </summary>
        /// <param name="handle">Дескриптор элемента.</param>
        /// <param name="application">Имя набора стилей Windows.</param>
        /// <param name="part">Необязательное имя компонента.</param>
        /// <returns>Результат применения стиля Windows.</returns>
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SetWindowTheme(IntPtr handle, string application, string part);

        /// <summary>
        /// Подобрать тёмную полосу прокрутки, сохраняя системный вид в контрастном режиме.
        /// </summary>
        /// <param name="control">Элемент с системной прокруткой.</param>
        public static void DarkScroll(Control control)
        {
            control.HandleCreated += (sender, args) =>
            {
                if (Application.RenderWithVisualStyles && !SystemInformation.HighContrast)
                    SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
            };
        }

        /// <summary>
        /// Создать непрозрачный цвет.
        /// </summary>
        /// <param name="red">Красная составляющая.</param>
        /// <param name="green">Зелёная составляющая.</param>
        /// <param name="blue">Синяя составляющая.</param>
        /// <returns>Цвет RGB.</returns>
        public static Color Rgb(int red, int green, int blue)
        {
            return Color.FromArgb(red, green, blue);
        }

        /// <summary>
        /// Смешать два цвета.
        /// </summary>
        /// <param name="firstColor">Начальный цвет.</param>
        /// <param name="secondColor">Конечный цвет.</param>
        /// <param name="fraction">Доля конечного цвета от нуля до единицы.</param>
        /// <returns>Промежуточный цвет.</returns>
        public static Color Mix(Color firstColor, Color secondColor, float fraction)
        {
            return Rgb(
                (int)(firstColor.R + (secondColor.R - firstColor.R) * fraction),
                (int)(firstColor.G + (secondColor.G - firstColor.G) * fraction),
                (int)(firstColor.B + (secondColor.B - firstColor.B) * fraction));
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
            using (var graphics = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Min(graphics.DpiX / 96f, Math.Min((area.Width - 16) / (float)width, (area.Height - 16) / (float)height));
        }

        /// <summary>
        /// Построить контур со скруглёнными углами.
        /// </summary>
        /// <param name="bounds">Границы фигуры.</param>
        /// <param name="radius">Радиус скругления.</param>
        /// <returns>Замкнутый графический контур.</returns>
        public static GraphicsPath Round(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), radius * 2);
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>
        /// Вычислить границы рамки с учётом толщины линии.
        /// </summary>
        /// <param name="width">Ширина области.</param>
        /// <param name="height">Высота области.</param>
        /// <param name="stroke">Толщина обводки.</param>
        /// <returns>Контурный прямоугольник внутри элемента.</returns>
        public static RectangleF Frame(int width, int height, float stroke)
        {
            float margin = (1 + Math.Max(1f, stroke)) / 2;
            return new RectangleF(margin, margin, Math.Max(1, width - 1 - 2 * margin), Math.Max(1, height - 1 - 2 * margin));
        }

        /// <summary>
        /// Нарисовать прямоугольник со скруглением.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="bounds">Границы фигуры.</param>
        /// <param name="radius">Радиус углов.</param>
        /// <param name="fill">Цвет заливки.</param>
        /// <param name="border">Цвет рамки.</param>
        /// <param name="stroke">Толщина обводки.</param>
        public static void Rect(Graphics graphics, RectangleF bounds, float radius, Color fill, Color border, float stroke = 1f)
        {
            using (var path = Round(bounds, radius))
            {
                if (fill.A > 0)
                    using (var brush = new SolidBrush(fill))
                        graphics.FillPath(brush, path);
                if (border.A > 0)
                    using (var pen = new Pen(border, stroke))
                        graphics.DrawPath(pen, path);
            }
        }

        /// <summary>
        /// Нарисовать заполненный круг.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="centerX">Координата по горизонтали.</param>
        /// <param name="centerY">Координата по вертикали.</param>
        /// <param name="radius">Радиус в пикселях.</param>
        /// <param name="color">Цвет рисования.</param>
        public static void Circle(Graphics graphics, float centerX, float centerY, float radius, Color color)
        {
            using (var brush = new SolidBrush(color))
                graphics.FillEllipse(brush, centerX - radius, centerY - radius, 2 * radius, 2 * radius);
        }

        /// <summary>
        /// Провести отрезок.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="color">Цвет линии.</param>
        /// <param name="startX">Начальная абсцисса.</param>
        /// <param name="startY">Начальная ордината.</param>
        /// <param name="x2">Конечная абсцисса.</param>
        /// <param name="y2">Конечная ордината.</param>
        /// <param name="weight">Толщина линии.</param>
        public static void Line(Graphics graphics, Color color, float startX, float startY, float x2, float y2, float weight = 1f)
        {
            using (var pen = new Pen(color, weight))
                graphics.DrawLine(pen, startX, startY, x2, y2);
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
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="value">Текст для вывода.</param>
        /// <param name="bounds">Область текста.</param>
        /// <param name="color">Цвет символов.</param>
        /// <param name="size">Размер шрифта в пикселях.</param>
        /// <param name="bold">Полужирное начертание.</param>
        /// <param name="flags">Параметры расположения и переноса.</param>
        public static void Write(Graphics graphics, string value, Rectangle bounds, Color color, float size,
            bool bold = false, TextFormatFlags flags = Row)
        {
            using (var font = Font(size, bold))
                TextRenderer.DrawText(graphics, value, font, bounds, color, flags);
        }

        /// <summary>
        /// Подобрать размер шрифта по ширине строки.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="value">Измеряемый текст.</param>
        /// <param name="width">Доступная ширина.</param>
        /// <param name="size">Исходный размер шрифта.</param>
        /// <param name="min">Минимальный размер шрифта.</param>
        /// <param name="bold">Полужирное начертание.</param>
        /// <returns>Размер шрифта в пикселях.</returns>
        public static float FittedSize(Graphics graphics, string value, int width, float size, float min, bool bold = true)
        {
            while (size > min)
            {
                using (var font = Font(size, bold))
                {
                    int measured = TextRenderer.MeasureText(graphics, value, font, Size.Empty, Base | TextFormatFlags.SingleLine).Width;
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
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="glyph">Вид значка.</param>
        /// <param name="cx">Абсцисса центра.</param>
        /// <param name="cy">Ордината центра.</param>
        /// <param name="size">Сторона значка в пикселях.</param>
        /// <param name="color">Цвет линий.</param>
        public static void Symbol(Graphics graphics, Glyph glyph, float cx, float cy, float size, Color color)
        {
            if (glyph == Glyph.None)
                return;
            var saved = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TranslateTransform(cx - size / 2f, cy - size / 2f);
                graphics.ScaleTransform(size / 24f, size / 24f);
                using (var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    new GlyphPainter(graphics, pen).Draw(glyph);
            }
            finally
            {
                graphics.Restore(saved);
            }
        }
    }
}
