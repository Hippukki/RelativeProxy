// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Дневные значения на диске и порция новых значений в межпроцессном канале.
    /// </summary>
    [DataContract]
    internal sealed class TrafficDay
    {
        /// <summary>
        /// Календарный день устройства в формате ГГГГММДД.
        /// </summary>
        [DataMember(IsRequired = true)]
        public int Day { get; set; }

        /// <summary>
        /// Дневные строки с разбивкой по фактическим направлениям.
        /// </summary>
        [DataMember(IsRequired = true)]
        public List<TrafficRow> Rows { get; set; } = new List<TrafficRow>();

        /// <summary>
        /// Метки предупреждений вида профиль и начало периода.
        /// </summary>
        [DataMember(IsRequired = true)]
        public List<string> Alerts { get; set; } = new List<string>();

        /// <summary>
        /// Проверить дату, ключи и неотрицательные объёмы.
        /// </summary>
        public void Validate()
        {
            TrafficDates.Date(Day);
            ClientSettings.Require(Rows != null && Alerts != null && Rows.Count <= 100000 && Alerts.Count <= 32768);
            foreach (var row in Rows)
            {
                ClientSettings.CheckId(row.Profile);
                ClientSettings.CheckId(row.Group);
                ClientSettings.Require(row.Up >= 0 && row.Down >= 0 && row.Total >= 0 &&
                    (row.Direction == "direct" || row.Direction == "proxy" || row.Direction == "vpn"));
            }
        }

        /// <summary>
        /// Объединить новые байты и предупреждения с данными за тот же день.
        /// </summary>
        /// <param name="added">Новые данные для добавления.</param>
        public void Merge(TrafficDay added)
        {
            ClientSettings.Require(added.Day == Day);
            added.Validate();
            var index = Rows.ToDictionary(row => row.Key);
            foreach (var row in added.Rows)
            {
                if (index.TryGetValue(row.Key, out var current))
                    current.Add(row.Up, row.Down);
                else
                {
                    var copy = row.Copy();
                    Rows.Add(copy);
                    index.Add(copy.Key, copy);
                }
            }
            if (added.Alerts.Count > 0)
                Alerts = Alerts.Concat(added.Alerts).Distinct().ToList();
        }
    }
}
