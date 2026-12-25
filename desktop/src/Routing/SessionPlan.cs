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
            sources = settings.Subscriptions.ToDictionary(s => s.Id);
            records = settings.Connections.ToDictionary(c => c.Id);
            var active = settings.Single
                ? settings.Groups.Where(g => g.AlwaysDirect).Concat(new[] { RouteGroup.Default(true) })
                : settings.AllGroups;
            var groups = active.ToArray();
            Groups = groups.ToDictionary(g => g.Id);
            Index = new RuleIndex(groups, ServiceCatalog.Read(settings.Catalog));
            conditions = Index.Entries.ToLookup(rule => rule.Group.Id);
            Routes = groups.Select(Build).ToArray();
            Servers = Routes.SelectMany(r => r.Servers).Distinct().ToDictionary(id => id, id => records[id].Server);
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
            data.Connections.RemoveAll(c => !plan.Servers.ContainsKey(c.Id));
            foreach (var source in data.Subscriptions)
            {
                source.Url = null;
                source.Auto = false;
            }
            data.Validate();
            return data;
        }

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
        /// <param name="g">Правило или общий маршрут.</param>
        /// <returns>Разрешённые серверы и условия одного маршрута.</returns>
        ExitRoute Build(RouteGroup g)
        {
            var ids = new List<string>();
            bool direct = false;
            if (!g.Paused)
            {
                switch (g.Target)
                {
                    case "direct":
                        direct = true;
                        break;
                    case "active":
                    case "profile":
                        var key = g.Target == "active" ? Settings.ActiveId : g.Reference;
                        if (key != null && records.ContainsKey(key))
                            ids.Add(key);
                        break;
                    case "pool":
                        var pool = Settings.Pools.Find(p => p.Id == g.Reference);
                        if (pool != null)
                            ids.AddRange(pool.Members.Where(id => records.ContainsKey(id) &&
                                (pool.Pin == null || pool.Pin == id) &&
                                (pool.Country == null || pool.Country == records[id].Country)));
                        break;
                }
                if (ids.Count > 0 && g.Failure == "direct")
                    direct = true;
                if (ids.Count > 0 && g.Failure == "backup" && records.ContainsKey(g.Backup))
                {
                    var country = g.Target == "pool" ? Settings.Pools.Find(p => p.Id == g.Reference)?.Country : null;
                    if (country == null || records[g.Backup].Country == country)
                        ids.Add(g.Backup);
                }
            }
            var items = conditions[g.Id].Select(r => r.Member).ToList();
            return new ExitRoute(g.Id, ids, direct, items.Where(i => i.Kind == "domain").Select(i => i.Name),
                items.Where(i => i.Kind == "windows").Select(i => i.Name), g.AlwaysDirect,
                g.Id == "v1-proxy" && Settings.LegacyRoutes && items.Any(i => i.Kind == "windows"));
        }
    }
}
