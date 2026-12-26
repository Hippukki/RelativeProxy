// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Разбивка расхода по стабильным ключам групп независимо от переименований и смены выхода.
    /// </summary>
    internal static class TrafficGroups
    {
        /// <summary>
        /// Объединить записи по ключу, затем подобрать различимые подписи для показа.
        /// </summary>
        /// <param name="rows">Строки выбранного периода в порядке дат.</param>
        /// <param name="groups">Действующие правила, включая общий маршрут.</param>
        /// <returns>Каждая строка входит в одну группу с видимым названием.</returns>
        public static IEnumerable<(string Label, IEnumerable<TrafficRow> Rows)> Split(
            IEnumerable<TrafficRow> rows, IEnumerable<RouteGroup> groups)
        {
            var names = groups.ToDictionary(group => group.Id, group => group.Name);
            var buckets = rows.GroupBy(row => row.Group).OrderBy(group => group.Key, StringComparer.Ordinal);
            var titles = buckets.GroupBy(group => Title(group.Last(), names), StringComparer.OrdinalIgnoreCase);
            foreach (var matches in titles)
            {
                int index = 0;
                bool repeated = matches.Count() > 1;
                foreach (var bucket in matches)
                {
                    string label = Title(bucket.Last(), names);
                    if (repeated)
                        label += " · " + (++index);
                    yield return (label, bucket);
                }
            }
        }

        /// <summary>
        /// Сохранить служебные категории и последнее известное имя удалённого правила.
        /// </summary>
        /// <param name="row">Последняя запись группы.</param>
        /// <param name="names">Текущие названия по ключам.</param>
        /// <returns>Подпись группы за период.</returns>
        static string Title(TrafficRow row, IReadOnlyDictionary<string, string> names)
        {
            if (row.Group == "internal" || row.Group == "unknown")
                return row.Label;
            return names.TryGetValue(row.Group, out var current) ? current : row.Label + " · удалена";
        }
    }
}
