// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Разделы основного окна в порядке навигации с клавиатуры.
    /// </summary>
    internal enum DesktopPage
    {
        /// <summary>
        /// Текущий сеанс, группы и остатки пакетов.
        /// </summary>
        Home,

        /// <summary>
        /// Подключения и подписки.
        /// </summary>
        Connections,

        /// <summary>
        /// Правила, группы и исключения.
        /// </summary>
        Routes,

        /// <summary>
        /// История расхода и лимиты.
        /// </summary>
        Traffic
    }
}
