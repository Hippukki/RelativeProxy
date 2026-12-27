// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Globalization;

namespace RelativeProxy
{
    /// <summary>
    /// Защищённые DPAPI файлы статистики текущего пользователя, независимые от версии профилей.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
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
    }
}
