// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Согласованные назначения и параметры разрешённых выходов работающего сеанса.
    /// </summary>
    internal sealed partial class SessionPlan
    {
        /// <summary>
        /// Снимок устройства без последующих изменений редактора.
        /// </summary>
        public readonly ClientSettings Settings;

        /// <summary>
        /// Только серверы, на которые ведут действующие правила и их явные резервы.
        /// </summary>
        public readonly Dictionary<string, ServerSpec> Servers;

        /// <summary>
        /// Скомпилированный список для генерации правил sing-box.
        /// </summary>
        public readonly ExitRoute[] Routes;

        /// <summary>
        /// Каталог этого снимка для раскрытия условий и подписей сервисов.
        /// </summary>
        public readonly ServiceCatalog Catalog;

        /// <summary>
        /// Эффективные правила текущего режима с указанием владельца каждого условия.
        /// </summary>
        public readonly RuleIndex Index;

        /// <summary>
        /// Группы, включая назначение для остального трафика.
        /// </summary>
        public readonly Dictionary<string, RouteGroup> Groups;

        /// <summary>
        /// Условия, сгруппированные по маршрутам для сборки конфигурации.
        /// </summary>
        readonly ILookup<string, RuleMatch> conditions;

        /// <summary>
        /// Индекс источников для мгновенной проверки срока действия профиля.
        /// </summary>
        readonly Dictionary<string, SubscriptionRecord> sources;

        /// <summary>
        /// Наборы разрешённых серверов по постоянным ключам.
        /// </summary>
        readonly Dictionary<string, ServerPool> pools;

        /// <summary>
        /// Профили, которые могут сопоставляться с выбранным маршрутом.
        /// </summary>
        readonly Dictionary<string, ConnectionRecord> records;

        /// <summary>
        /// Подготовить простой режим поверх сохранённых групп либо применить настройки пользователя.
        /// </summary>
        /// <param name="settings">Согласованный снимок настроек.</param>
        public SessionPlan(ClientSettings settings)
        {
            settings.Validate();
            Settings = settings;
            pools = settings.Pools.ToDictionary(pool => pool.Id);
            sources = settings.Subscriptions.ToDictionary(source => source.Id);
            records = settings.Connections.ToDictionary(connection => connection.Id);
            var active = settings.Single
                ? settings.Groups.Where(group => group.AlwaysDirect).Concat(new[] { RouteGroup.Default(true) })
                : settings.AllGroups;
            var groups = active.Where(group => !group.Disabled).ToArray();
            Groups = groups.ToDictionary(group => group.Id);
            Catalog = ServiceCatalog.Read(settings.Catalog);
            Index = new RuleIndex(groups, Catalog);
            conditions = Index.Entries.ToLookup(rule => rule.Group.Id);
            Routes = groups.Select(Build).ToArray();
            Servers = Routes.SelectMany(route => route.Servers).Distinct().ToDictionary(id => id, id => records[id].Server);
        }

        /// <summary>
        /// Проверить, относится ли текущий выход к тем же условиям сохранённой группы.
        /// При смене сервера можно сравнивать выходы. При переносе сервиса или изменении
        /// его адресов прежнее решение уже не описывает сохранённый состав.
        /// </summary>
        /// <param name="saved">План следующего подключения.</param>
        /// <param name="id">Постоянный ключ группы.</param>
        /// <returns>Группа действует в обоих планах с теми же условиями независимо от их порядка.</returns>
        public bool SameConditions(SessionPlan saved, string id)
        {
            if (!Groups.TryGetValue(id, out var current) || !saved.Groups.TryGetValue(id, out var next))
                return false;
            if (this == saved)
                return true;
            if (current.AlwaysDirect != next.AlwaysDirect)
                return false;
            if (!current.AlwaysDirect && Settings.Single != saved.Settings.Single)
                return false;

            static bool SameMembers(IEnumerable<RouteMember> left, IEnumerable<RouteMember> right) =>
                left.Select(item => item.Key).ToHashSet(StringComparer.Ordinal).SetEquals(right.Select(item => item.Key));

            return SameMembers(current.Items, next.Items) &&
                SameMembers(conditions[id].Select(rule => rule.Member), saved.conditions[id].Select(rule => rule.Member));
        }

        /// <summary>
        /// Получить изолированный снимок сетевого процесса, не отправляя ему доступ к обновлению подписки.
        /// </summary>
        /// <param name="settings">Согласованный снимок настроек.</param>
        /// <returns>Проверяемый снимок используемых назначений.</returns>
        public static ClientSettings ForWorker(ClientSettings settings)
        {
            var data = settings.Copy();
            var plan = new SessionPlan(data);
            data.PreviousCatalog = null;
            var assigned = ServiceCatalog.Used(data);
            data.Catalog = plan.Catalog.Pack(plan.Catalog.Services.Where(item => assigned.Contains(item.Id)));
            data.Connections.RemoveAll(connection => !plan.Servers.ContainsKey(connection.Id));
            foreach (var source in data.Subscriptions)
            {
                source.Url = null;
                source.Auto = false;
                source.SendDeviceId = false;
            }
            data.Validate();
            return data;
        }

        /// <summary>
        /// Найти профиль в индексе текущей ревизии без повторного обхода списка.
        /// </summary>
        /// <param name="id">Ключ подключения, служебного выхода или отсутствие выбора.</param>
        /// <returns>Подключение либо отсутствие для неизвестного или встроенного выхода.</returns>
        public ConnectionRecord FindProfile(string id) =>
            id != null && records.TryGetValue(id, out var record) ? record : null;

        /// <summary>
        /// Проверить явно указанный срок действия при каждом измерении, включая возврат из сна.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Истина, если известный срок действия уже прошёл.</returns>
        public bool Expired(string id, long now)
        {
            var source = records[id].Source;
            return source != null && sources[source].Expired(now);
        }

        /// <summary>
        /// Выбрать разрешённые ссылки без автоматического включения новых серверов поставщика.
        /// </summary>
        /// <param name="group">Правило или общий маршрут.</param>
        /// <returns>Разрешённые серверы и условия одного маршрута.</returns>
        ExitRoute Build(RouteGroup group)
        {
            var pool = PoolFor(group);
            var servers = PrimaryServers(group, pool);
            bool direct = !group.Paused && (group.Target == "direct" || servers.Count > 0 && group.Failure == "direct");
            if (servers.Count > 0 && group.Failure == "backup" && records.TryGetValue(group.Backup, out var backup))
            {
                if (pool?.Country == null || backup.Country == pool.Country)
                    servers.Add(backup.Id);
            }

            var items = conditions[group.Id].Select(rule => rule.Member).ToList();
            var domains = items.Where(item => item.Kind == "domain" || item.Kind == "tld").Select(item => item.Name);
            var full = items.Where(item => item.Kind == "full").Select(item => item.Name);
            var applications = items.Where(item => item.Kind == "windows").Select(item => item.Name).ToArray();
            bool legacy = group.Id == "v1-proxy" && applications.Length > 0 &&
                (Settings.LegacyRoutes || group.ProtectUnknownApp && group.Target == "profile");
            return new ExitRoute(group.Id, servers, direct, domains, applications, group.AlwaysDirect, legacy, full);
        }

        /// <summary>
        /// Найти набор только у маршрута с соответствующим назначением.
        /// </summary>
        /// <param name="group">Правило или общий маршрут.</param>
        /// <returns>Выбранный набор или отсутствие при другом назначении либо удалении.</returns>
        public ServerPool PoolFor(RouteGroup group) =>
            group.Target == "pool" && group.Reference != null && pools.TryGetValue(group.Reference, out var pool)
                ? pool : null;

        /// <summary>
        /// Отобрать существующие серверы с учётом закрепления и приостановки.
        /// </summary>
        /// <param name="group">Правило или общий маршрут.</param>
        /// <param name="pool">Набор разрешённых серверов при выборе группы.</param>
        /// <returns>Профили в порядке выбора пользователя до добавления резерва.</returns>
        List<string> PrimaryServers(RouteGroup group, ServerPool pool)
        {
            var servers = new List<string>();
            if (group.Paused)
                return servers;
            if (group.Target == "active" || group.Target == "profile")
            {
                var id = group.Target == "active" ? Settings.ActiveId : group.Reference;
                if (id != null && records.ContainsKey(id))
                    servers.Add(id);
            }
            else if (pool != null)
            {
                foreach (var id in pool.Members)
                {
                    if (!records.TryGetValue(id, out var profile))
                        continue;
                    if (pool.Pin != null && pool.Pin != id)
                        continue;
                    if (pool.Country == null || pool.Country == profile.Country)
                        servers.Add(id);
                }
            }
            return servers;
        }
    }
}
