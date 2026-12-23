// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Базовое окно с собственной рамкой и масштабированием.
    /// </summary>
    internal class AppWindow : Form
    {
        /// <summary>
        /// Масштаб элементов окна.
        /// </summary>
        protected readonly float scale;

        /// <summary>
        /// Перевести размер макета в пиксели.
        /// </summary>
        /// <param name="n">Размер в единицах макета.</param>
        /// <returns>Округлённое число пикселей.</returns>
        protected int Px(float n)
        {
            return (int)Math.Round(n * scale);
        }

        /// <summary>
        /// Пересчитать границы макета в экранные единицы.
        /// </summary>
        /// <param name="x">Координата по горизонтали.</param>
        /// <param name="y">Координата по вертикали.</param>
        /// <param name="w">Ширина.</param>
        /// <param name="h">Высота.</param>
        /// <returns>Прямоугольник в пикселях.</returns>
        protected Rectangle Area(float x, float y, float w, float h)
        {
            return Rectangle.FromLTRB(Px(x), Px(y), Px(x + w), Px(y + h));
        }

        /// <summary>
        /// Разместить элемент в окне.
        /// </summary>
        /// <typeparam name="T">Тип размещаемого элемента.</typeparam>
        /// <param name="c">Элемент управления.</param>
        /// <param name="x">Координата по горизонтали.</param>
        /// <param name="y">Координата по вертикали.</param>
        /// <param name="w">Ширина.</param>
        /// <param name="h">Высота.</param>
        /// <returns>Добавленный элемент управления.</returns>
        protected T Place<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.Bounds = Area(x, y, w, h);
            Controls.Add(c);
            return c;
        }

        /// <summary>
        /// Добавить кнопку с обработчиком нажатия.
        /// </summary>
        /// <param name="label">Текст кнопки.</param>
        /// <param name="x">Координата по горизонтали.</param>
        /// <param name="y">Координата по вертикали.</param>
        /// <param name="w">Ширина.</param>
        /// <param name="h">Высота.</param>
        /// <param name="action">Обработчик нажатия.</param>
        /// <param name="surface">Оформление кнопки.</param>
        /// <param name="glyph">Значок.</param>
        /// <param name="size">Размер в пикселях.</param>
        /// <param name="bold">Признак полужирного начертания.</param>
        /// <returns>Настроенная кнопка.</returns>
        protected AppButton ButtonAt(string label, int x, int y, int w, int h, Action action,
            Surface surface = Surface.Bare, Glyph glyph = Glyph.None, int size = 14, bool bold = true)
        {
            var button = Place(new AppButton(scale, label, surface, glyph, size, bold), x, y, w, h);
            button.Click += (s, e) => action();
            return button;
        }

        /// <summary>
        /// Высота области перетаскивания в единицах макета.
        /// </summary>
        protected virtual int DragHeight
        {
            get
            {
                return 58;
            }
        }

        /// <summary>
        /// Настроить безрамочное окно.
        /// </summary>
        /// <param name="width">Ширина макета.</param>
        /// <param name="height">Высота макета.</param>
        /// <param name="uiScale">Масштаб или ноль для автоматического выбора.</param>
        protected AppWindow(int width, int height, float uiScale = 0)
        {
            scale = uiScale == 0 ? Theme.Scale(width, height) : uiScale;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            AutoSize = false;
            MaximizeBox = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            Text = Program.Title;
            Font = Theme.Font(Px(14));
            ClientSize = new Size(Px(width), Px(height));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
        }

        /// <summary>
        /// Обработать перетаскивание за заголовок.
        /// </summary>
        /// <param name="m">Сообщение Windows.</param>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84 && m.Result == (IntPtr)1 && DragHeight > 0)
            {
                var point = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                if (point.Y >= 0 && point.Y < Px(DragHeight))
                    m.Result = (IntPtr)2;
            }
        }

        /// <summary>
        /// Нарисовать внешнюю рамку окна.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Stroke))
                e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }
}
