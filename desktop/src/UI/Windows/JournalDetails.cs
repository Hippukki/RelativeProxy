// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно подробностей одной записи журнала.
    /// </summary>
    internal sealed class JournalDetails : AppWindow
    {
        /// <summary>
        /// Показать все поля события и команду копирования.
        /// </summary>
        /// <param name="entry">Выбранная запись журнала.</param>
        public JournalDetails(JournalEntry entry) : base(584, 452)
        {
            Text = entry.Title;
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 522, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            ((AppButton)CancelButton).AccessibleName = "Закрыть";
            var detail = Place(new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ForeColor = Theme.Soft,
                BackColor = Theme.Ink,
                Font = new Font("Consolas", 14 * scale, GraphicsUnit.Pixel),
                Text = entry.Raw.Substring(0, 24) + "\r\n" + entry.Raw.Substring(25).Replace(" ", "\r\n")
            }, 28, 72, 528, 294);
            Theme.DarkScroll(detail);
            detail.Select(0, 0);
            ButtonAt("Закрыть", 28, 382, 162, 44, Close, Surface.Secondary);
            ButtonAt("Скопировать запись", 318, 382, 238, 44, () =>
            {
                try
                { Clipboard.SetText(entry.Raw); }
                catch { Prompt.Tell(this, "Буфер обмена занят", "Повторите копирование.", Notice.Caution); }
            }, Surface.Main, Glyph.Copy);
        }

        /// <summary>
        /// Нарисовать заголовок события.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            Theme.Write(eventArgs.Graphics, Text, Area(28, 12, 483, 43), Theme.Text, 20 * scale, true);
        }
    }
}
