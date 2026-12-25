// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Скруглённое поле с нативным редактированием, выделением текста и подсказкой поиска.
    /// </summary>
    internal sealed class InputPanel : Panel
    {
        /// <summary>
        /// Внутреннее поле ввода.
        /// </summary>
        readonly TextBox input;

        /// <summary>
        /// Масштаб для толщины рамки и размеров.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Подсказка и значок при поиске.
        /// </summary>
        readonly string placeholder;

        /// <summary>
        /// Задать пустому полю подсказку Windows без записи в текст.
        /// </summary>
        /// <param name="handle">Дескриптор поля ввода.</param>
        /// <param name="message">Команда установки подсказки.</param>
        /// <param name="showWhenFocused">Видимость при фокусе.</param>
        /// <param name="text">Текст подсказки.</param>
        /// <returns>Ответ оконной процедуры.</returns>
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr showWhenFocused, string text);

        /// <summary>
        /// Создать обрамление с подсветкой клавиатурного фокуса.
        /// </summary>
        /// <param name="input">Существующее поле ввода.</param>
        /// <param name="scale">Масштаб панели.</param>
        /// <param name="placeholder">Подсказка поля поиска при наличии.</param>
        public InputPanel(TextBox input, float scale, string placeholder = null)
        {
            this.input = input;
            this.scale = scale;
            this.placeholder = placeholder;
            BackColor = Theme.Ink;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.IBeam;
            input.Dock = DockStyle.Fill;
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Theme.Box;
            input.ForeColor = Theme.Text;
            if (placeholder != null)
                input.HandleCreated += (sender, args) => SendMessage(input.Handle, 0x1501, new IntPtr(1), placeholder);
            input.GotFocus += (sender, args) => Invalidate();
            input.LostFocus += (sender, args) => Invalidate();
            Controls.Add(input);
            Click += (sender, args) => input.Focus();
            Theme.DarkScroll(input);
        }

        /// <summary>
        /// Выровнять однострочный текст или оставить отступ для многострочного ввода.
        /// </summary>
        /// <param name="args">Событие изменения размера.</param>
        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (input == null)
                return;
            int edge = (int)Math.Round(12 * scale);
            int top = input.Multiline ? edge : Math.Max(0, (Height - input.PreferredHeight) / 2);
            Padding = new Padding(placeholder == null ? edge : edge * 3, top, edge, input.Multiline ? edge : 0);
        }

        /// <summary>
        /// Нарисовать контур и поисковый значок вне области набора текста.
        /// </summary>
        /// <param name="args">Контекст перерисовки.</param>
        protected override void OnPaint(PaintEventArgs args)
        {
            var canvas = args.Graphics;
            canvas.Clear(BackColor);
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Rect(canvas, Theme.Frame(Width, Height, scale), 10 * scale, Theme.Box,
                input.Focused ? Theme.Mint : Theme.Outline, scale);
            if (placeholder != null)
                Theme.Symbol(canvas, Glyph.Search, 19 * scale, Height / 2f, 17 * scale, Theme.Soft);
        }
    }
}
