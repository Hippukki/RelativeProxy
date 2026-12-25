// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// История проверяемой формы без чтения файлов пользователя.
    /// </summary>
    internal static class TrafficStorage
    {
        /// <summary>
        /// Одноразовый архив без записи на диск.
        /// </summary>
        public static readonly TrafficArchive Archive = new TrafficArchive(day => null, (day, bytes) => { });

        /// <summary>
        /// Получить выходы, достигшие порога на тестовых данных.
        /// </summary>
        /// <param name="settings">Настройки для проверки лимитов.</param>
        /// <returns>Ключи остановленных профилей.</returns>
        public static HashSet<string> Closed(ClientSettings settings)
        {
            var limits = settings.Limits.Where(l => l.Stop).ToDictionary(l => l.Profile);
            return new HashSet<string>(Archive.Seed(limits.Values, DateTime.Today)
                .Where(s => s.Unavailable || s.Used >= limits[s.Profile].Bytes).Select(s => s.Profile));
        }
    }
}
