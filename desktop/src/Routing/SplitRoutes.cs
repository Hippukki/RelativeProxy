using System.Collections.Generic;
using System.Linq;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        const string ProxyOutbound = "upstream";
        const string DirectOutbound = "direct";

        static void ConfigureSplit(JsonObject config, JsonObject upstream, JsonObject resolver, TrafficPlan plan)
        {
            var domains = plan.Items.Where(rule => !rule.App).OrderByDescending(rule => rule.Depth).ToArray();
            var apps = plan.Items.Where(rule => rule.App).ToArray();
            var rules = new List<JsonObject>();

            bool allAppsProxied = plan.DefaultProxy && apps.All(app => app.Proxy);
            config["dns"] = BuildDns(resolver, domains, allAppsProxied);
            AddSystemRules(rules);
            if (domains.Length > 0)
            {
                // Known DNS names resolve immediately. Cached IPs get a second pass after sniffing.
                AddDomainRules(rules, domains);
                AddSniffRules(rules);
                RestoreConfiguredTlsNames(rules, domains);
                AddDomainRules(rules, domains);
            }
            AddApplicationRules(rules, apps);

            bool fallbackProxy = plan.DefaultProxy || apps.Any(app => app.Proxy);
            if (!plan.DefaultProxy && fallbackProxy)
            {
                // A failed PID lookup is not permission to bypass a protected application.
                rules.Add(Obj("process_path_regex", ".+", "action", "route", "outbound", DirectOutbound));
            }
            if (fallbackProxy)
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));

            var direct = Obj("type", "direct", "tag", DirectOutbound, "domain_resolver", "remote");
            config["outbounds"] = new[] { upstream, direct };
            config["route"] = Obj("auto_detect_interface", true, "rules", rules.ToArray(),
                "final", fallbackProxy ? ProxyOutbound : DirectOutbound);
        }

        static void AddSystemRules(List<JsonObject> rules)
        {
            // Diagnostics must test the actual proxy even in inclusion mode.
            rules.Add(Obj("network", new[] { "udp", "tcp" }, "port", 53, "action", "hijack-dns"));
            rules.Add(Obj("network", "icmp", "action", "reject"));
            rules.Add(Obj("network", "tcp", "ip_cidr", "1.1.1.1/32", "port", 443,
                "action", "route", "outbound", ProxyOutbound));
            rules.Add(Obj("process_path_regex", RouteEntry.ProcessPattern("relativeproxy.exe"),
                "action", "route", "outbound", ProxyOutbound));
        }

        static void AddRoute(List<JsonObject> rules, string field, string[] values, bool throughProxy)
        {
            if (throughProxy)
                rules.Add(Obj(field, values, "network", "udp", "action", "reject", "no_drop", true));

            rules.Add(Obj(field, values, "action", "route",
                "outbound", throughProxy ? ProxyOutbound : DirectOutbound));
        }

        static void AddDomainRules(List<JsonObject> rules, RouteEntry[] domains)
        {
            foreach (var level in domains.GroupBy(rule => rule.Depth))
            {
                foreach (var group in level.GroupBy(rule => rule.Proxy))
                    AddRoute(rules, "domain_suffix", group.Select(rule => rule.Name).ToArray(), group.Key);
            }
        }

        static void AddApplicationRules(List<JsonObject> rules, RouteEntry[] apps)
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

        static void RestoreConfiguredTlsNames(List<JsonObject> rules, RouteEntry[] domains)
        {
            // With a cached address, only an exact user-supplied proxy rule can
            // restore a TLS destination. Never substitute the parent suffix.
            foreach (string host in domains.Where(rule => rule.Proxy).Select(rule => rule.Name))
                rules.Add(Obj("network", "tcp", "port", 443, "protocol", "tls", "domain", host,
                    "action", "route-options", "override_address", host));
        }
    }
}
