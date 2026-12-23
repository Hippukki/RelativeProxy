using System;
using System.Collections.Generic;
using System.Linq;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <remarks>Раздельная маршрутизация учитывает сначала домены, затем приложения и маршрут по умолчанию.</remarks>
    internal static partial class TunnelConfig
    {
        /// <summary>
        /// Домены, для которых ядро сохраняет имя при подключении по DNS.
        /// </summary>
        static readonly string[] PreserveNames = { "chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com" };

        /// <summary>
        /// Дополнительные точные имена TLS для адресов из кеша.
        /// </summary>
        static readonly string[] CachedTlsHosts =
        {
            "ws.chatgpt.com", "auth.openai.com", "auth0.openai.com",
            "chat.openai.com", "cdn.oaistatic.com", "files.oaiusercontent.com"
        };

        /// <summary>
        /// Построить правила раздельной маршрутизации.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <returns>Раздел маршрутов с резервным направлением.</returns>
        static JsonObject SplitRoutes(TrafficPlan plan)
        {
            var rules = new List<JsonObject>();
            AddSystemRules(rules);
            if (plan.UseDomainRules)
            {
                // Повторяем правила для адресов из кеша, когда ядро уточнит домен по протоколу.
                var domainRules = BuildDomainRules(plan.DomainsByPriority);
                rules.AddRange(domainRules);
                AddSniffRules(rules);
                RestoreTlsNames(rules, plan);
                rules.AddRange(domainRules);
            }
            AddApplicationRules(rules, plan.Applications);

            bool fallbackProxy = plan.ProxyForUnknownApp;
            if (!plan.DefaultProxy && fallbackProxy)
            {
                // Неизвестный процесс должен сохранить защиту при сбое поиска PID.
                rules.Add(Obj("process_path_regex", ".+", "action", "route", "outbound", DirectOutbound));
            }
            if (fallbackProxy)
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));

            return Obj("auto_detect_interface", true, "rules", rules.ToArray(),
                "final", fallbackProxy ? ProxyOutbound : DirectOutbound);
        }

        /// <summary>
        /// Направить DNS и контрольные запросы до пользовательских правил.
        /// </summary>
        /// <param name="rules">Формируемый список правил.</param>
        static void AddSystemRules(List<JsonObject> rules)
        {
            rules.Add(DnsRule());
            rules.Add(Obj("network", "icmp", "action", "reject"));
            rules.Add(Obj("network", "tcp", "ip_cidr", Resolver + "/32", "port", 443,
                "action", "route", "outbound", ProxyOutbound));
            rules.Add(Obj("process_path_regex", RouteEntry.ProcessPattern("relativeproxy.exe"),
                "action", "route", "outbound", ProxyOutbound));
        }

        /// <summary>
        /// Подготовить настройки DNS с учётом прямых исключений.
        /// </summary>
        /// <param name="resolver">Удалённый DNS-сервер.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <returns>Раздел DNS с виртуальными адресами для нужных доменов.</returns>
        static JsonObject BuildDns(JsonObject resolver, TrafficPlan plan)
        {
            if (!plan.UseDomainRules)
                return Obj("servers", new[] { resolver }, "final", "remote");

            var synthetic = Obj("type", "fakeip", "tag", "listed",
                "inet4_range", "198.18.0.0/15", "inet6_range", "2001:2::/48");
            var names = plan.DomainsByPriority.Select(rule => rule.Name)
                .Concat(plan.AllAppsProxied ? PreserveNames : Array.Empty<string>())
                .Distinct().ToArray();
            var select = Obj("query_type", new[] { "A", "AAAA" }, "domain_suffix", names,
                "action", "route", "server", "listed", "rewrite_ttl", 1);

            return Obj("servers", new[] { resolver, synthetic }, "rules", new[] { select }, "final", "remote");
        }

        /// <summary>
        /// Добавить маршрут и при необходимости запретить UDP.
        /// </summary>
        /// <param name="rules">Список правил ядра.</param>
        /// <param name="field">Поле сопоставления.</param>
        /// <param name="values">Имена доменов или шаблоны путей.</param>
        /// <param name="throughProxy">Признак направления через прокси.</param>
        static void AddRoute(List<JsonObject> rules, string field, string[] values, bool throughProxy)
        {
            if (throughProxy)
                rules.Add(Obj(field, values, "network", "udp", "action", "reject", "no_drop", true));

            rules.Add(Obj(field, values, "action", "route",
                "outbound", throughProxy ? ProxyOutbound : DirectOutbound));
        }

        /// <summary>
        /// Сгруппировать домены по приоритету и направлению.
        /// </summary>
        /// <param name="domains">Домены от наиболее точного к общему.</param>
        /// <returns>Правила для обоих проходов распознавания.</returns>
        static List<JsonObject> BuildDomainRules(IEnumerable<RouteEntry> domains)
        {
            var rules = new List<JsonObject>();
            foreach (var level in domains.GroupBy(rule => rule.Depth))
            {
                foreach (var group in level.GroupBy(rule => rule.Proxy))
                    AddRoute(rules, "domain_suffix", group.Select(rule => rule.Name).ToArray(), group.Key);
            }
            return rules;
        }

        /// <summary>
        /// Добавить правила для исполняемых файлов.
        /// </summary>
        /// <param name="rules">Список правил ядра.</param>
        /// <param name="apps">Правила приложений.</param>
        static void AddApplicationRules(List<JsonObject> rules, IEnumerable<RouteEntry> apps)
        {
            foreach (var group in apps.GroupBy(app => app.Proxy))
            {
                var patterns = group.Select(app => RouteEntry.ProcessPattern(app.Name)).ToArray();
                AddRoute(rules, "process_path_regex", patterns, group.Key);
            }
        }

        /// <summary>
        /// Включить определение имени по протоколу для неизвестных адресов.
        /// </summary>
        /// <param name="rules">Формируемый список правил.</param>
        static void AddSniffRules(List<JsonObject> rules)
        {
            // Сохраняем известное имя, даже если внешнее имя TLS отличается.
            var unknown = Obj("domain_regex", ".+", "invert", true);
            rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "tcp"), unknown },
                "action", "sniff", "sniffer", new[] { "tls", "http" }, "timeout", "600ms"));
            rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "udp", "port", 443), unknown },
                "action", "sniff", "sniffer", new[] { "quic" }, "timeout", "600ms"));
        }

        /// <summary>
        /// Восстановить точные имена TLS для соединений по адресу из кеша.
        /// </summary>
        /// <remarks>Прямые исключения сохраняют исходное назначение.</remarks>
        /// <param name="rules">Формируемый список правил.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        static void RestoreTlsNames(List<JsonObject> rules, TrafficPlan plan)
        {
            var compatibleHosts = PreserveNames.Concat(CachedTlsHosts)
                .Where(host => plan.Match(null, host)?.Proxy ?? plan.AllAppsProxied);
            var names = plan.DomainsByPriority.Where(rule => rule.Proxy).Select(rule => rule.Name).Concat(compatibleHosts);

            foreach (string host in names.Distinct())
                rules.Add(Obj("network", "tcp", "port", 443, "protocol", "tls", "domain", host,
                    "action", "route-options", "override_address", host));
        }
    }
}
