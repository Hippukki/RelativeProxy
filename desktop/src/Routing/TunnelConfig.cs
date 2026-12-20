using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        public const string Adapter = "RelativeProxy";
        public const string V4 = "172.30.217.1", V6 = "fd8a:f279:64be::1", Dns = "172.30.217.2";
        public const string Resolver = "1.1.1.1", ResolverName = "cloudflare-dns.com";
        static Dictionary<string, object> Obj(params object[] entries)
        {
            var obj = new Dictionary<string, object>();
            for (int i = 0; i < entries.Length; i += 2)
                obj.Add((string)entries[i], entries[i + 1]);
            return obj;
        }

        public static byte[] Build(Profile profile, IPAddress proxyAddress, TrafficPlan plan = null)
        {
            if (!Profile.Allowed(proxyAddress))
                throw new InvalidDataException("Proxy address");
            var inbound = Obj("type", "tun", "tag", "tun-in", "interface_name", Adapter, "mtu", 1400,
                "address", new[] { V4 + "/30", V6 + "/126" }, "stack", "gvisor", "auto_route", true,
                "strict_route", true, "dns_mode", "hijack");
            var upstream = Obj("type", "http", "tag", "upstream", "server", proxyAddress.ToString(), "server_port", profile.Port,
                "username", profile.User, "password", profile.Password, "connect_timeout", "12s");
            if (profile.Scheme == "https")
                upstream.Add("tls", Obj("enabled", true, "server_name", profile.Host));
            var resolver = Obj("type", "https", "tag", "remote", "server", Resolver, "server_port", 443,
                "path", "/dns-query", "tls", Obj("enabled", true, "server_name", ResolverName), "detour", "upstream");
            var rules = new[]
            {
                Obj("network", new[] { "udp", "tcp" }, "port", 53, "action", "hijack-dns"),
                Obj("network", new[] { "udp", "icmp" }, "action", "reject", "method", "default", "no_drop", true)
            };
            // Temporary diagnostics build: correlate route decisions with failures in memory.
            var config = Obj("log", Obj("level", "debug", "timestamp", false),
                "inbounds", new[] { inbound }, "outbounds", new[] { upstream },
                "route", Obj("auto_detect_interface", true, "rules", rules, "final", "upstream"));
            if (plan != null && plan.Split)
                ConfigureSplit(config, upstream, resolver, plan);
            else
                config["dns"] = BuildDns(resolver, Array.Empty<RouteEntry>(), allAppsProxied: true);
            return Encoding.UTF8.GetBytes(Json(config));
        }

        // Framework 4.8 serializes dictionaries stored in an object as arrays of pairs.
        // Write the fixed container shapes here and let the built-in serializer escape every string.
        static string Json(object value)
        {
            if (value is string)
            {
                using (var stream = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(string)).WriteObject(stream, value);
                    return Encoding.UTF8.GetString(stream.ToArray());
                }
            }
            if (value is bool)
                return (bool)value ? "true" : "false";
            if (value is int)
                return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (value is Dictionary<string, object> dict)
                return "{" + string.Join(",", dict.Select(kv => Json(kv.Key) + ":" + Json(kv.Value))) + "}";
            if (value is object[] array)
                return "[" + string.Join(",", array.Select(Json)) + "]";
            throw new InvalidDataException("Config type");
        }
    }
}
