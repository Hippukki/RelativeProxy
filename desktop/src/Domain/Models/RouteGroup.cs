// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Назначение сервисов с явным выбором при исчерпании доступных серверов.
    /// </summary>
    [DataContract]
    internal sealed class RouteGroup
    {
        /// <summary>
        /// Постоянный ключ назначения.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; } = ClientSettings.NewId();

        /// <summary>
        /// Название группы в списке маршрутов.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }

        /// <summary>
        /// Выбранный вручную значок. Отсутствие значения включает подбор по группе.
        /// </summary>
        [DataMember(Name = "groupIcon", EmitDefaultValue = false)]
        public string GroupIcon { get; set; }

        /// <summary>
        /// Независимый ключ цвета из встроенной палитры.
        /// </summary>
        [DataMember(Name = "groupColor", EmitDefaultValue = false)]
        public string GroupColor { get; set; }

        /// <summary>
        /// Состав группы сайтов, программ и сервисов.
        /// </summary>
        [DataMember(Name = "items", IsRequired = true)]
        public List<RouteMember> Items { get; set; } = new List<RouteMember>();

        /// <summary>
        /// Тип основного назначения.
        /// </summary>
        [DataMember(Name = "target", IsRequired = true)]
        public string Target { get; set; } = "direct";

        /// <summary>
        /// Идентификатор конкретного подключения либо группы серверов.
        /// </summary>
        [DataMember(Name = "ref")]
        public string Reference { get; set; }

        /// <summary>
        /// Действие при недоступности выбранного выхода.
        /// </summary>
        [DataMember(Name = "failure", IsRequired = true)]
        public string Failure { get; set; } = "stop";

        /// <summary>
        /// Идентификатор профиля, явно разрешённого для резерва.
        /// </summary>
        [DataMember(Name = "backup")]
        public string Backup { get; set; }

        /// <summary>
        /// Правило по-прежнему совпадает, но блокирует передачу, включая резерв.
        /// </summary>
        [DataMember(Name = "paused")]
        public bool Paused { get; set; }

        /// <summary>
        /// Сохранённое выключенное правило не участвует в сопоставлении. Приостановленное правило блокирует трафик.
        /// </summary>
        [DataMember(Name = "disabled", EmitDefaultValue = false)]
        public bool Disabled { get; set; }

        /// <summary>
        /// Сохранить защиту старых списков программ при неизвестном процессе Windows.
        /// </summary>
        [DataMember(Name = "protectUnknownApp", EmitDefaultValue = false)]
        public bool ProtectUnknownApp { get; set; }

        /// <summary>
        /// Признак безусловного прямого маршрута приложения.
        /// </summary>
        [DataMember(Name = "alwaysDirect")]
        public bool AlwaysDirect { get; set; }

        /// <summary>
        /// Создать общее назначение без условий.
        /// </summary>
        /// <param name="proxy">Использовать выбор прокси из прежних настроек.</param>
        /// <param name="appearance">Источник оформления общей строки в режиме одного подключения.</param>
        /// <returns>Общий маршрут без списка элементов.</returns>
        public static RouteGroup Default(bool proxy, RouteGroup appearance = null) => new RouteGroup
        {
            Id = ExitRoute.Default, Name = "Остальной трафик", Target = proxy ? "active" : "direct",
            GroupIcon = appearance?.GroupIcon, GroupColor = appearance?.GroupColor
        };

        /// <summary>
        /// Проверить политику, не подменяя отсутствующее подключение общим маршрутом.
        /// </summary>
        /// <param name="isDefault">Признак общего назначения без условий.</param>
        public void Validate(bool isDefault)
        {
            ClientSettings.CheckId(Id);
            ClientSettings.CheckLabel(Name, 80);
            if (GroupIcon != null) ClientSettings.CheckId(GroupIcon);
            if (GroupColor != null) ClientSettings.CheckId(GroupColor);
            ClientSettings.Require((Id == ExitRoute.Default) == isDefault && Items != null &&
                (isDefault ? Items.Count == 0 : Items.Count > 0));
            foreach (var item in Items)
                item.Validate();
            ClientSettings.Require(Items.Select(member => member.Key).Distinct().Count() == Items.Count);
            if (Target == "profile" || Target == "pool")
                ClientSettings.CheckId(Reference);
            else
                ClientSettings.Require(Reference == null && (Target == "active" || Target == "direct"));
            if (Failure == "backup")
                ClientSettings.CheckId(Backup);
            else
                ClientSettings.Require(Backup == null && (Failure == "stop" || Failure == "direct" || Failure == "immediate"));
            if (Target == "direct")
                ClientSettings.Require(Failure == "stop");
            ClientSettings.Require(!Disabled || !isDefault && !AlwaysDirect);
            if (AlwaysDirect)
                ClientSettings.Require(!isDefault && Target == "direct" && !Paused &&
                    Items.All(member => member.Kind == "windows" || member.Kind == "android"));
        }

        /// <summary>
        /// Вернуть видимое имя без реквизитов подключения.
        /// </summary>
        /// <returns>Пользовательское название.</returns>
        public override string ToString() => Name;
    }
}
