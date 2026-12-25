// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Настройка локального расчётного периода одного профиля. Расход хранится отдельно.
    /// </summary>
    [DataContract]
    internal sealed class TrafficLimit
    {
        /// <summary>
        /// Идентификатор ограничиваемого профиля.
        /// </summary>
        [DataMember(Name = "profile", IsRequired = true)]
        public string Profile { get; set; }

        /// <summary>
        /// Размер пакета в байтах на один расчётный период.
        /// </summary>
        [DataMember(Name = "bytes", IsRequired = true)]
        public long Bytes { get; set; }

        /// <summary>
        /// День начала периода, от 1 до 31.
        /// </summary>
        [DataMember(Name = "day", IsRequired = true)]
        public int Day { get; set; } = 1;

        /// <summary>
        /// Порог однократного предупреждения в процентах.
        /// </summary>
        [DataMember(Name = "warn", IsRequired = true)]
        public int Warn { get; set; } = 80;

        /// <summary>
        /// Признак остановки платного выхода при достижении лимита.
        /// </summary>
        [DataMember(Name = "stop", IsRequired = true)]
        public bool Stop { get; set; } = true;

        /// <summary>
        /// Проверить границы периода, порога и размера пакета.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Profile);
            ClientSettings.Require(Bytes > 0 && Bytes <= 1000000000000000L && Day >= 1 && Day <= 31 &&
                Warn >= 1 && Warn <= 100);
        }
    }
}
