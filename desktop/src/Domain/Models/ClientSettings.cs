// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Версионированный снимок настроек. Выбор хранится независимо от порядка и названий.
    /// </summary>
    [DataContract]
    internal sealed class ClientSettings
    {
        /// <summary>
        /// Максимум профилей всех источников в одном снимке.
        /// </summary>
        public const int MaxConnections = 4096;

        /// <summary>
        /// Максимум явно назначенных объектов пользователя.
        /// </summary>
        public const int MaxRules = 4096;

        /// <summary>
        /// Максимум групп одного типа, не считая общего назначения.
        /// </summary>
        public const int MaxGroups = 256;

        /// <summary>
        /// Номер формата локальных настроек.
        /// </summary>
        [DataMember(Name = "version", IsRequired = true)]
        public int Version { get; set; } = 2;

        /// <summary>
        /// Ключ последней записи для обнаружения устаревшего черновика.
        /// </summary>
        [DataMember(Name = "revision", IsRequired = true)]
        public string Revision { get; set; } = NewId();

        /// <summary>
        /// Выбранный сервер прежней версии. Нужен только для переноса назначений.
        /// </summary>
        [DataMember(Name = "active", EmitDefaultValue = false)]
        public string ActiveId { get; set; }

        /// <summary>
        /// Сохранённый режим одного подключения до переноса на явные маршруты.
        /// </summary>
        [DataMember(Name = "single", EmitDefaultValue = false)]
        public bool Single { get; set; }

        /// <summary>
        /// Ручные профили и узлы всех подписок.
        /// </summary>
        [DataMember(Name = "connections", IsRequired = true)]
        public List<ConnectionRecord> Connections { get; set; } = new List<ConnectionRecord>();

        /// <summary>
        /// Источники серверов и последние сведения поставщиков.
        /// </summary>
        [DataMember(Name = "subscriptions", IsRequired = true)]
        public List<SubscriptionRecord> Subscriptions { get; set; } = new List<SubscriptionRecord>();

        /// <summary>
        /// Общие наборы разрешённых серверов.
        /// </summary>
        [DataMember(Name = "pools", IsRequired = true)]
        public List<ServerPool> Pools { get; set; } = new List<ServerPool>();

        /// <summary>
        /// Назначения для сервисов, сайтов и приложений.
        /// </summary>
        [DataMember(Name = "groups", IsRequired = true)]
        public List<RouteGroup> Groups { get; set; } = new List<RouteGroup>();

        /// <summary>
        /// Правило для трафика без совпадений.
        /// </summary>
        [DataMember(Name = "default", IsRequired = true)]
        public RouteGroup Rest { get; set; } = RouteGroup.Default(true);

        /// <summary>
        /// Ограничения платных профилей без накопленных счётчиков.
        /// </summary>
        [DataMember(Name = "limits", IsRequired = true)]
        public List<TrafficLimit> Limits { get; set; } = new List<TrafficLimit>();

        /// <summary>
        /// Пакеты Android, которые должны оставаться вне системного VPN.
        /// </summary>
        [DataMember(Name = "excludedApps", IsRequired = true)]
        public List<string> ExcludedApps { get; set; } = new List<string>();

        /// <summary>
        /// Принятая пользователем версия данных каталога или отсутствие локального обновления.
        /// </summary>
        [DataMember(Name = "catalog")]
        public string Catalog { get; set; }

        /// <summary>
        /// Последний согласованный состав для отката без восстановления профилей и счётчиков.
        /// </summary>
        [DataMember(Name = "previousCatalog", EmitDefaultValue = false)]
        public string PreviousCatalog { get; set; }

        /// <summary>
        /// Выбранный профиль либо отсутствие совпадения после его удаления.
        /// </summary>
        public ConnectionRecord Active => Connections.Find(connection => connection.Id == ActiveId);

        /// <summary>
        /// Все явные группы и общее назначение.
        /// </summary>
        public IEnumerable<RouteGroup> AllGroups => Groups.Concat(new[] { Rest });

        /// <summary>
        /// Правила прежних двух списков без новых назначений, приостановки и резервов.
        /// </summary>
        public bool LegacyRoutes => !Single && Groups.Sum(group => group.Items.Count) <= TrafficPlan.Limit &&
            Groups.All(group => group.Id == "v1-proxy" && group.Target == "active" || group.Id == "v1-direct" && group.Target == "direct") &&
            AllGroups.All(group => !group.Paused && !group.AlwaysDirect && group.Failure == "stop" &&
                (group.Target == "active" || group.Target == "direct") && group.Items.All(member => member.Kind == "windows" || member.Kind == "android" || member.Kind == "domain"));

        /// <summary>
        /// Создать снимок для подключения без записи реквизитов на диск.
        /// Замена старого входа сохраняет привязку к расходу даже при разовом использовании.
        /// </summary>
        /// <param name="login">Введённые реквизиты подключения.</param>
        /// <param name="slot">Существующая ячейка или отсутствие для нового входа.</param>
        /// <param name="remember">Подготовить ячейку для записи после успешной проверки.</param>
        /// <returns>Отдельные настройки запуска с тем же номером ревизии.</returns>
        public ClientSettings WithLogin(Profile login, ProfileSlot slot, bool remember)
        {
            var next = Copy();
            if (slot == null && remember)
            {
                var slots = next.Connections
                    .Where(connection => connection.Manual)
                    .Select(connection => new ProfileSlot(connection.Slot, connection.Name)).ToArray();
                var label = slots.Length == 0 ? "Основной" : "Прокси";
                int index = 2;
                while (slots.Any(candidate => candidate.Name.Equals(label, StringComparison.OrdinalIgnoreCase)))
                    label = "Профиль " + index++;
                slot = ProfileSlot.Create(slots, label);
            }
            if (slot == null)
            {
                var temporary = new ConnectionRecord { Name = "Разовое подключение", Server = new ServerSpec(login) };
                next.Connections.Add(temporary);
                next.ActiveId = temporary.Id;
            }
            else
                next.ActiveId = next.Put(slot, login).Id;
            next.Validate();
            return next;
        }

        /// <summary>
        /// Создать независимый ключ, не содержащий адреса, реквизитов и имени.
        /// </summary>
        /// <returns>Уникальный ключ в шестнадцатеричном виде.</returns>
        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>
        /// Отклонить снимок при нарушении обязательного условия.
        /// </summary>
        /// <param name="condition">Проверяемое условие.</param>
        internal static void Require(bool condition)
        {
            if (!condition)
                throw new InvalidDataException("Invalid settings");
        }

        /// <summary>
        /// Проверить формат внутреннего идентификатора.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        internal static void CheckId(string id) => ExitRoute.Token(id);

        /// <summary>
        /// Проверить отображаемый текст и исключить управляющие символы.
        /// </summary>
        /// <param name="name">Название элемента.</param>
        /// <param name="maximum">Максимальная длина в символах.</param>
        internal static void CheckLabel(string name, int maximum)
        {
            Require(!string.IsNullOrWhiteSpace(name) && name.Length <= maximum &&
                !name.Any(character => char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format));
        }

        /// <summary>
        /// Проверить формат двухбуквенного кода страны.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <returns>Истина при совпадении с двухбуквенным форматом.</returns>
        internal static bool IsCountry(string value) => Regex.IsMatch(value, @"\A[A-Z]{2}\z");

        /// <summary>
        /// Проверить структуру до сохранения, после загрузки и перед применением в сетевом процессе.
        /// </summary>
        public void Validate()
        {
            CheckId(Revision);
            Require(Version == 2 && Connections != null && Subscriptions != null && Pools != null && Groups != null &&
                Rest != null && Limits != null && ExcludedApps != null);
            Require(Connections.Count <= MaxConnections && Subscriptions.Count <= 128 &&
                Pools.Count <= MaxGroups && Groups.Count <= MaxGroups && Limits.Count <= MaxConnections &&
                ExcludedApps.Count <= MaxRules && (Catalog == null || Catalog.Length <= ServiceCatalog.MaxBytes) &&
                (PreviousCatalog == null || PreviousCatalog.Length <= ServiceCatalog.MaxBytes));

            var sources = new HashSet<string>();
            foreach (var source in Subscriptions)
            {
                source.Validate();
                Require(sources.Add(source.Id));
            }
            var identifiers = new HashSet<string>();
            var slots = new HashSet<int>();
            var manualNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var connection in Connections)
            {
                connection.Validate();
                Require(identifiers.Add(connection.Id) && (connection.Source == null || sources.Contains(connection.Source)));
                if (connection.Manual)
                    Require(slots.Add(connection.Slot) && manualNames.Add(connection.Name));
            }
            if (ActiveId != null)
                CheckId(ActiveId);
            identifiers.Clear();
            foreach (var pool in Pools)
            {
                pool.Validate();
                Require(identifiers.Add(pool.Id));
            }
            identifiers.Clear();
            Rest.Validate(true);
            var count = 0;
            foreach (var group in Groups)
            {
                group.Validate(false);
                count += group.Items.Count;
                Require(identifiers.Add(group.Id) && count <= MaxRules);
            }
            identifiers.Clear();
            foreach (var limit in Limits)
            {
                limit.Validate();
                Require(identifiers.Add(limit.Profile));
            }
            identifiers.Clear();
            foreach (var app in ExcludedApps)
            {
                new RouteMember("android", app);
                Require(identifiers.Add(app));
            }
        }

        /// <summary>
        /// Создать черновик, не разделяющий изменяемые коллекции с действующим снимком.
        /// </summary>
        /// <returns>Снимок для редактирования.</returns>
        public ClientSettings Copy() => SettingsCodec.Clone(this);

        /// <summary>
        /// При открытии прежних настроек закрепить сервер за каждым правилом.
        /// В режиме одного подключения действовали только общий маршрут и прямые исключения.
        /// </summary>
        public void BindSavedRoutes()
        {
            if (Single)
            {
                foreach (var group in Groups)
                    group.Disabled = !group.AlwaysDirect;
                Rest = RouteGroup.Default(true);
            }
            else if (Connections.Count == 0 && ActiveId == null && Groups.Count == 0 &&
                Rest.Target == "active" && !Rest.Paused && Rest.Failure == "stop" && Subscriptions.Count == 0)
                Rest = RouteGroup.Default(false);

            bool legacy = LegacyRoutes;
            foreach (var group in AllGroups.Where(group => group.Target == "active"))
            {
                group.Target = "profile";
                group.Reference = ActiveId ?? NewId();
                group.Paused |= Active == null;
                group.ProtectUnknownApp = legacy && group.Id == "v1-proxy";
            }
            ActiveId = null;
            Single = false;
        }

        /// <summary>
        /// Прочитать прежние списки до привязки правил к сохранённому серверу.
        /// </summary>
        /// <param name="plan">Проверенные правила предыдущего формата.</param>
        public void SetLegacyRules(TrafficPlan plan)
        {
            Rest = RouteGroup.Default(plan.DefaultProxy);
            Groups = plan.Items.GroupBy(entry => entry.Proxy).Select(list => new RouteGroup
            {
                Id = list.Key ? "v1-proxy" : "v1-direct",
                Name = list.Key ? "Через прокси" : "Напрямую",
                Target = list.Key ? "active" : "direct",
                Items = list.Select(entry => new RouteMember(entry.App ? "windows" : "domain", entry.Name)).ToList()
            }).ToList();
        }

        /// <summary>
        /// Вернуть совместимое представление или отказать в неявной потере назначений.
        /// </summary>
        /// <returns>Эквивалентный набор прежних правил.</returns>
        public TrafficPlan LegacyPlan()
        {
            if (AllGroups.Any(group => group.AlwaysDirect || group.Paused || group.Failure != "stop" ||
                (group.Target != "active" && group.Target != "direct") ||
                group.Items.Any(member => member.Kind != "domain" && member.Kind != "windows")))
                throw new DisplayError("Для этих маршрутов требуется новый формат.");
            var items = Groups.SelectMany(group => group.Items.Select(member =>
                new RouteEntry(member.Kind == "windows", group.Target == "active", member.Name)));
            return new TrafficPlan(Rest.Target == "active", items);
        }

        /// <summary>
        /// Прочитать прежние номера слотов только при первом переносе.
        /// </summary>
        /// <param name="slots">Найденные ячейки старого хранилища.</param>
        /// <param name="load">Функция чтения старого профиля.</param>
        /// <param name="selected">Номер выбранной ячейки.</param>
        /// <param name="rules">Правила старого редактора.</param>
        /// <returns>Проверенный снимок после переноса.</returns>
        public static ClientSettings Migrate(IEnumerable<ProfileSlot> slots, Func<ProfileSlot, Profile> load,
            int selected, TrafficPlan rules)
        {
            var data = new ClientSettings();
            data.SetLegacyRules(rules);
            foreach (var slot in slots)
            {
                var old = load(slot);
                if (old == null)
                    throw new DisplayError("Профиль недоступен. Перенос не выполнен.");
                var record = new ConnectionRecord { Slot = slot.Id, Name = slot.Name, Server = new ServerSpec(old) };
                data.Connections.Add(record);
                if (slot.Id == selected || data.ActiveId == null)
                    data.ActiveId = record.Id;
            }
            data.Validate();
            return data;
        }

        /// <summary>
        /// Сохранить идентичность при редактировании, выдать новый ключ при повторном использовании ячейки.
        /// </summary>
        /// <param name="slot">Ячейка ручного профиля.</param>
        /// <param name="profile">Параметры подключения.</param>
        /// <returns>Добавленный или изменённый профиль.</returns>
        public ConnectionRecord Put(ProfileSlot slot, Profile profile)
        {
            var record = Connections.Find(connection => connection.Slot == slot.Id);
            if (record == null)
            {
                record = new ConnectionRecord { Slot = slot.Id };
                Connections.Add(record);
            }
            record.Name = slot.Name;
            record.Server = new ServerSpec(profile);
            return record;
        }
    }
}
