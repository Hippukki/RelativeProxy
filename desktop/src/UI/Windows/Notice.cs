// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Вид уведомления пользователя.
    /// </summary>
    internal enum Notice
    {
        /// <summary>
        /// Информация.
        /// </summary>
        Information,
        /// <summary>
        /// Успешное завершение.
        /// </summary>
        Success,
        /// <summary>
        /// Предупреждение.
        /// </summary>
        Caution,
        /// <summary>
        /// Ошибка.
        /// </summary>
        Error
    }
}
