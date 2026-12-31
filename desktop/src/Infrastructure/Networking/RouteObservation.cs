// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Наблюдавшийся ответ по фактическому выходу, доступный только в памяти текущей сессии.
    /// </summary>
    [DataContract]
    internal sealed class RouteObservation
    {
        /// <summary>
        /// Выбрать по последнему распознанному ответу каждого домена только для одной программы.
        /// </summary>
        /// <param name="observed">Ответы текущего сеанса от ранних к поздним.</param>
        /// <param name="app">Имя исполняемого файла.</param>
        /// <returns>Снимок без IP-адресов, путей и соединений с неизвестным процессом.</returns>
        internal static RouteObservation[] Latest(IEnumerable<RouteObservation> observed, string app) =>
            observed.Reverse().Where(item => !string.IsNullOrEmpty(item.App) &&
                string.Equals(item.App, app, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(item.Domain))
                .DistinctBy(item => item.Domain).ToArray();

        /// <summary>
        /// Время первого ответа в секундах Unix.
        /// </summary>
        [DataMember] public long Time { get; private set; }

        /// <summary>
        /// Распознанный домен без пути страницы.
        /// </summary>
        [DataMember] public string Domain { get; private set; }

        /// <summary>
        /// Имя программы без пути на диске.
        /// </summary>
        [DataMember] public string App { get; private set; }

        /// <summary>
        /// Фактическая группа соединения.
        /// </summary>
        [DataMember] public string Group { get; private set; }

        /// <summary>
        /// Профиль, с которого получен ответ.
        /// </summary>
        [DataMember] public string Exit { get; private set; }

        /// <summary>
        /// Запомнить ответ без исходных данных соединения и идентификатора процесса.
        /// </summary>
        /// <param name="flow">Соединение с подтверждённым выходом.</param>
        public RouteObservation(TrafficFlow flow)
        {
            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Domain = flow.Domain;
            App = flow.Application;
            Group = flow.Group;
            Exit = flow.Exit;
        }
    }
}
