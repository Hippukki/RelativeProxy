// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <remarks>У каждого маршрута свой селектор. Все потребители профиля используют один общий ограничитель.</remarks>
    internal static partial class TunnelConfig
    {
        /// <summary>
        /// Только для определения исходной страны. Не является назначением селектора.
        /// </summary>
        internal const string OriginProbe = "globe-origin";

        /// <summary>
        /// Метка повторной проверки только прямой сети по адресу того же HTTPS-сервиса.
        /// </summary>
        internal const string DirectProbeRetry = "direct-ipv4";

        /// <summary>
        /// Имя узла определения выхода. При повторе меняется только адрес соединения внутри ядра.
        /// </summary>
        internal const string TraceHost = "one.one.one.one";

        /// <summary>
        /// Подготовить изолированный вход проверки ровно одного сервера без TUN и изменения системных маршрутов.
        /// </summary>
        /// <param name="server">Проверенный транспорт.</param>
        /// <param name="ports">Одноразовые реквизиты локального входа.</param>
        /// <returns>Конфигурация проверки в UTF-8.</returns>
        public static byte[] Test(ServerSpec server, EnginePorts ports)
        {
            var rules = new List<JsonObject>();
            var probe = ProbeInput(ports, new[] { "test" }, rules);
            return Encode(Obj("log", Obj("level", "error"),
                "inbounds", new[] { probe },
                "outbounds", new[] { server.Outbound("test"), Obj("type", "block", "tag", ExitRoute.Block) },
                "dns", Obj("servers", new[] { ResolverFor("bootstrap") }, "final", "bootstrap"),
                "route", Obj("rules", rules.ToArray(), "final", ExitRoute.Block)));
        }

        /// <summary>
        /// Создать управляемый выход, прерывающий активные соединения при смене назначения.
        /// </summary>
        /// <param name="tag">Метка в конфигурации ядра.</param>
        /// <param name="allowed">Список разрешённых выходов.</param>
        /// <param name="direct">Начать с прямого выхода, если это единственное разрешённое назначение.</param>
        /// <returns>Конфигурация селектора с возможностью остановки.</returns>
        static JsonObject Selector(string tag, IEnumerable<string> allowed, bool direct = false)
        {
            var members = new[] { ExitRoute.Block }.Concat(allowed).Distinct().ToArray();
            return Obj("type", "selector", "tag", tag, "outbounds", members,
                "default", direct ? ExitRoute.Direct : ExitRoute.Block, "interrupt_exist_connections", true);
        }

        /// <summary>
        /// Построить многопрофильный туннель. До восстановления счётчиков и проверки связи все серверы закрыты.
        /// </summary>
        /// <param name="servers">Только используемые профили, включая явный резерв.</param>
        /// <param name="routes">Проверенные назначения вместе с обязательным общим маршрутом.</param>
        /// <param name="ports">Параметры локального управления этого запуска.</param>
        /// <param name="adapterName">Имя интерфейса этого сеанса.</param>
        /// <returns>Конфигурация ядра в UTF-8 с реквизитами текущей сессии.</returns>
        public static byte[] Managed(IReadOnlyDictionary<string, ServerSpec> servers, IReadOnlyList<ExitRoute> routes,
            EnginePorts ports, string adapterName = Adapter)
        {
            var rest = routes.Single(route => route.Id == ExitRoute.Default);
            if (routes.Select(route => route.Id).Distinct().Count() != routes.Count ||
                routes.SelectMany(route => route.Servers).Any(id => !servers.ContainsKey(id)))
                throw new InvalidDataException("Exit references");

            var outbounds = ManagedOutbounds(servers, routes);
            var rules = new List<JsonObject>();
            var targets = servers.Keys.Select(ExitRoute.SelectionTag).ToList();
            if (routes.Any(route => route.AllowDirect))
                targets.Add(ExitRoute.Direct);
            else if (servers.Count != 0)
                targets.Add(OriginProbe);
            var probe = ProbeInput(ports, targets, rules);
            rules.Add(DnsRule());
            rules.Add(Obj("network", "icmp", "action", "reject"));

            foreach (var route in routes.Where(route => route.AlwaysDirect))
                AddManagedApps(rules, route, servers);
            var dns = AddDomainRules(rules, servers, routes, rest);
            foreach (var route in routes.Where(route => !route.AlwaysDirect))
                AddManagedApps(rules, route, servers);
            AddUnknownProcessRules(rules, routes, servers);
            if (TcpOnly(rest, servers))
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));

            var tunnel = TunInbound(adapterName);
            return Encode(Obj("log", Obj("level", "info", "timestamp", false),
                "inbounds", probe == null ? new[] { tunnel } : new[] { tunnel, probe },
                "outbounds", outbounds, "services", new[] { ports.Service() },
                "dns", dns,
                "route", Obj("auto_detect_interface", true, "rules", rules.ToArray(), "final", rest.Tag)));
        }

        /// <summary>
        /// Связать селекторы групп с общим ограничителем каждого используемого профиля.
        /// </summary>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        /// <param name="routes">Маршруты с разрешёнными серверами и условиями.</param>
        /// <returns>Выходы ядра, включая прямое соединение и остановку.</returns>
        static JsonObject[] ManagedOutbounds(IReadOnlyDictionary<string, ServerSpec> servers, IReadOnlyList<ExitRoute> routes)
        {
            var outbounds = new List<JsonObject>
            {
                Obj("type", "block", "tag", ExitRoute.Block),
                Obj("type", "direct", "tag", ExitRoute.Direct, "domain_resolver", "bootstrap")
            };
            foreach (var item in servers)
            {
                string key = ExitRoute.ProfileToken(item.Key);
                string outbound = ExitRoute.OutboundPrefix + key;
                outbounds.Add(item.Value.Outbound(outbound));
                outbounds.Add(Selector(ExitRoute.SelectionTag(key), new[] { outbound }));
            }
            foreach (var route in routes)
            {
                var allowed = route.Servers.Select(ExitRoute.SelectionTag).ToList();
                if (route.AllowDirect)
                    allowed.Add(ExitRoute.Direct);
                outbounds.Add(Selector(route.Tag, allowed, route.DirectOnly));
            }
            return outbounds.ToArray();
        }

        /// <summary>
        /// Объединить домены одного маршрута только на общей глубине, сохранив приоритет поддоменов.
        /// </summary>
        /// <param name="routes">Маршруты с разрешёнными серверами и условиями.</param>
        /// <returns>Группы от самых точных условий к общим.</returns>
        static IEnumerable<(ExitRoute Route, string Field, string[] Names)> DomainGroups(IEnumerable<ExitRoute> routes)
        {
            foreach (var route in routes.Where(item => item.Full.Length > 0))
                yield return (route, "domain", route.Full);
            var entries = routes.SelectMany(route => route.Domains.Select(name => (Route: route, Name: name)));
            var levels = entries.GroupBy(entry => entry.Name.Count(symbol => symbol == '.'));
            foreach (var level in levels.OrderByDescending(level => level.Key))
            {
                foreach (var group in level.GroupBy(entry => entry.Route))
                    yield return (group.Key, "domain_suffix", group.Select(entry => entry.Name).ToArray());
            }
        }

        /// <summary>
        /// Применить одинаковый приоритет доменов к DNS, известным адресам и соединениям после распознавания.
        /// </summary>
        /// <param name="rules">Список правил в порядке применения ядром.</param>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        /// <param name="routes">Маршруты с разрешёнными серверами и условиями.</param>
        /// <param name="rest">Общий маршрут для остальных соединений.</param>
        /// <returns>Настройки DNS для маршрутов и общего выхода.</returns>
        static JsonObject AddDomainRules(List<JsonObject> rules, IReadOnlyDictionary<string, ServerSpec> servers,
            IReadOnlyList<ExitRoute> routes, ExitRoute rest)
        {
            var groups = DomainGroups(routes).ToArray();
            var names = routes.SelectMany(route => route.Domains).ToArray();
            var full = routes.SelectMany(route => route.Full).ToArray();
            var dnsServers = new List<JsonObject> { ResolverFor("bootstrap"), ResolverFor("remote", rest.Tag), FakeIp() };
            foreach (var route in routes.Where(route => route.Domains.Length + route.Full.Length > 0))
                dnsServers.Add(ResolverFor("dns-" + route.Id, route.Tag));

            var dnsRules = InitialDnsRules(names, full, routes.Any(route => route.Applications.Length > 0), rest);
            if (groups.Length > 0)
            {
                var domains = new List<JsonObject>();
                foreach (var group in groups)
                {
                    dnsRules.Add(Obj(group.Field, group.Names, "action", "route", "server", "dns-" + group.Route.Id));
                    AddManagedRule(domains, group.Field, group.Names, group.Route, servers);
                }
                rules.AddRange(domains);
                AddSniffRules(rules);
                var protectedNames = groups.Where(group => !group.Route.AllowDirect).SelectMany(group => group.Names);
                foreach (var name in protectedNames)
                    rules.Add(RestoreName(name));
                rules.AddRange(domains);
            }

            return Obj("servers", dnsServers.ToArray(), "rules", dnsRules.ToArray(), "final", "remote");
        }

        /// <summary>
        /// Определить, где нужен временный адрес до появления сведений о приложении.
        /// </summary>
        /// <param name="names">Все явно заданные домены в порядке приоритета.</param>
        /// <param name="full">Только точные хосты для FakeIP.</param>
        /// <param name="hasApplications">Есть условия, зависящие от процесса.</param>
        /// <param name="rest">Общий маршрут для остальных соединений.</param>
        /// <returns>Начальные правила DNS перед добавлением индивидуальных выходов.</returns>
        static List<JsonObject> InitialDnsRules(string[] names, string[] full, bool hasApplications, ExitRoute rest)
        {
            var dnsRules = new List<JsonObject>();
            if (full.Length > 0)
                dnsRules.Add(ListedNames(full, "domain"));
            if (names.Length > 0)
                dnsRules.Add(ListedNames(names));
            if (hasApplications)
            {
                // Системный DNS не знает будущего владельца сокета. Выбираем выход при подключении приложения.
                dnsRules.Add(Obj("inbound", "tun-in", "query_type", new[] { "A", "AAAA" },
                    "action", "route", "server", "listed", "rewrite_ttl", 1));
            }
            else if (!rest.AllowDirect)
                AddPublicAddressRules(dnsRules);
            return dnsRules;
        }

        /// <summary>
        /// Сохранить прежнее назначение неизвестного процесса или остановить его при неоднозначном выборе.
        /// </summary>
        /// <param name="rules">Список правил в порядке применения ядром.</param>
        /// <param name="routes">Маршруты с разрешёнными серверами и условиями.</param>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        static void AddUnknownProcessRules(List<JsonObject> rules, IReadOnlyList<ExitRoute> routes,
            IReadOnlyDictionary<string, ServerSpec> servers)
        {
            var legacy = routes.SingleOrDefault(route => route.LegacyFallback);
            if (legacy != null)
            {
                if (TcpOnly(legacy, servers))
                    rules.Add(Obj("type", "logical", "mode", "and", "rules", new[]
                    {
                        Obj("process_path_regex", ".+", "invert", true), Obj("network", "udp")
                    }, "action", "reject", "no_drop", true));
                rules.Add(Obj("process_path_regex", ".+", "invert", true, "action", "route", "outbound", legacy.Tag));
            }
            else if (routes.Any(route => route.Applications.Length != 0 && !route.DirectOnly))
                rules.Add(Obj("process_path_regex", ".+", "invert", true, "action", "reject", "no_drop", true));
        }

        /// <summary>
        /// Закрыть UDP для HTTP CONNECT. Смешанный выбор проверяется по конечному выходу ядром.
        /// </summary>
        /// <param name="route">Скомпилированный маршрут.</param>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        /// <returns>Истина, когда ни один из выходов не поддерживает UDP.</returns>
        static bool TcpOnly(ExitRoute route, IReadOnlyDictionary<string, ServerSpec> servers) =>
            !route.AllowDirect && route.Servers.All(id => servers[id].IsProxy);

        /// <summary>
        /// Сопоставить имена исполняемых файлов с селектором маршрута.
        /// </summary>
        /// <param name="rules">Формируемые правила ядра.</param>
        /// <param name="route">Скомпилированный маршрут.</param>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        static void AddManagedApps(List<JsonObject> rules, ExitRoute route, IReadOnlyDictionary<string, ServerSpec> servers)
        {
            if (route.Applications.Length != 0)
                AddManagedRule(rules, "process_path_regex", route.Applications.Select(RouteEntry.ProcessPattern).ToArray(),
                    route, servers);
        }

        /// <summary>
        /// Добавить выбор выхода и при необходимости запретить UDP.
        /// </summary>
        /// <param name="rules">Формируемые правила ядра.</param>
        /// <param name="field">Имя условия выбора маршрута.</param>
        /// <param name="names">Список нормализованных значений для сопоставления.</param>
        /// <param name="route">Скомпилированный маршрут.</param>
        /// <param name="servers">Доступные подключения с учётом разрешённого резерва.</param>
        static void AddManagedRule(List<JsonObject> rules, string field, string[] names, ExitRoute route,
            IReadOnlyDictionary<string, ServerSpec> servers)
        {
            if (TcpOnly(route, servers))
                rules.Add(Obj(field, names, "network", "udp", "action", "reject", "no_drop", true));
            rules.Add(Obj(field, names, "action", "route", "outbound", route.Tag));
        }

        /// <summary>
        /// Разрешить проверки каждого выхода только на узлах проверки IP и региона.
        /// </summary>
        /// <param name="ports">Порты и временные ключи текущего запуска.</param>
        /// <param name="targets">Идентификаторы выходов для измерений.</param>
        /// <param name="rules">Формируемые правила ядра.</param>
        /// <returns>Параметры локального входа либо отсутствие доступных выходов.</returns>
        static JsonObject ProbeInput(EnginePorts ports, IEnumerable<string> targets, List<JsonObject> rules)
        {
            var users = new List<JsonObject>();
            foreach (var target in targets)
            {
                users.Add(Obj("username", target, "password", ports.ProbeSecret));
                if (target == OriginProbe)
                {
                    rules.Add(Obj("inbound", "probe", "auth_user", target, "port", 443,
                        "domain", TraceHost, "action", "route", "outbound", ExitRoute.Direct,
                        "override_address", Resolver));
                    continue;
                }
                rules.Add(Obj("inbound", "probe", "auth_user", target, "port", 443,
                    "domain", new[] { TraceHost, "get.geojs.io" }, "action", "route", "outbound", target));
                if (target == ExitRoute.Direct)
                {
                    users.Add(Obj("username", DirectProbeRetry, "password", ports.ProbeSecret));
                    rules.Add(Obj("inbound", "probe", "auth_user", DirectProbeRetry, "port", 443,
                        "domain", TraceHost, "action", "route", "outbound", ExitRoute.Direct,
                        "override_address", Resolver));
                }
            }
            if (users.Count == 0)
                return null;
            rules.Add(Obj("inbound", "probe", "action", "reject", "no_drop", true));
            return Obj("type", "http", "tag", "probe", "listen", "127.0.0.1",
                "listen_port", ports.Probe, "users", users.ToArray());
        }
    }
}
