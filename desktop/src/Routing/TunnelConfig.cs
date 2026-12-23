using System.IO;
using System.Net;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        public const string Adapter = "RelativeProxy";
        public const string V4 = "172.30.217.1", V6 = "fd8a:f279:64be::1", Dns = "172.30.217.2";
        public const string Resolver = "1.1.1.1", ResolverName = "cloudflare-dns.com";
        const string ProxyOutbound = "upstream";
        const string DirectOutbound = "direct";

        public static byte[] Build(Profile profile, IPAddress proxyAddress, TrafficPlan plan = null)
        {
            if (!Profile.Allowed(proxyAddress))
                throw new InvalidDataException("Proxy address");
            plan = plan ?? TrafficPlan.All;
            var inbound = Obj("type", "tun", "tag", "tun-in", "interface_name", Adapter, "mtu", 1400,
                "address", new[] { V4 + "/30", V6 + "/126" }, "stack", "gvisor", "auto_route", true,
                "strict_route", true, "dns_mode", "hijack");
            var upstream = Obj("type", "http", "tag", ProxyOutbound, "server", proxyAddress.ToString(), "server_port", profile.Port,
                "username", profile.User, "password", profile.Password, "connect_timeout", "12s");
            if (profile.Scheme == "https")
                upstream.Add("tls", Obj("enabled", true, "server_name", profile.Host));
            var resolver = Obj("type", "https", "tag", "remote", "server", Resolver, "server_port", 443,
                "path", "/dns-query", "tls", Obj("enabled", true, "server_name", ResolverName), "detour", ProxyOutbound);

            var outbounds = plan.Split
                ? new[] { upstream, Obj("type", "direct", "tag", DirectOutbound, "domain_resolver", "remote") }
                : new[] { upstream };
            return JsonData.Encode(Obj("log", Obj("level", "warn", "timestamp", false),
                "inbounds", new[] { inbound }, "outbounds", outbounds,
                "dns", BuildDns(resolver, plan), "route", plan.Split ? SplitRoutes(plan) : FullRoutes()));
        }

        static JsonObject DnsRule() =>
            Obj("network", new[] { "udp", "tcp" }, "port", 53, "action", "hijack-dns");

        static JsonObject FullRoutes()
        {
            var rules = new[]
            {
                DnsRule(),
                Obj("network", new[] { "udp", "icmp" }, "action", "reject", "method", "default")
            };
            return Obj("auto_detect_interface", true, "rules", rules, "final", ProxyOutbound);
        }
    }
}
