// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Местоположение набора в проверенном выпуске и ограничения выбора.
    /// </summary>
    internal sealed class V2FlySet
    {
        /// <summary>
        /// Оригинальное имя из списка V2Fly.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// Позиция первого условия в тексте.
        /// </summary>
        public readonly int Offset;

        /// <summary>
        /// Размер до удаления совпадающих адресов.
        /// </summary>
        public readonly int Count;

        /// <summary>
        /// Число условий keyword и regexp без переносимого представления.
        /// </summary>
        public int Unsupported;

        /// <summary>
        /// Категории могут включать множество независимых сервисов.
        /// </summary>
        public bool Broad => Name.StartsWith("category-", System.StringComparison.Ordinal) ||
            Name.StartsWith("geolocation-", System.StringComparison.Ordinal) ||
            Name.StartsWith("tld-", System.StringComparison.Ordinal) || Name == "cn" || Name == "private";

        /// <summary>
        /// Сохраняет границы для отложенного чтения.
        /// </summary>
        /// <param name="name">Исходное имя.</param>
        /// <param name="offset">Начало условий.</param>
        /// <param name="count">Число строк.</param>
        public V2FlySet(string name, int offset, int count)
        {
            Name = name;
            Offset = offset;
            Count = count;
        }
    }
}
