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
        /// <returns>Конфигурация ядра в UTF-8 с реквизитами текущей сессии.</returns>
        public static byte[] Managed(IReadOnlyDictionary<string, ServerSpec> servers, IReadOnlyList<ExitRoute> routes,
            EnginePorts ports)
        {
            var rest = routes.Single(r => r.Id == ExitRoute.Default);
            if (routes.Select(r => r.Id).Distinct().Count() != routes.Count ||
                routes.SelectMany(r => r.Servers).Any(id => !servers.ContainsKey(id)))
                throw new InvalidDataException("Exit references");
            var outbounds = new List<JsonObject>
            {
                Obj("type", "block", "tag", ExitRoute.Block),
                Obj("type", "direct", "tag", ExitRoute.Direct, "domain_resolver", "bootstrap")
            };
            foreach (var item in servers)
            {
                string key = ExitRoute.Token(item.Key);
                outbounds.Add(item.Value.Outbound("out-" + key));
                outbounds.Add(Selector("cap-" + key, new[] { "out-" + key }));
            }
            foreach (var route in routes)
            {
                var allowed = route.Servers.Select(id => "cap-" + id).ToList();
                if (route.AllowDirect)
                    allowed.Add(ExitRoute.Direct);
                outbounds.Add(Selector(route.Tag, allowed, route.DirectOnly));
            }

            var rules = new List<JsonObject>();
            var probe = ProbeInput(ports, servers.Keys.Select(id => "cap-" + id)
                .Concat(routes.Any(r => r.AllowDirect) ? new[] { ExitRoute.Direct } : new string[0]), rules);
            rules.Add(DnsRule());
            rules.Add(Obj("network", "icmp", "action", "reject"));
            foreach (var r in routes.Where(r => r.AlwaysDirect))
                AddManagedApps(rules, r, servers);

            var groups = routes.SelectMany(r => r.Domains.Select(name => new { Name = name, Route = r }))
                .GroupBy(d => d.Name.Count(c => c == '.')).OrderByDescending(level => level.Key)
                .SelectMany(level => level.GroupBy(d => d.Route)
                    .Select(g => new { Route = g.Key, Names = g.Select(d => d.Name).ToArray() })).ToArray();
            var dnsServers = new List<JsonObject> { ResolverFor("bootstrap"), ResolverFor("remote", rest.Tag), FakeIp() };
            var dnsRules = new List<JsonObject>();
            var names = groups.SelectMany(g => g.Names).ToArray();
            if (names.Length > 0)
                dnsRules.Add(ListedNames(names));
            if (routes.Any(r => r.Applications.Length > 0))
            {
                // Системный DNS не знает будущего владельца сокета. Выбираем выход при подключении приложения.
                dnsRules.Add(Obj("inbound", "tun-in", "query_type", new[] { "A", "AAAA" },
                    "action", "route", "server", "listed", "rewrite_ttl", 1));
            }
            else if (!rest.AllowDirect)
                AddPublicAddressRules(dnsRules);

            foreach (var route in routes.Where(r => r.Domains.Length > 0))
                dnsServers.Add(ResolverFor("dns-" + route.Id, route.Tag));

            if (names.Length > 0)
            {
                var domains = new List<JsonObject>();
                foreach (var group in groups)
                {
                    dnsRules.Add(Obj("domain_suffix", group.Names, "action", "route", "server", "dns-" + group.Route.Id));
                    AddManagedRule(domains, "domain_suffix", group.Names, group.Route, servers);
                }
                rules.AddRange(domains);
                AddSniffRules(rules);
                foreach (var group in groups.Where(g => !g.Route.AllowDirect))
                    foreach (var name in group.Names)
                        rules.Add(RestoreName(name));
                rules.AddRange(domains);
            }

            foreach (var r in routes.Where(r => !r.AlwaysDirect))
                AddManagedApps(rules, r, servers);

            // В старых списках неизвестный процесс шёл через тот же прокси, что и защищённые программы.
            var legacy = routes.SingleOrDefault(r => r.LegacyFallback);
            if (legacy != null)
            {
                if (TcpOnly(legacy, servers))
                    rules.Add(Obj("type", "logical", "mode", "and", "rules", new[]
                    {
                        Obj("process_path_regex", ".+", "invert", true), Obj("network", "udp")
                    }, "action", "reject", "no_drop", true));
                rules.Add(Obj("process_path_regex", ".+", "invert", true, "action", "route", "outbound", legacy.Tag));
            }
            else if (routes.Any(r => r.Applications.Length != 0 && !r.DirectOnly))
                rules.Add(Obj("process_path_regex", ".+", "invert", true, "action", "reject", "no_drop", true));
            if (TcpOnly(rest, servers))
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));

            return Encode(Obj("log", Obj("level", "info", "timestamp", false),
                "inbounds", probe == null ? new[] { TunInbound() } : new[] { TunInbound(), probe },
                "outbounds", outbounds.ToArray(), "services", new[] { ports.Service() },
                "dns", Obj("servers", dnsServers.ToArray(), "rules", dnsRules.ToArray(), "final", "remote"),
                "route", Obj("auto_detect_interface", true, "rules", rules.ToArray(), "final", rest.Tag)));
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
                rules.Add(Obj("inbound", "probe", "auth_user", target, "port", 443,
                    "domain", new[] { "one.one.one.one", "get.geojs.io" }, "action", "route", "outbound", target));
            }
            if (users.Count == 0)
                return null;
            rules.Add(Obj("inbound", "probe", "action", "reject", "no_drop", true));
            return Obj("type", "http", "tag", "probe", "listen", "127.0.0.1",
                "listen_port", ports.Probe, "users", users.ToArray());
        }
    }
}
