using System.Collections.Generic;
using System.Linq;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        static JsonObject BuildDns(JsonObject resolver, RouteEntry[] domains, bool allAppsProxied)
        {
            var rules = new List<JsonObject>();
            if (domains.Length > 0)
            {
                // Explicit domain rules must also work when an application can go direct.
                var names = domains.Select(rule => rule.Name).ToArray();
                rules.Add(Obj("query_type", new[] { "A", "AAAA" }, "domain_suffix", names,
                    "action", "route", "server", "listed", "rewrite_ttl", 1));
            }

            // DNS cannot tell which application will use an answer. Don't synthesize
            // unlisted destinations if the application could select a direct route.
            if (allAppsProxied)
                AddPublicAddressRules(rules);

            if (rules.Count == 0)
                return Obj("servers", new[] { resolver }, "final", "remote");

            var synthetic = Obj("type", "fakeip", "tag", "listed",
                "inet4_range", "198.18.0.0/15", "inet6_range", "2001:2::/48");
            return Obj("servers", new[] { resolver, synthetic }, "rules", rules.ToArray(), "final", "remote");
        }

        static void AddPublicAddressRules(List<JsonObject> rules)
        {
            // Ask the configured resolver first. Proxy CONNECT can then carry the
            // original hostname without guessing it from an address shared by a CDN.
            string[] addressTypes = { "A", "AAAA" };
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes,
                "action", "evaluate", "server", "remote"));

            // Keep private answers, NODATA and NXDOMAIN. Never invent IPv6 support.
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "ip_is_private", true, "action", "respond"));
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "ip_accept_any", true, "action", "route", "server", "listed", "rewrite_ttl", 1));
            rules.Add(Obj("inbound", "tun-in", "query_type", addressTypes, "match_response", true,
                "action", "respond"));
        }
    }
}
