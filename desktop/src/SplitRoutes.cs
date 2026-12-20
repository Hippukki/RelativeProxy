using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        // A numeric CONNECT can be refused even when the corresponding host is accepted.
        // This list controls name retention only. It never selects an outbound.
        static readonly string[] PreserveNames = { "chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com" };
        static readonly string[] CachedTlsHosts ={"ws.chatgpt.com","auth.openai.com","auth0.openai.com",
            "chat.openai.com","cdn.oaistatic.com","files.oaiusercontent.com"};

        static void ConfigureSplit(Dictionary<string, object> config, Dictionary<string, object> upstream,
            Dictionary<string, object> resolver, TrafficPlan plan)
        {
            var rules = new List<Dictionary<string, object>>();
            var domains = plan.Items.Where(x => !x.App).OrderByDescending(x => x.Depth).ToArray();
            var apps = plan.Items.Where(x => x.App).ToArray();
            const string proxy = "upstream", direct = "direct";
            // DNS and Desktop diagnostics must keep testing the actual proxy even in inclusion mode.
            rules.Add(Obj("network", new[] { "udp", "tcp" }, "port", 53, "action", "hijack-dns"));
            rules.Add(Obj("network", "icmp", "action", "reject"));
            rules.Add(Obj("network", "tcp", "ip_cidr", "1.1.1.1/32", "port", 443, "action", "route", "outbound", proxy));
            rules.Add(Obj("process_path_regex", RouteEntry.ProcessPattern("relativeproxy.exe"), "action", "route", "outbound", proxy));
            Action<string, string[], bool> add = (field, values, through) =>
            {
                if (values.Length == 0)
                    return;
                if (through)
                    rules.Add(Obj(field, values, "network", "udp", "action", "reject", "no_drop", true));
                rules.Add(Obj(field, values, "action", "route", "outbound", through ? proxy : direct));
            };
            if (domains.Length > 0)
            {
                // Keep a per-name address instead of reverse-mapping a shared CDN IP.
                // Do not change resolution of unlisted sites if a program could go direct.
                bool byDefault = plan.DefaultProxy && apps.All(x => x.Proxy);
                var synthetic = Obj("type", "fakeip", "tag", "listed", "inet4_range", "198.18.0.0/15", "inet6_range", "2001:2::/48");
                var names = domains.Select(x => x.Name).Concat(byDefault ? PreserveNames : Array.Empty<string>()).Distinct().ToArray();
                var select = Obj("query_type", new[] { "A", "AAAA" }, "domain_suffix", names, "action", "route", "server", "listed", "rewrite_ttl", 1);
                config["dns"] = Obj("servers", new[] { resolver, synthetic }, "rules", new[] { select }, "final", "remote");
                Action domainRoutes = () =>
                {
                    foreach (var level in domains.GroupBy(x => x.Depth))
                        foreach (var group in level.GroupBy(x => x.Proxy))
                            add("domain_suffix", group.Select(x => x.Name).ToArray(), group.Key);
                };
                domainRoutes();
                // Only an unknown IP needs sniffing. Do not replace a known name with the
                // outer TLS name or hold up rejection of unsupported UDP on the HTTP route.
                var unknown = Obj("domain_regex", ".+", "invert", true);
                rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "tcp"), unknown },
                    "action", "sniff", "sniffer", new[] { "tls", "http" }, "timeout", "600ms"));
                rules.Add(Obj("type", "logical", "mode", "and", "rules", new[] { Obj("network", "udp", "port", 443), unknown },
                    "action", "sniff", "sniffer", new[] { "quic" }, "timeout", "600ms"));
                // With a cached address/private resolver sniff sets Domain but CONNECT still
                // uses the numeric destination. Only restore an exact TLS host, never its
                // parent suffix. Leave outbound selection to the normal rules below.
                var tlsNames = domains.Where(x => x.Proxy).Select(x => x.Name)
                    .Concat(PreserveNames.Concat(CachedTlsHosts).Where(host => plan.Match(null, host)?.Proxy ?? byDefault));
                foreach (string host in tlsNames.Distinct())
                    rules.Add(Obj("network", "tcp", "port", 443, "protocol", "tls", "domain", host,
                        "action", "route-options", "override_address", host));
                domainRoutes();
            }
            foreach (var group in apps.GroupBy(x => x.Proxy))
                add("process_path_regex", group.Select(x => RouteEntry.ProcessPattern(x.Name)).ToArray(), group.Key);
            if (!plan.DefaultProxy && apps.Any(x => x.Proxy))
            {
                // A failed PID lookup is not permission to bypass a protected application.
                rules.Add(Obj("process_path_regex", ".+", "action", "route", "outbound", direct));
            }
            bool fallbackProxy = plan.DefaultProxy || apps.Any(x => x.Proxy);
            if (fallbackProxy)
                rules.Add(Obj("network", "udp", "action", "reject", "no_drop", true));
            config["outbounds"] = new[] { upstream, Obj("type", "direct", "tag", direct, "domain_resolver", "remote") };
            config["route"] = Obj("auto_detect_interface", true, "rules", rules.ToArray(), "final", fallbackProxy ? proxy : direct);
        }
    }
}
