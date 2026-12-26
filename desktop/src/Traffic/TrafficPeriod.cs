// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;

namespace RelativeProxy
{
    /// <summary>
    /// Границы и профиль пакета, показанного в сводке на момент перехода к графику.
    /// </summary>
    internal sealed class TrafficPeriod
    {
        /// <summary>
        /// Ключ профиля с собственным расчётным периодом.
        /// </summary>
        public string Profile { get; }

        /// <summary>
        /// Первый день истории включительно.
        /// </summary>
        public DateTime Start { get; }

        /// <summary>
        /// Последний день истории включительно.
        /// </summary>
        public DateTime End { get; }

        /// <summary>
        /// Сохранить интервал до применения последующих изменений тарифа.
        /// </summary>
        /// <param name="limit">Действующее ограничение.</param>
        /// <param name="today">Дата расчёта показанного расхода.</param>
        public TrafficPeriod(TrafficLimit limit, DateTime today)
        {
            Profile = limit.Profile;
            Start = TrafficDates.Period(today, limit.Day);
            End = today.Date;
        }
    }
}
