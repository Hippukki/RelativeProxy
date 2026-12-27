// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Список разрешённых подключений, который можно назначить нескольким маршрутам.
    /// </summary>
    [DataContract]
    internal sealed class ServerPool
    {
        /// <summary>
        /// Постоянный ключ общей группы выходов.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; } = ClientSettings.NewId();

        /// <summary>
        /// Название набора серверов.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }

        /// <summary>
        /// Разрешённые идентификаторы профилей.
        /// </summary>
        [DataMember(Name = "members", IsRequired = true)]
        public List<string> Members { get; set; } = new List<string>();

        /// <summary>
        /// Закреплённый профиль при ручном выборе.
        /// </summary>
        [DataMember(Name = "pin")]
        public string Pin { get; set; }

        /// <summary>
        /// Единственная разрешённая страна при ограничении автовыбора.
        /// </summary>
        [DataMember(Name = "country")]
        public string Country { get; set; }

        /// <summary>
        /// Проверить список, в котором могут остаться ссылки на выведенные из подписки узлы.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Id);
            ClientSettings.CheckLabel(Name, 80);
            ClientSettings.Require(Members != null && Members.Count <= ClientSettings.MaxConnections &&
                Members.Distinct().Count() == Members.Count);
            foreach (var id in Members)
                ClientSettings.CheckId(id);
            if (Pin != null)
                ClientSettings.Require(Members.Contains(Pin) && Country == null);
            if (Country != null)
                ClientSettings.Require(ClientSettings.IsCountry(Country));
        }

        /// <summary>
        /// Вернуть видимое имя без реквизитов подключения.
        /// </summary>
        /// <returns>Пользовательское название.</returns>
        public override string ToString() => Name;
    }
}
