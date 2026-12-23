using System;
using System.Collections.Generic;
using System.Linq;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        // A numeric CONNECT can be refused even when the corresponding host is accepted.
        // This list controls name retention only. It never selects an outbound.
        static readonly string[] PreserveNames = { "chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com" };
        static readonly string[] CachedTlsHosts =
        {
            "ws.chatgpt.com", "auth.openai.com", "auth0.openai.com",
            "chat.openai.com", "cdn.oaistatic.com", "files.oaiusercontent.com"
        };

        static JsonObject SplitRoutes(TrafficPlan plan)
        {
            var rules = new List<JsonObject>();
            AddSystemRules(rules);
            if (plan.UseDomainRules)
            {
                // Known DNS names resolve immediately. Cached IPs get a second pass after sniffing.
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
                // A failed PID lookup is not permission to bypass a protected application.
                rules.Add(Obj("process_path_regex", ".+", "action", "route", "outbound", DirectOutbound));
            }
            if (fallbackProxy)
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));

            return Obj("auto_detect_interface", true, "rules", rules.ToArray(),
                "final", fallbackProxy ? ProxyOutbound : DirectOutbound);
        }

        static void AddSystemRules(List<JsonObject> rules)
        {
            // Diagnostics must test the actual proxy even in inclusion mode.
            rules.Add(DnsRule());
            rules.Add(Obj("network", "icmp", "action", "reject"));
            rules.Add(Obj("network", "tcp", "ip_cidr", Resolver + "/32", "port", 443,
                "action", "route", "outbound", ProxyOutbound));
            rules.Add(Obj("process_path_regex", RouteEntry.ProcessPattern("relativeproxy.exe"),
                "action", "route", "outbound", ProxyOutbound));
        }

        static JsonObject BuildDns(JsonObject resolver, TrafficPlan plan)
        {
            if (!plan.UseDomainRules)
                return Obj("servers", new[] { resolver }, "final", "remote");

            // Separate names even when they share a CDN IP. Leave unlisted names alone if an app can go direct.
            var synthetic = Obj("type", "fakeip", "tag", "listed",
                "inet4_range", "198.18.0.0/15", "inet6_range", "2001:2::/48");
            var names = plan.DomainsByPriority.Select(rule => rule.Name)
                .Concat(plan.AllAppsProxied ? PreserveNames : Array.Empty<string>())
                .Distinct().ToArray();
            var select = Obj("query_type", new[] { "A", "AAAA" }, "domain_suffix", names,
                "action", "route", "server", "listed", "rewrite_ttl", 1);

            return Obj("servers", new[] { resolver, synthetic }, "rules", new[] { select }, "final", "remote");
        }

        static void AddRoute(List<JsonObject> rules, string field, string[] values, bool throughProxy)
        {
            if (throughProxy)
                rules.Add(Obj(field, values, "network", "udp", "action", "reject", "no_drop", true));

            rules.Add(Obj(field, values, "action", "route",
                "outbound", throughProxy ? ProxyOutbound : DirectOutbound));
        }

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

        static void AddApplicationRules(List<JsonObject> rules, IEnumerable<RouteEntry> apps)
        {
            foreach (var group in apps.GroupBy(app => app.Proxy))
            {
                var patterns = group.Select(app => RouteEntry.ProcessPattern(app.Name)).ToArray();
                AddRoute(rules, "process_path_regex", patterns, group.Key);
            }
        }

        static void AddSniffRules(List<JsonObject> rules)
        {
            // Never replace an already known name with the outer TLS name.
            var unknown = Obj("domain_regex", ".+", "invert", true);
            rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "tcp"), unknown },
                "action", "sniff", "sniffer", new[] { "tls", "http" }, "timeout", "600ms"));
            rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "udp", "port", 443), unknown },
                "action", "sniff", "sniffer", new[] { "quic" }, "timeout", "600ms"));
        }

        static void RestoreTlsNames(List<JsonObject> rules, TrafficPlan plan)
        {
            // Sniffing alone leaves CONNECT pointed at a numeric address. Restore exact TLS hosts only.
            var compatibleHosts = PreserveNames.Concat(CachedTlsHosts)
                .Where(host => plan.Match(null, host)?.Proxy ?? plan.AllAppsProxied);
            var names = plan.DomainsByPriority.Where(rule => rule.Proxy).Select(rule => rule.Name).Concat(compatibleHosts);

            foreach (string host in names.Distinct())
                rules.Add(Obj("network", "tcp", "port", 443, "protocol", "tls", "domain", host,
                    "action", "route-options", "override_address", host));
        }
    }
}
