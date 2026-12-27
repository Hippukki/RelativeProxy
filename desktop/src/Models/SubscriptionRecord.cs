// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Один источник. Последняя попытка и срок действия измеряются в секундах Unix UTC.
    /// </summary>
    [DataContract]
    internal sealed class SubscriptionRecord
    {
        /// <summary>
        /// Постоянный идентификатор подписки.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; } = ClientSettings.NewId();

        /// <summary>
        /// Понятное имя поставщика или пакета.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }

        /// <summary>
        /// Личная ссылка поставщика. При переносе без доступа отсутствует.
        /// </summary>
        [DataMember(Name = "url")]
        public string Url { get; set; }

        /// <summary>
        /// Согласие на автоматическое обновление.
        /// </summary>
        [DataMember(Name = "auto")]
        public bool Auto { get; set; }

        /// <summary>
        /// Разрешение отправлять идентификатор этой установки при обновлении по сохранённой ссылке.
        /// </summary>
        [DataMember(Name = "sendDeviceId", EmitDefaultValue = false)]
        public bool SendDeviceId { get; set; }

        /// <summary>
        /// Время последнего принятого списка или ноль до первого успеха.
        /// </summary>
        [DataMember(Name = "lastSuccess")]
        public long LastSuccess { get; set; }

        /// <summary>
        /// Время последнего обращения к поставщику или ноль до первой попытки.
        /// </summary>
        [DataMember(Name = "lastAttempt")]
        public long LastAttempt { get; set; }

        /// <summary>
        /// Безопасное описание результата без ответа провайдера и ссылки.
        /// </summary>
        [DataMember(Name = "result")]
        public string Result { get; set; }

        /// <summary>
        /// Время окончания доступа либо отсутствие данных.
        /// </summary>
        [DataMember(Name = "expires")]
        public long? Expires { get; set; }

        /// <summary>
        /// Объём отправленных байтов по данным оператора.
        /// </summary>
        [DataMember(Name = "upload")]
        public long? Upload { get; set; }

        /// <summary>
        /// Объём полученных байтов по данным оператора.
        /// </summary>
        [DataMember(Name = "download")]
        public long? Download { get; set; }

        /// <summary>
        /// Размер пакета в байтах по данным оператора.
        /// </summary>
        [DataMember(Name = "total")]
        public long? Total { get; set; }

        /// <summary>
        /// Признак истёкшего доступа по данным поставщика.
        /// </summary>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Истина, если известный срок действия уже прошёл.</returns>
        public bool Expired(long now) => Expires.HasValue && Expires.Value <= now;

        /// <summary>
        /// Проверить источник. Перенос без ссылки не даёт разрешения на обновление.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Id);
            ClientSettings.CheckLabel(Name, 80);
            if (Url == null)
                ClientSettings.Require(!Auto && !SendDeviceId);
            else
                ClientSettings.Require(Url.Length <= 8192 && Uri.TryCreate(Url, UriKind.Absolute, out var address) &&
                    address.Scheme == "https" && address.UserInfo.Length == 0 && !address.IsLoopback && address.Host.Length > 0);
            ClientSettings.Require(LastSuccess >= 0 && LastAttempt >= 0 && !(Upload < 0 || Download < 0 ||
                Total < 0 || Expires < 0 || Expires > 253402300799L));
            if (Result != null)
                ClientSettings.CheckLabel(Result, 256);
        }

        /// <summary>
        /// Вернуть видимое имя без реквизитов подключения.
        /// </summary>
        /// <returns>Пользовательское название.</returns>
        public override string ToString() => Name;
    }
}
