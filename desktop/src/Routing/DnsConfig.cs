// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <remarks>Политика DNS учитывает прямые исключения и возможность определить домен до подключения.</remarks>
    internal static partial class TunnelConfig
    {
        /// <summary>
        /// Подготовить настройки DNS для полного туннеля или раздельной маршрутизации.
        /// </summary>
        /// <param name="resolver">Удалённый DNS-сервер.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <returns>Раздел DNS с виртуальными адресами для нужных доменов.</returns>
        static JsonObject BuildDns(JsonObject resolver, TrafficPlan plan)
        {
            var rules = new List<JsonObject>();
            if (plan.UseDomainRules)
            {
                var names = plan.DomainsByPriority.Select(rule => rule.Name).ToArray();
                rules.Add(Obj("query_type", new[] { "A", "AAAA" }, "domain_suffix", names,
                    "action", "route", "server", "listed", "rewrite_ttl", 1));
            }

            // DNS не знает программу, которая использует ответ. Для прямого трафика сохраняем реальные адреса.
            if (plan.AllAppsProxied)
                AddPublicAddressRules(rules);

            if (rules.Count == 0)
                return Obj("servers", new[] { resolver }, "final", "remote");

            var synthetic = Obj("type", "fakeip", "tag", "listed",
                "inet4_range", "198.18.0.0/15", "inet6_range", "2001:2::/48");
            return Obj("servers", new[] { resolver, synthetic }, "rules", rules.ToArray(), "final", "remote");
        }

        /// <summary>
        /// Сохранить публичные имена для CONNECT после проверки ответа удалённого DNS.
        /// </summary>
        /// <param name="rules">Правила DNS в порядке применения.</param>
        static void AddPublicAddressRules(List<JsonObject> rules)
        {
            string[] addressTypes = { "A", "AAAA" };
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes,
                "action", "evaluate", "server", "remote"));

            // Для частных адресов, NODATA и NXDOMAIN возвращаем исходный ответ.
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "ip_is_private", true, "action", "respond"));
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "ip_accept_any", true, "action", "route", "server", "listed", "rewrite_ttl", 1));
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "action", "respond"));
        }
    }
}
