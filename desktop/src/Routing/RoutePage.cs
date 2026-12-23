// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Страница одного списка правил маршрутизации.
    /// </summary>
    internal sealed class RoutePage
    {
        /// <summary>
        /// Число строк на странице.
        /// </summary>
        public const int Size = 5;

        /// <summary>
        /// Правила текущего списка.
        /// </summary>
        RouteEntry[] entries = Array.Empty<RouteEntry>();

        /// <summary>
        /// Число правил во всём списке.
        /// </summary>
        public int Count => entries.Length;

        /// <summary>
        /// Число страниц списка.
        /// </summary>
        public int PageCount => (Count + Size - 1) / Size;

        /// <summary>
        /// Индекс текущей страницы с нуля.
        /// </summary>
        public int PageIndex { get; private set; }

        /// <summary>
        /// Признак доступности предыдущей страницы.
        /// </summary>
        public bool HasPrevious => PageIndex > 0;

        /// <summary>
        /// Признак доступности следующей страницы.
        /// </summary>
        public bool HasNext => PageIndex + 1 < PageCount;

        /// <summary>
        /// Найти правило в строке текущей страницы.
        /// </summary>
        /// <param name="row">Номер строки на странице, начиная с нуля.</param>
        /// <returns>Правило или <see langword="null"/> для пустой строки.</returns>
        public RouteEntry EntryAt(int row)
        {
            if (row < 0 || row >= Size)
                return null;

            return entries.ElementAtOrDefault(PageIndex * Size + row);
        }

        /// <summary>
        /// Выбрать страницу в пределах списка.
        /// </summary>
        /// <param name="index">Запрошенный индекс с нуля.</param>
        public void SelectPage(int index)
        {
            PageIndex = Math.Max(0, Math.Min(index, PageCount - 1));
        }

        /// <summary>
        /// Заменить правила и скорректировать номер страницы.
        /// </summary>
        /// <param name="rules">Обновлённое содержимое списка.</param>
        internal void Update(IEnumerable<RouteEntry> rules)
        {
            entries = rules.ToArray();
            SelectPage(PageIndex);
        }
    }
}
