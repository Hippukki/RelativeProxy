// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Ссылка на непереданный профиль. На телефоне требует выбора замены или остановки.
    /// </summary>
    [DataContract]
    internal sealed class TransferReference
    {
        /// <summary>
        /// Ключ из экспортируемого правила или пула.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; }

        /// <summary>
        /// Понятная пользователю подпись без адреса и реквизитов.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }
    }
}
