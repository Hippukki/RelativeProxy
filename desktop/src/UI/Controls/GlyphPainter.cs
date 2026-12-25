// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Drawing;

namespace RelativeProxy
{
    /// <summary>
    /// Геометрия знаков в общей системе координат 24 × 24. Преобразование и ресурсы принадлежат вызывающему коду.
    /// </summary>
    internal readonly struct GlyphPainter
    {
        /// <summary>
        /// Поверхность с применённым масштабом и смещением.
        /// </summary>
        readonly Graphics canvas;

        /// <summary>
        /// Перо для линий одного значка.
        /// </summary>
        readonly Pen pen;

        /// <summary>
        /// Цвет сплошных элементов и контура.
        /// </summary>
        readonly Color color;

        /// <summary>
        /// Подготовить примитивы на время одной отрисовки.
        /// </summary>
        /// <param name="canvas">Масштабированная поверхность.</param>
        /// <param name="pen">Перо с закруглёнными концами линий.</param>
        public GlyphPainter(Graphics canvas, Pen pen)
        {
            this.canvas = canvas;
            this.pen = pen;
            color = pen.Color;
        }

        /// <summary>
        /// Нарисовать угловые метки QR-кода.
        /// </summary>
        void DrawQr()
        {
            canvas.DrawRectangle(pen, 3, 3, 6, 6);
            canvas.DrawRectangle(pen, 15, 3, 6, 6);
            canvas.DrawRectangle(pen, 3, 15, 6, 6);
            Line(15, 15, 18, 15);
            Line(15, 15, 15, 21);
            Line(21, 18, 21, 21);
            Line(19, 21, 21, 21);
        }

        /// <summary>
        /// Нарисовать три ползунка разной длины.
        /// </summary>
        void DrawSettings()
        {
            foreach (int center in new[] { 6, 12, 18 })
            {
                int position = center == 12 ? 8 : 16;
                Line(3, center, position - 2, center);
                Line(position + 2, center, 21, center);
                canvas.DrawEllipse(pen, position - 2, center - 2, 4, 4);
            }
        }

        /// <summary>
        /// Нарисовать переход к подробностям.
        /// </summary>
        void DrawChevron()
        {
            Line(9, 5, 16, 12);
            Line(16, 12, 9, 19);
        }

        /// <summary>
        /// Нарисовать лупу.
        /// </summary>
        void DrawSearch()
        {
            canvas.DrawEllipse(pen, 3, 3, 13, 13);
            Line(15, 15, 21, 21);
        }

        /// <summary>
        /// Нарисовать меню действий.
        /// </summary>
        void DrawMore()
        {
            foreach (int center in new[] { 5, 12, 19 })
                Theme.Circle(canvas, center, 12, 1.5f, color);
        }

        /// <summary>
        /// Нарисовать воспроизведение.
        /// </summary>
        void DrawPlay()
        {
            canvas.DrawEllipse(pen, 2, 2, 20, 20);
            canvas.DrawPolygon(pen, new[] { new Point(10, 8), new Point(16, 12), new Point(10, 16) });
        }

        /// <summary>
        /// Нарисовать портфель профиля.
        /// </summary>
        void DrawBriefcase()
        {
            Outline(2, 7, 20, 14);
            Line(8, 7, 8, 3);
            Line(8, 3, 16, 3);
            Line(16, 3, 16, 7);
            Line(3, 13, 21, 13);
            Line(12, 12, 12, 15);
        }

        /// <summary>
        /// Нарисовать набор серверов.
        /// </summary>
        void DrawLayers()
        {
            canvas.DrawPolygon(pen, new[] { new Point(2, 8), new Point(12, 3), new Point(22, 8), new Point(12, 13) });
            foreach (int top in new[] { 12, 16 })
            {
                Line(2, top, 12, top + 5);
                Line(12, top + 5, 22, top);
            }
        }

        /// <summary>
        /// Нарисовать отметку избранного.
        /// </summary>
        void DrawStar()
        {
            canvas.DrawPolygon(pen, new[] { new Point(12, 2), new Point(15, 9), new Point(22, 9),
                new Point(17, 14), new Point(19, 21), new Point(12, 17), new Point(5, 21),
                new Point(7, 14), new Point(2, 9), new Point(9, 9) });
        }

        /// <summary>
        /// Нарисовать столбцы расхода.
        /// </summary>
        void DrawChart()
        {
            Line(4, 3, 4, 21);
            Line(4, 21, 22, 21);
            Line(9, 11, 9, 16);
            Line(14, 6, 14, 16);
            Line(19, 13, 19, 16);
        }

        /// <summary>
        /// Нарисовать отрезок текущим пером.
        /// </summary>
        /// <param name="startX">Начальная координата по горизонтали.</param>
        /// <param name="startY">Начальная координата по вертикали.</param>
        /// <param name="endX">Конечная координата по горизонтали.</param>
        /// <param name="endY">Конечная координата по вертикали.</param>
        void Line(float startX, float startY, float endX, float endY) =>
            canvas.DrawLine(pen, startX, startY, endX, endY);

        /// <summary>
        /// Нарисовать скруглённую рамку без заливки.
        /// </summary>
        /// <param name="left">Левый край.</param>
        /// <param name="top">Верхний край.</param>
        /// <param name="width">Ширина рамки.</param>
        /// <param name="height">Высота рамки.</param>
        void Outline(float left, float top, float width, float height) =>
            Theme.Rect(canvas, new RectangleF(left, top, width, height), 2, Color.Transparent, color, 1.8f);

        /// <summary>
        /// Выбрать рисунок по значению перечисления.
        /// </summary>
        /// <param name="glyph">Вид значка.</param>
        public void Draw(Glyph glyph)
        {
            switch (glyph)
            {
                case Glyph.Chevron:
                    DrawChevron();
                    return;
                case Glyph.Search:
                    DrawSearch();
                    return;
                case Glyph.Qr:
                    DrawQr();
                    return;
                case Glyph.More:
                    DrawMore();
                    return;
                case Glyph.Play:
                    DrawPlay();
                    return;
                case Glyph.Briefcase:
                    DrawBriefcase();
                    return;
                case Glyph.Layers:
                    DrawLayers();
                    return;
                case Glyph.Star:
                    DrawStar();
                    return;
                case Glyph.Settings:
                    DrawSettings();
                    return;
                case Glyph.Chart:
                    DrawChart();
                    return;
                case Glyph.Logo:
                    DrawLogo();
                    return;
                case Glyph.Apps:
                    DrawApps();
                    return;
                case Glyph.Plus:
                    DrawPlus();
                    return;
                case Glyph.Left:
                    DrawLeft();
                    return;
                case Glyph.Right:
                    DrawRight();
                    return;
                case Glyph.Routes:
                    DrawRoutes();
                    return;
                case Glyph.Minimize:
                    DrawMinimize();
                    return;
                case Glyph.Maximize:
                    DrawMaximize();
                    return;
                case Glyph.Restore:
                    DrawRestore();
                    return;
                case Glyph.Expand:
                case Glyph.Collapse:
                    DrawSize(glyph);
                    return;
                case Glyph.Globe:
                    DrawGlobe();
                    return;
                case Glyph.Pin:
                    DrawPin();
                    return;
                case Glyph.Signal:
                    DrawSignal();
                    return;
                case Glyph.Close:
                    DrawClose();
                    return;
                case Glyph.Info:
                    DrawInfo();
                    return;
                case Glyph.Server:
                    DrawServer();
                    return;
                case Glyph.Port:
                    DrawPort();
                    return;
                case Glyph.User:
                    DrawUser();
                    return;
                case Glyph.Key:
                    DrawKey();
                    return;
                case Glyph.Eye:
                case Glyph.EyeOff:
                    DrawEye(glyph);
                    return;
                case Glyph.Lock:
                    DrawLock();
                    return;
                case Glyph.Edit:
                    DrawEdit();
                    return;
                case Glyph.Remove:
                    DrawRemove();
                    return;
                case Glyph.Pulse:
                    DrawPulse();
                    return;
                case Glyph.Power:
                    DrawPower();
                    return;
                case Glyph.Shield:
                    DrawShield();
                    return;
                case Glyph.Undo:
                    DrawUndo();
                    return;
                case Glyph.Warn:
                    DrawWarn();
                    return;
                case Glyph.Done:
                    DrawDone();
                    return;
                case Glyph.File:
                    DrawFile();
                    return;
                case Glyph.Copy:
                    DrawCopy();
                    return;
                case Glyph.Folder:
                    DrawFolder();
                    return;
            }
        }

        /// <summary>
        /// Нарисовать эмблему приложения.
        /// </summary>
        void DrawLogo()
        {
            pen.Width = 2.8f;
            Line(3, 19, 9, 19);
            canvas.DrawArc(pen, 6, 13, 6, 6, 0, 90);
            Line(12, 16, 12, 8);
            canvas.DrawArc(pen, 12, 5, 6, 6, 180, 90);
            Line(15, 5, 21, 5);
            Theme.Circle(canvas, 3, 19, 2.9f, color);
            Theme.Circle(canvas, 21, 5, 2.9f, color);
            Theme.Rect(canvas, new RectangleF(8.5f, 8.5f, 7, 7), 1.6f, Theme.Mint, Color.Transparent);
        }

        /// <summary>
        /// Нарисовать плитки списка приложений.
        /// </summary>
        void DrawApps()
        {
            Outline(3, 3, 7, 7);
            Outline(14, 3, 7, 7);
            Outline(3, 14, 7, 7);
            Outline(14, 14, 7, 7);
        }

        /// <summary>
        /// Нарисовать добавление элемента.
        /// </summary>
        void DrawPlus()
        {
            Line(4, 12, 20, 12);
            Line(12, 4, 12, 20);
        }

        /// <summary>
        /// Нарисовать стрелку назад.
        /// </summary>
        void DrawLeft()
        {
            Line(20, 12, 4, 12);
            Line(10, 6, 4, 12);
            Line(10, 18, 4, 12);
        }

        /// <summary>
        /// Нарисовать стрелку вперёд.
        /// </summary>
        void DrawRight()
        {
            Line(4, 12, 20, 12);
            Line(14, 6, 20, 12);
            Line(14, 18, 20, 12);
        }

        /// <summary>
        /// Нарисовать пересекающиеся маршруты.
        /// </summary>
        void DrawRoutes()
        {
            Line(3, 18, 7, 18);
            Line(7, 18, 16, 6);
            Line(16, 6, 21, 6);
            Line(17, 2, 21, 6);
            Line(21, 6, 17, 10);
            Line(3, 6, 7, 6);
            Line(7, 6, 9, 9);
            Line(15, 15, 17, 18);
            Line(17, 18, 21, 18);
            Line(17, 14, 21, 18);
            Line(21, 18, 17, 22);
        }

        /// <summary>
        /// Нарисовать сворачивание окна.
        /// </summary>
        void DrawMinimize()
        {
            Line(5, 12, 19, 12);
        }

        /// <summary>
        /// Нарисовать разворачивание окна.
        /// </summary>
        void DrawMaximize()
        {
            Outline(4, 4, 16, 16);
        }

        /// <summary>
        /// Нарисовать возврат к оконному размеру.
        /// </summary>
        void DrawRestore()
        {
            Outline(4, 8, 12, 12);
            Line(8, 5, 8, 4);
            Line(8, 4, 20, 4);
            Line(20, 4, 20, 16);
            Line(20, 16, 19, 16);
        }

        /// <summary>
        /// Нарисовать уголки изменения размера области.
        /// </summary>
        /// <param name="glyph">Расширение или сжатие области.</param>
        void DrawSize(Glyph glyph)
        {
            int outer = glyph == Glyph.Expand ? 3 : 9;
            int inner = 12 - outer;
            foreach (int cornerX in new[] { outer, 24 - outer })
                foreach (int cornerY in new[] { outer, 24 - outer })
                {
                    Line(cornerX, cornerY, cornerX < 12 ? inner : 24 - inner, cornerY);
                    Line(cornerX, cornerY, cornerX, cornerY < 12 ? inner : 24 - inner);
                }
        }

        /// <summary>
        /// Нарисовать глобус прямого подключения.
        /// </summary>
        void DrawGlobe()
        {
            canvas.DrawEllipse(pen, 2, 2, 20, 20);
            canvas.DrawEllipse(pen, 8, 2, 8, 20);
            Line(2, 12, 22, 12);
        }

        /// <summary>
        /// Нарисовать метку местоположения.
        /// </summary>
        void DrawPin()
        {
            canvas.DrawEllipse(pen, 9, 7, 6, 6);
            canvas.DrawBezier(pen, 12, 22, 8, 18, 4, 15, 4, 10);
            canvas.DrawArc(pen, 4, 2, 16, 16, 180, 180);
            canvas.DrawBezier(pen, 20, 10, 20, 15, 16, 18, 12, 22);
        }

        /// <summary>
        /// Нарисовать индикатор уровня сигнала.
        /// </summary>
        void DrawSignal()
        {
            pen.Width = 2.7f;
            for (int bar = 0; bar < 4; bar++)
                Line(4 + 5 * bar, 19, 4 + 5 * bar, 16 - bar * 4);
        }

        /// <summary>
        /// Нарисовать закрытие окна.
        /// </summary>
        void DrawClose()
        {
            Line(5, 5, 19, 19);
            Line(5, 19, 19, 5);
        }

        /// <summary>
        /// Нарисовать значок подсказки.
        /// </summary>
        void DrawInfo()
        {
            canvas.DrawEllipse(pen, 2, 2, 20, 20);
            Line(12, 11, 12, 16);
            Theme.Circle(canvas, 12, 7.5f, 1.2f, color);
        }

        /// <summary>
        /// Нарисовать подключение через сервер.
        /// </summary>
        void DrawServer()
        {
            Outline(2, 3, 20, 7);
            Outline(2, 14, 20, 7);
            Theme.Circle(canvas, 6, 6.5f, 1, color);
            Theme.Circle(canvas, 6, 17.5f, 1, color);
        }

        /// <summary>
        /// Нарисовать поле порта.
        /// </summary>
        void DrawPort()
        {
            Line(10, 3, 6, 21);
            Line(18, 3, 14, 21);
            Line(4, 8, 21, 8);
            Line(3, 16, 20, 16);
        }

        /// <summary>
        /// Нарисовать поле имени пользователя.
        /// </summary>
        void DrawUser()
        {
            canvas.DrawEllipse(pen, 8, 3, 8, 8);
            canvas.DrawArc(pen, 4, 14, 16, 12, 180, 180);
        }

        /// <summary>
        /// Нарисовать ключ доступа.
        /// </summary>
        void DrawKey()
        {
            canvas.DrawEllipse(pen, 12, 2, 10, 10);
            Line(13, 11, 3, 21);
            Line(4, 20, 7, 23);
            Line(8, 16, 10, 18);
        }

        /// <summary>
        /// Нарисовать переключатель видимости пароля.
        /// </summary>
        /// <param name="glyph">Открытое или скрытое значение.</param>
        void DrawEye(Glyph glyph)
        {
            canvas.DrawBezier(pen, 1.5f, 12, 7, 2, 17, 2, 22.5f, 12);
            canvas.DrawBezier(pen, 1.5f, 12, 7, 22, 17, 22, 22.5f, 12);
            canvas.DrawEllipse(pen, 9, 9, 6, 6);
            if (glyph == Glyph.EyeOff)
            {
                using (var clear = new Pen(Theme.Box, 4))
                    canvas.DrawLine(clear, 3, 2, 22, 21);
                Line(3, 3, 21, 21);
            }
        }

        /// <summary>
        /// Нарисовать замок защищённого соединения.
        /// </summary>
        void DrawLock()
        {
            Outline(5, 10, 14, 11);
            canvas.DrawArc(pen, 8, 2, 8, 8, 180, 180);
            Line(8, 6, 8, 10);
            Line(16, 6, 16, 10);
            Line(12, 14, 12, 17);
        }

        /// <summary>
        /// Нарисовать карандаш редактирования.
        /// </summary>
        void DrawEdit()
        {
            canvas.DrawPolygon(pen, new[] { new Point(3, 21), new Point(4, 16), new Point(17, 3),
                new Point(21, 7), new Point(8, 20) });
            Line(14, 6, 18, 10);
        }

        /// <summary>
        /// Нарисовать корзину для удаления.
        /// </summary>
        void DrawRemove()
        {
            Line(3, 6, 21, 6);
            Line(9, 3, 15, 3);
            Line(5, 6, 6, 21);
            Line(6, 21, 18, 21);
            Line(18, 21, 19, 6);
            Line(10, 10, 10, 17);
            Line(14, 10, 14, 17);
        }

        /// <summary>
        /// Нарисовать проверку доступности.
        /// </summary>
        void DrawPulse()
        {
            canvas.DrawLines(pen, new[] { new Point(1, 12), new Point(6, 12), new Point(10, 3),
                new Point(14, 21), new Point(18, 12), new Point(23, 12) });
        }

        /// <summary>
        /// Нарисовать кнопку подключения.
        /// </summary>
        void DrawPower()
        {
            pen.Width = 2.25f;
            Line(12, 2, 12, 11);
            canvas.DrawArc(pen, 3, 3, 18, 18, -48, 276);
        }

        /// <summary>
        /// Нарисовать защиту сети.
        /// </summary>
        void DrawShield()
        {
            canvas.DrawLines(pen, new[] { new Point(3, 11), new Point(3, 6), new Point(12, 2),
                new Point(21, 6), new Point(21, 11) });
            canvas.DrawBezier(pen, 3, 11, 3, 16, 7, 20, 12, 22);
            canvas.DrawBezier(pen, 21, 11, 21, 16, 17, 20, 12, 22);
            Line(8, 12, 11, 15);
            Line(11, 15, 16, 9);
        }

        /// <summary>
        /// Нарисовать отмену последнего действия.
        /// </summary>
        void DrawUndo()
        {
            canvas.DrawArc(pen, 3, 3, 18, 18, -155, 286);
            Line(3, 3, 3, 9);
            Line(3, 9, 9, 9);
        }

        /// <summary>
        /// Нарисовать предупреждение.
        /// </summary>
        void DrawWarn()
        {
            canvas.DrawEllipse(pen, 2, 2, 20, 20);
            Line(12, 7, 12, 13);
            Theme.Circle(canvas, 12, 17, 1.2f, color);
        }

        /// <summary>
        /// Нарисовать успешное завершение.
        /// </summary>
        void DrawDone()
        {
            canvas.DrawEllipse(pen, 2, 2, 20, 20);
            Line(7, 12, 11, 16);
            Line(11, 16, 17, 9);
        }

        /// <summary>
        /// Нарисовать документ.
        /// </summary>
        void DrawFile()
        {
            Outline(4, 2, 16, 20);
            Line(8, 7, 16, 7);
            Line(8, 12, 16, 12);
            Line(8, 17, 13, 17);
        }

        /// <summary>
        /// Нарисовать копирование в буфер обмена.
        /// </summary>
        void DrawCopy()
        {
            Outline(8, 8, 13, 13);
            Line(16, 4, 16, 2);
            Line(16, 2, 2, 2);
            Line(2, 2, 2, 16);
            Line(2, 16, 4, 16);
        }

        /// <summary>
        /// Нарисовать переход к каталогу.
        /// </summary>
        void DrawFolder()
        {
            canvas.DrawPolygon(pen, new[] { new Point(2, 4), new Point(9, 4), new Point(12, 7),
                new Point(22, 7), new Point(22, 20), new Point(2, 20) });
            Line(2, 10, 22, 10);
        }
    }
}
