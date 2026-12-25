// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Globalization;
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
        /// Число байтов в одном десятичном гигабайте для ввода и отображения пакета.
        /// </summary>
        public const long BytesPerGigabyte = 1_000_000_000L;

        /// <summary>
        /// Единые ограничения для параметров формы и уже сохранённого пакета.
        /// </summary>
        bool ValidRange => Bytes > 0 && Bytes <= 1_000_000L * BytesPerGigabyte &&
            Day >= 1 && Day <= 31 && Warn >= 1 && Warn <= 100;

        /// <summary>
        /// Перевести введённые гигабайты в целые байты без округления и проверить поля периода.
        /// </summary>
        /// <param name="profile">Ключ ограничиваемого профиля.</param>
        /// <param name="amount">Размер в гигабайтах с точкой или запятой.</param>
        /// <param name="start">День начала периода.</param>
        /// <param name="warning">Порог однократного предупреждения в процентах.</param>
        /// <param name="stop">Приостанавливать передачи профиля при исчерпании лимита.</param>
        /// <returns>Проверенное ограничение для предпросмотра.</returns>
        public static TrafficLimit FromInput(string profile, string amount, string start, string warning, bool stop)
        {
            const string error = "Проверьте размер пакета, день от 1 до 31 и порог от 1 до 100%.";
            string value = amount.Trim().Replace(',', '.');
            if (value.Length > 18 || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var gigabytes) || !int.TryParse(start, out int day) ||
                !int.TryParse(warning, out int percent))
                throw new DisplayError(error);

            decimal bytes = gigabytes * BytesPerGigabyte;
            if (bytes != decimal.Truncate(bytes) || bytes > long.MaxValue)
                throw new DisplayError(error);
            var limit = new TrafficLimit { Profile = profile, Bytes = (long)bytes, Day = day, Warn = percent, Stop = stop };
            if (!limit.ValidRange)
                throw new DisplayError(error);
            return limit;
        }

        /// <summary>
        /// Проверить границы периода, порога и размера пакета.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Profile);
            ClientSettings.Require(ValidRange);
        }
    }
}
