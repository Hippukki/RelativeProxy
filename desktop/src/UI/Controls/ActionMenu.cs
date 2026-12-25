// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Меню команд записи с тем же фоном, отступами и клавиатурным управлением, что у меню трея.
    /// </summary>
    internal sealed class ActionMenu : ContextMenuStrip
    {
        /// <summary>
        /// Масштаб для отступов и размеров строк.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Создать меню и передать его время жизни элементу, открывающему список.
        /// </summary>
        /// <param name="owner">Владелец команд.</param>
        /// <param name="scale">Масштаб интерфейса.</param>
        public ActionMenu(Control owner, float scale)
        {
            this.scale = scale;
            ShowImageMargin = false;
            BackColor = Theme.Box;
            ForeColor = Theme.Text;
            Renderer = new ToolStripProfessionalRenderer(new TrayPalette()) { RoundedEdges = false };
            Font = Theme.Font(14 * scale);
            Padding = new Padding(Px(5));
            owner.Disposed += (sender, args) => Dispose();
        }

        /// <summary>
        /// Преобразовать размер в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при масштабе 100%.</param>
        /// <returns>Размер на текущем экране.</returns>
        int Px(int units) => (int)Math.Round(units * scale);

        /// <summary>
        /// Зарегистрировать действие и безопасно сообщить об ошибке его выполнения.
        /// </summary>
        /// <param name="text">Название команды.</param>
        /// <param name="action">Действие пользователя.</param>
        /// <param name="destructive">Признак удаления.</param>
        /// <returns>Пункт для управления состоянием команды.</returns>
        public ToolStripMenuItem Command(string text, Action action, bool destructive = false)
        {
            var item = new ToolStripMenuItem(text)
            {
                ForeColor = destructive ? Theme.Rose : Theme.Text,
                BackColor = Theme.Box,
                Padding = new Padding(Px(11), Px(7), Px(11), Px(7))
            };
            item.Click += (sender, args) =>
            {
                var form = SourceControl?.FindForm();
                try
                { action(); }
                catch (Exception ex) { Prompt.Tell(form, "Не удалось выполнить действие", Session.SafeMessage(ex), Notice.Caution); }
            };
            Items.Add(item);
            return item;
        }

        /// <summary>
        /// Открыть список непосредственно под кнопкой.
        /// </summary>
        /// <param name="anchor">Кнопка меню.</param>
        public void OpenBelow(Control anchor) => Show(anchor, new Point(0, anchor.Height), ToolStripDropDownDirection.BelowRight);
    }
}
