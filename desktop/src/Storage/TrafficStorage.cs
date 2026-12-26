// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Защищённые DPAPI файлы статистики текущего пользователя, независимые от версии профилей.
    /// </summary>
    internal static class TrafficStorage
    {
        /// <summary>
        /// Общий кеш для экрана, процесса интерфейса и очередного подключения.
        /// </summary>
        public static readonly TrafficArchive Archive = new TrafficArchive(day => File(day).Read(),
            (day, bytes) => File(day).Write(bytes));

        /// <summary>
        /// Открыть запись с именем, сформированным только из проверенной даты.
        /// </summary>
        /// <param name="day">Проверенный ключ местного дня.</param>
        /// <returns>Защищённое хранилище выбранного дня.</returns>
        static ProtectedFile File(int day) => new ProtectedFile("Traffic\\" +
            TrafficDates.Date(day).ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".dpapi");

        /// <summary>
        /// Проверить, какие профили нельзя открывать при следующем запуске или при ручной проверке.
        /// </summary>
        /// <param name="settings">Проверенный снимок настроек.</param>
        /// <returns>Идентификаторы выходов с запретом новых передач.</returns>
        public static HashSet<string> Closed(ClientSettings settings)
        {
            var limits = settings.Limits.Where(limit => limit.Stop).ToDictionary(limit => limit.Profile);
            return new HashSet<string>(Archive.Seed(limits.Values, DateTime.Today)
                .Where(seed => seed.Unavailable || seed.Used >= limits[seed.Profile].Bytes).Select(seed => seed.Profile));
        }
    }
}
