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
        /// Пояснение пользователю.
        /// </summary>
        readonly string body;

        /// <summary>
        /// Цвет индикатора.
        /// </summary>
        readonly Color accent;

        /// <summary>
        /// Значок типа уведомления.
        /// </summary>
        readonly Glyph glyph;

        /// <summary>
        /// Кнопка основного действия.
        /// </summary>
        readonly AppButton primary;

        /// <summary>
        /// Кнопка отмены.
        /// </summary>
        readonly AppButton secondary;

        /// <summary>
        /// Высота текста в единицах макета.
        /// </summary>
        readonly int bodyHeight;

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
            body = text;
            Text = title + " · " + Program.Title;
            AccessibleName = title;
            AccessibleDescription = text;
            bool confirm = action != null;
            accent = type == Notice.Caution ? Theme.Amber : type == Notice.Error ? Theme.Rose : type == Notice.Success ? Theme.Mint : Theme.Sky;
            glyph = type == Notice.Information ? Glyph.Info : type == Notice.Success ? Glyph.Done : Glyph.Warn;
            using (var face = Theme.Font(15 * scale))
                bodyHeight = Math.Max(36, (int)Math.Ceiling(TextRenderer.MeasureText(text, face, new Size(Px(420), 10000),
                    Theme.Base | TextFormatFlags.WordBreak).Height / scale) + 6);
            int buttons = 124 + bodyHeight;
            ClientSize = new Size(Px(480), Px(buttons + 68));
            var close = ButtonAt("", 426, 14, 36, 36, () => DialogResult = DialogResult.Cancel, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть";
            close.TabStop = false;
            if (confirm)
            {
                secondary = ButtonAt("Отмена", 26, buttons, 154, 44, () => DialogResult = DialogResult.Cancel, Surface.Secondary);
                CancelButton = secondary;
            }
            else
                CancelButton = close;
            var surface = !confirm ? Surface.Main : type == Notice.Error ? Surface.Danger : type == Notice.Caution ? Surface.Caution : Surface.Main;
            primary = ButtonAt(action ?? "Понятно", confirm ? 194 : 290, buttons, confirm ? 260 : 164,
                44, () => DialogResult = DialogResult.OK, surface);
            primary.DialogResult = DialogResult.OK;
            ActiveControl = secondary ?? primary;
            AcceptButton = secondary ?? primary;
        }

        /// <summary>
        /// Нарисовать значок, заголовок и текст сообщения.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Circle(g, Px(44), Px(37), Px(19), Theme.Mix(Theme.Ink, accent, .13f));
            Theme.Symbol(g, glyph, Px(44), Px(37), Px(23), accent);
            Theme.Write(g, Program.Title, Area(75, 21, 294, 32), Theme.Soft, 14 * scale, true);
            Theme.Write(g, heading, Area(25, 65, 429, 32), Theme.Text, Theme.FittedSize(g, heading, Px(429), 21 * scale, 17 * scale), true);
            Theme.Write(g, body, Area(26, 104, 428, bodyHeight), Theme.Soft, 15 * scale, false, Theme.Wrap);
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
