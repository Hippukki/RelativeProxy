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
        public static TrafficArchive Archive { get; private set; }

        /// <summary>
        /// Дать каждому масштабу собственную независимую историю расхода.
        /// </summary>
        /// <param name="initial">Вымышленные начальные данные.</param>
        public static void Reset(TrafficDay initial)
        {
            Archive = new TrafficArchive(day => null, (day, bytes) => { });
            Archive.Add(initial);
        }

        /// <summary>
        /// Получить выходы, достигшие порога на тестовых данных.
        /// </summary>
        /// <param name="settings">Настройки для проверки лимитов.</param>
        /// <returns>Ключи остановленных профилей.</returns>
        public static HashSet<string> Closed(ClientSettings settings)
        {
            var limits = settings.Limits.Where(limit => limit.Stop).ToDictionary(limit => limit.Profile);
            return new HashSet<string>(Archive.Seed(limits.Values, DateTime.Today)
                .Where(seed => seed.Unavailable || seed.Used >= limits[seed.Profile].Bytes).Select(seed => seed.Profile));
        }
    }
}
