// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно единого списка собственных профилей и серверов подписок.
    /// </summary>
    internal sealed class ProfilesWindow : AppWindow
    {
        /// <summary>
        /// Подготовить независимое представление списка без переключения работающего туннеля.
        /// </summary>
        /// <param name="draft">Параметры для ручного создания нового профиля.</param>
        public ProfilesWindow(Profile draft) : base(760, 694)
        {
            Text = "Подключения";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 702, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            Place(new ConnectionsPage(scale, () => DialogResult = DialogResult.OK, draft), 24, 66, 726, 610);
        }

        /// <summary>
        /// Вывести заголовок списка.
        /// </summary>
        /// <param name="e">Контекст рисования окна.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.Write(e.Graphics, Text, Area(24, 12, 618, 42), Theme.Text, Px(22), true);
        }
    }
}
