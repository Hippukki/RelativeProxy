// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Минимальный остаток состояния перед открытием выхода, без передачи истории приложений сетевому процессу.
    /// </summary>
    [DataContract]
    internal sealed class TrafficSeed
    {
        /// <summary>
        /// Постоянный ключ профиля.
        /// </summary>
        [DataMember(IsRequired = true)]
        public string Profile { get; set; }

        /// <summary>
        /// Календарная дата начала периода.
        /// </summary>
        [DataMember(IsRequired = true)]
        public int Period { get; set; }

        /// <summary>
        /// Отправленные и полученные байты за период на этом устройстве.
        /// </summary>
        [DataMember(IsRequired = true)]
        public long Used { get; set; }

        /// <summary>
        /// В локальной истории есть хотя бы одна запись за период. В сетевой процесс не передаётся.
        /// </summary>
        public bool Recorded { get; set; }

        /// <summary>
        /// Было ли предупреждение об этом периоде уже показано до запуска.
        /// </summary>
        [DataMember(IsRequired = true)]
        public bool Warned { get; set; }

        /// <summary>
        /// Признак ошибки чтения. Защищённый профиль остаётся закрытым до восстановления истории.
        /// </summary>
        [DataMember]
        public bool Unavailable { get; set; }

        /// <summary>
        /// Уникальная метка предупреждения в пределах расчётного периода.
        /// </summary>
        public string Mark => Profile + "/" + Period.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
