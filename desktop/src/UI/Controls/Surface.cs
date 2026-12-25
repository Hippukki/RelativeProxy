// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Варианты оформления кнопок.
    /// </summary>
    internal enum Surface
    {
        /// <summary>
        /// Основное действие.
        /// </summary>
        Main,
        /// <summary>
        /// Второстепенное действие.
        /// </summary>
        Secondary,
        /// <summary>
        /// Кнопка без рамки.
        /// </summary>
        Bare,
        /// <summary>
        /// Вариант выбора.
        /// </summary>
        Choice,
        /// <summary>
        /// Выбранный вариант.
        /// </summary>
        ChoiceOn,
        /// <summary>
        /// Необратимое действие.
        /// </summary>
        Danger,
        /// <summary>
        /// Действие с предупреждением.
        /// </summary>
        Caution,
        /// <summary>
        /// Закрытие окна.
        /// </summary>
        Close,
        /// <summary>
        /// Отключение работающего туннеля внутри карточки сеанса.
        /// </summary>
        Connected,
        /// <summary>
        /// Компактная ссылка на соседний раздел.
        /// </summary>
        Link
    }
}
