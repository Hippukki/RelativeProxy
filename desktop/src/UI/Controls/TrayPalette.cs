// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Палитра контекстного меню в области уведомлений.
    /// </summary>
    internal sealed class TrayPalette : ProfessionalColorTable
    {
        /// <summary>
        /// Фон раскрывающегося меню.
        /// </summary>
        public override Color ToolStripDropDownBackground
        {
            get
            {
                return Theme.Box;
            }
        }

        /// <summary>
        /// Цвет рамки меню.
        /// </summary>
        public override Color MenuBorder
        {
            get
            {
                return Theme.Stroke;
            }
        }

        /// <summary>
        /// Фон выбранного пункта.
        /// </summary>
        public override Color MenuItemSelected
        {
            get
            {
                return Theme.Raised;
            }
        }

        /// <summary>
        /// Цвет границы пункта.
        /// </summary>
        public override Color MenuItemBorder
        {
            get
            {
                return Theme.Raised;
            }
        }

        /// <summary>
        /// Цвет тёмной стороны разделителя.
        /// </summary>
        public override Color SeparatorDark
        {
            get
            {
                return Theme.Stroke;
            }
        }

        /// <summary>
        /// Цвет светлой стороны разделителя.
        /// </summary>
        public override Color SeparatorLight
        {
            get
            {
                return Theme.Box;
            }
        }
    }
}
