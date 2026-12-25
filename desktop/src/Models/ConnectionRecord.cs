// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Профиль с постоянным ключом. Номер ячейки нужен только старому редактору ручных профилей.
    /// </summary>
    [DataContract]
    internal sealed class ConnectionRecord
    {
        /// <summary>
        /// Постоянный ключ подключения, не зависящий от позиции в списке.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; } = ClientSettings.NewId();

        /// <summary>
        /// Отображаемое название в пределах источника.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }

        /// <summary>
        /// Параметры подключения. При сохранении ручного профиля заменяются ссылкой на Credential Manager.
        /// </summary>
        [DataMember(Name = "server")]
        public ServerSpec Server { get; set; }

        /// <summary>
        /// Номер ячейки ручного редактора или ноль для внешнего источника.
        /// </summary>
        [DataMember(Name = "slot")]
        public int Slot { get; set; }

        /// <summary>
        /// Идентификатор подписки при наличии.
        /// </summary>
        [DataMember(Name = "source")]
        public string Source { get; set; }

        /// <summary>
        /// Двухбуквенный код заявленной страны либо отсутствие данных.
        /// </summary>
        [DataMember(Name = "country")]
        public string Country { get; set; }

        /// <summary>
        /// Признак добавления профиля в избранное.
        /// </summary>
        [DataMember(Name = "favorite")]
        public bool Favorite { get; set; }

        /// <summary>
        /// Устойчивый ключ узла, если его предоставляет оператор.
        /// </summary>
        [DataMember(Name = "externalId")]
        public string ExternalId { get; set; }

        /// <summary>
        /// Ключ записи диспетчера учётных данных, допустимый только во внутреннем файле Windows.
        /// </summary>
        [DataMember(Name = "access", EmitDefaultValue = false)]
        internal string Access { get; set; }

        /// <summary>
        /// Признак профиля, созданного вручную.
        /// </summary>
        public bool Manual => Source == null && Slot > 0;

        /// <summary>
        /// Проверить запись после чтения из хранилища или передачи.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Id);
            ClientSettings.Require(Id != ExitRoute.Direct && Id != ExitRoute.Block && Id != ExitRoute.Default);
            ClientSettings.CheckLabel(Name, Manual ? 28 : 128);
            ClientSettings.Require(Access == null && Server != null && Slot >= 0 && Slot <= ProfileSlot.Limit);
            Server.Validate();
            ClientSettings.Require(!Manual || Server.IsProxy);
            if (Source != null)
            {
                ClientSettings.CheckId(Source);
                ClientSettings.Require(Slot == 0);
            }
            if (Country != null)
                ClientSettings.Require(ClientSettings.IsCountry(Country));
            if (ExternalId != null)
                ClientSettings.CheckLabel(ExternalId, 256);
        }

        /// <summary>
        /// Вернуть видимое имя без реквизитов подключения.
        /// </summary>
        /// <returns>Пользовательское название.</returns>
        public override string ToString() => Name;
    }
}
