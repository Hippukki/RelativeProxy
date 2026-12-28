// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;

namespace RelativeProxy
{
    /// <summary>
    /// Дневные значения для графиков пакетов и расход групп за сегодня без копирования истории приложений.
    /// </summary>
    internal sealed class TrafficOverview
    {
        /// <summary>
        /// Местная дата, для которой собраны значения.
        /// </summary>
        readonly DateTime today;

        /// <summary>
        /// Не удалось получить хотя бы один день. Повторить загрузку даже при отсутствии лимитов.
        /// </summary>
        public bool Unavailable { get; set; }

        /// <summary>
        /// Расход группы по всем её выходам за сегодня.
        /// </summary>
        readonly Dictionary<string, long> totals = new Dictionary<string, long>();

        /// <summary>
        /// Дневной расход каждого пакета с начала его расчётного периода.
        /// </summary>
        readonly Dictionary<string, long?[]> series = new Dictionary<string, long?[]>();

        /// <summary>
        /// Создать пустую сводку на дату чтения архива.
        /// </summary>
        /// <param name="today">Текущая местная дата.</param>
        public TrafficOverview(DateTime today)
        {
            this.today = today.Date;
        }

        /// <summary>
        /// Учесть строку ровно один раз независимо от смены выхода в течение дня.
        /// </summary>
        /// <param name="date">Местная дата записи.</param>
        /// <param name="row">Трафик одного назначения.</param>
        /// <param name="seed">Пакет, в чей период входит запись, либо отсутствие пакета.</param>
        internal void Add(DateTime date, TrafficRow row, TrafficSeed seed)
        {
            if (date == today)
            {
                totals.TryGetValue(row.Group, out long previous);
                totals[row.Group] = checked(previous + row.Total);
            }
            if (seed == null)
                return;
            if (!series.TryGetValue(seed.Profile, out var days))
            {
                days = new long?[(today - TrafficDates.Date(seed.Period)).Days + 1];
                series.Add(seed.Profile, days);
            }
            int index = days.Length - 1 - (today - date).Days;
            days[index] = checked((days[index] ?? 0L) + row.Total);
        }

        /// <summary>
        /// Вернуть суммарный расход группы за сегодня.
        /// </summary>
        /// <param name="group">Постоянный ключ группы.</param>
        /// <returns>Байты либо отсутствие наблюдений.</returns>
        public long? Total(string group) => totals.TryGetValue(group, out long total) ? total : (long?)null;

        /// <summary>
        /// Получить ряд текущего пакета от начала его периода до сегодняшнего дня.
        /// </summary>
        /// <param name="profile">Постоянный ключ профиля.</param>
        /// <returns>Дневные значения с пропусками либо пустой список без измерений.</returns>
        public IReadOnlyList<long?> Days(string profile) =>
            series.TryGetValue(profile, out var days) ? days : Array.Empty<long?>();
    }
}
