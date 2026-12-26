// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Содержимое одного запуска. Счётчики передаются отдельно от хранимых и переносимых настроек.
    /// </summary>
    [DataContract]
    internal sealed class WorkerFrame
    {
        /// <summary>
        /// Настройки после исключения лишних реквизитов и ссылок.
        /// </summary>
        [DataMember(IsRequired = true)]
        public ClientSettings Settings { get; set; }

        /// <summary>
        /// Начальный расход ограниченных выходов, без сведений о сайтах и приложениях.
        /// </summary>
        [DataMember(IsRequired = true)]
        public TrafficSeed[] Budgets { get; set; }
    }
}
