// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Системный список с тёмным полем выбранного значения и нативным управлением клавиатурой.
    /// </summary>
    internal sealed class ChoiceBox : ComboBox
    {
        /// <summary>
        /// Масштаб окна.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Подготовить выбор без редактирования данных с клавиатуры.
        /// </summary>
        /// <param name="factor">Масштаб интерфейса.</param>
        public ChoiceBox(float factor)
        {
            this.factor = factor;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Px(36);
            BackColor = Theme.Box;
            ForeColor = Theme.Text;
            Font = Theme.Font(Px(14));
            MaxDropDownItems = 12;
            Theme.DarkScroll(this);
            GotFocus += (sender, args) => Invalidate();
            LostFocus += (sender, args) => Invalidate();
            DropDownClosed += (sender, args) => Invalidate();
        }

        /// <summary>
        /// Преобразовать размер в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при масштабе 100%.</param>
        /// <returns>Размер на этом экране.</returns>
        int Px(int units) => (int)Math.Round(factor * units);

        /// <summary>
        /// Нарисовать значение в открытом списке, сохранив стандартную модель выбора.
        /// </summary>
        /// <param name="args">Индекс и состояние строки.</param>
        protected override void OnDrawItem(DrawItemEventArgs args)
        {
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? Theme.Raised : Theme.Box))
                args.Graphics.FillRectangle(fill, args.Bounds);
            if (args.Index < 0 || args.Index >= Items.Count)
                return;
            var area = args.Bounds;
            area.Inflate(-Px(11), 0);
            Theme.Write(args.Graphics, Items[args.Index].ToString(), area, selected ? Theme.Mint : Theme.Text, Px(14));
        }

        /// <summary>
        /// Оформить закрытое поле поверх системной рамки с поддержкой печати формы.
        /// </summary>
        /// <param name="message">Оконное сообщение Windows.</param>
        protected override void WndProc(ref Message message)
        {
            const int paint = 0x000F;
            const int print = 0x0317;
            const int printClient = 0x0318;
            base.WndProc(ref message);
            bool drawing = message.Msg == paint ||
                (message.Msg == print || message.Msg == printClient) && message.WParam != IntPtr.Zero;
            if (!drawing || factor <= 0 || !IsHandleCreated || SystemInformation.HighContrast)
                return;
            using (var canvas = message.Msg == paint ? CreateGraphics() : Graphics.FromHdc(message.WParam))
            {
                var visible = RectangleToScreen(ClientRectangle);
                for (Control ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
                    visible.Intersect(ancestor.RectangleToScreen(ancestor.ClientRectangle));
                canvas.SetClip(RectangleToClient(visible), CombineMode.Intersect);
                using (var background = new SolidBrush(Theme.Ink))
                    canvas.FillRectangle(background, ClientRectangle);
                canvas.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.Rect(canvas, Theme.Frame(Width, Height, factor), Px(10), Theme.Box,
                    Focused ? Theme.Mint : Theme.Outline, factor);
                Theme.Write(canvas, SelectedItem?.ToString() ?? "Выберите…",
                    new Rectangle(Px(13), 0, Math.Max(1, Width - Px(51)), Height),
                    Enabled ? Theme.Text : Theme.Hint, Px(14));
                int center = Height / 2;
                Theme.Line(canvas, Theme.Soft, Width - Px(25), center - Px(2), Width - Px(20), center + Px(3), factor * 1.5f);
                Theme.Line(canvas, Theme.Soft, Width - Px(20), center + Px(3), Width - Px(15), center - Px(2), factor * 1.5f);
            }
        }
    }
}
