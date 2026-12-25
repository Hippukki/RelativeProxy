// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Модальное окно сообщения или подтверждения.
    /// </summary>
    internal sealed class Prompt : AppWindow
    {
        /// <summary>
        /// Заголовок сообщения.
        /// </summary>
        readonly string heading;

        /// <summary>
        /// Высота области перетаскивания.
        /// </summary>
        protected override int DragHeight
        {
            get
            {
                return 63;
            }
        }

        /// <summary>
        /// Подготовить окно с учётом длины текста.
        /// </summary>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Текст сообщения.</param>
        /// <param name="type">Вид уведомления.</param>
        /// <param name="action">Подпись подтверждения или <see langword="null"/> для сообщения.</param>
        internal Prompt(string title, string text, Notice type, string action = null)
            : base(480, 360, Theme.Scale(620, 584))
        {
            heading = title;
            Text = title + " · " + Program.Title;
            AccessibleName = title;
            AccessibleDescription = text;
            bool confirm = action != null;
            var accent = type == Notice.Caution ? Theme.Amber : type == Notice.Error ? Theme.Rose :
                type == Notice.Success ? Theme.Mint : Theme.Sky;
            var glyph = type == Notice.Information ? Glyph.Info : type == Notice.Success ? Glyph.Done : Glyph.Warn;
            var body = Place(new PageColumn(scale), 23, 81, 452, 365);
            var notice = body.Info("", text, accent, glyph);
            notice.Margin = Padding.Empty;
            body.Height = Math.Min(Px(365), Math.Max(Px(56), notice.Height + Px(2)));
            int buttons = (int)Math.Ceiling(body.Bottom / scale) + 35;
            ClientSize = new Size(Px(480), Px(buttons + 60));
            var close = ButtonAt("", 422, 14, 36, 36, () => DialogResult = DialogResult.Cancel, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть";
            close.TabStop = false;
            AppButton secondary = null;
            string label = action ?? "Понятно";
            int width = Math.Max(117, Math.Min(288, 41 + label.Length * 9));
            int left = 456 - width;
            if (confirm)
            {
                secondary = ButtonAt("Отмена", left - 118, buttons, 106, 42, () => DialogResult = DialogResult.Cancel, Surface.Secondary);
                CancelButton = secondary;
            }
            else
                CancelButton = close;
            var surface = confirm && type == Notice.Error ? Surface.Danger : Surface.Main;
            var primary = ButtonAt(label, left, buttons, width, 42, () => DialogResult = DialogResult.OK, surface);
            primary.DialogResult = DialogResult.OK;
            ActiveControl = secondary ?? primary;
            AcceptButton = secondary ?? primary;
        }

        /// <summary>
        /// Нарисовать значок, заголовок и текст сообщения.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            var canvas = eventArgs.Graphics;
            Theme.Line(canvas, Theme.Stroke, 0, Px(63), Width, Px(63), scale);
            Theme.Line(canvas, Theme.Stroke, 0, Height - Px(76), Width, Height - Px(76), scale);
            Theme.Write(canvas, heading, Area(24, 11, 386, 42), Theme.Text,
                Theme.FittedSize(canvas, heading, Px(386), 20 * scale, 16 * scale), true);
        }

        /// <summary>
        /// Запросить подтверждение действия.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Текст вопроса.</param>
        /// <param name="action">Подпись подтверждения.</param>
        /// <param name="type">Вид уведомления.</param>
        /// <returns>Истина только при явном подтверждении.</returns>
        public static bool Ask(Form owner, string title, string text, string action, Notice type = Notice.Caution)
        {
            using (var dialog = new Prompt(title, text, type, action))
            {
                if (owner != null && owner.Visible)
                {
                    dialog.StartPosition = FormStartPosition.CenterParent;
                    return dialog.ShowDialog(owner) == DialogResult.OK;
                }
                dialog.ShowInTaskbar = true;
                return dialog.ShowDialog() == DialogResult.OK;
            }
        }

        /// <summary>
        /// Показать сообщение пользователю.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Текст сообщения.</param>
        /// <param name="type">Вид уведомления.</param>
        public static void Tell(Form owner, string title, string text, Notice type = Notice.Information)
        {
            Ask(owner, title, text, null, type);
        }
    }
}
