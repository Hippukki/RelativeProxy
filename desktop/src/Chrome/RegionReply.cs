// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Контракт ответа GeoJS о регионе выхода.
    /// </summary>
    [DataContract]
    internal sealed class RegionReply
    {
        /// <summary>
        /// IP-адрес, для которого определён регион.
        /// </summary>
        [DataMember(Name = "ip")]
        public string Ip { get; set; }

        /// <summary>
        /// Двухбуквенный код страны.
        /// </summary>
        [DataMember(Name = "country_code")]
        public string Country { get; set; }

        /// <summary>
        /// Идентификатор часового пояса IANA.
        /// </summary>
        [DataMember(Name = "timezone")]
        public string Zone { get; set; }

        /// <summary>
        /// Широта в текстовом виде.
        /// </summary>
        [DataMember(Name = "latitude")]
        public string Latitude { get; set; }

        /// <summary>
        /// Долгота в текстовом виде.
        /// </summary>
        [DataMember(Name = "longitude")]
        public string Longitude { get; set; }

        /// <summary>
        /// Радиус точности в километрах.
        /// </summary>
        [DataMember(Name = "accuracy")]
        public double? Accuracy { get; set; }
    }
}
