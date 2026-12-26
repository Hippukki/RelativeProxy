// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;

namespace RelativeProxy
{
    /// <summary>
    /// Календарные границы локального учёта. День 31 в коротком месяце означает последний день.
    /// </summary>
    internal static class TrafficDates
    {
        /// <summary>
        /// Получить местную календарную дату из времени Unix в секундах.
        /// </summary>
        /// <param name="seconds">Время UTC в секундах Unix.</param>
        /// <returns>Дата в локальной временной зоне.</returns>
        public static DateTime Local(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.Date;

        /// <summary>
        /// Преобразовать календарную дату в ключ дневного файла.
        /// </summary>
        /// <param name="date">Местная календарная дата.</param>
        /// <returns>Целочисленная дата в формате ГГГГММДД.</returns>
        public static int Key(DateTime date) => date.Year * 10000 + date.Month * 100 + date.Day;

        /// <summary>
        /// Проверить и восстановить дату из ключа.
        /// </summary>
        /// <param name="key">Ключ дневной записи.</param>
        /// <returns>Проверенная календарная дата.</returns>
        public static DateTime Date(int key) => new DateTime(key / 10000, key / 100 % 100, key % 100);

        /// <summary>
        /// Найти начало расчётного месяца с учётом длины текущего и предыдущего месяцев.
        /// </summary>
        /// <param name="today">Текущая дата в часовом поясе устройства.</param>
        /// <param name="day">День начала периода от 1 до 31.</param>
        /// <returns>Первый день текущего расчётного периода.</returns>
        public static DateTime Period(DateTime today, int day)
        {
            if (day < 1 || day > 31)
                throw new ArgumentOutOfRangeException(nameof(day));
            var month = new DateTime(today.Year, today.Month, 1);
            if (today.Day < Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)))
                month = month.AddMonths(-1);
            return month.AddDays(Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
        }

        /// <summary>
        /// Определить следующее возобновление пакета по дню тарифа, включая 29–31-е в коротких месяцах.
        /// </summary>
        /// <param name="today">Текущая местная дата.</param>
        /// <param name="day">Настроенный день начала периода.</param>
        /// <returns>Первый день следующего расчётного месяца.</returns>
        public static DateTime NextPeriod(DateTime today, int day)
        {
            var start = Period(today, day);
            var nextMonth = new DateTime(start.Year, start.Month, 1).AddMonths(1);
            return nextMonth.AddDays(Math.Min(day, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month)) - 1);
        }

        /// <summary>
        /// Показать объём в десятичных единицах тарифа, оставляя отсутствие данных явным.
        /// </summary>
        /// <param name="bytes">Объём в байтах.</param>
        /// <returns>Объём с единицами или сообщение об отсутствии данных.</returns>
        public static string Format(long? bytes)
        {
            if (!bytes.HasValue)
                return "Нет данных";
            var ru = CultureInfo.GetCultureInfo("ru-RU");
            if (bytes < 1000)
                return bytes.Value.ToString(ru) + " Б";
            if (bytes < 1000000)
                return (bytes.Value / 1000m).ToString("0.#", ru) + " КБ";
            if (bytes < 1000000000)
                return (bytes.Value / 1000000m).ToString("0.##", ru) + " МБ";
            return (bytes.Value / 1000000000m).ToString("0.###", ru) + " ГБ";
        }
    }
}
