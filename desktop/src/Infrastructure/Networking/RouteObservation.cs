// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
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
