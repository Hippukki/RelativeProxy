using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace RelativeProxy
{
    internal sealed class RouteEntry
    {
        public readonly bool App, Proxy;
        public readonly string Name;
        public RouteEntry(bool app, bool proxy, string text)
        {
            App = app;
            Proxy = proxy;
            Name = app ? AppName(text) : Domain(text);
        }
        public string Key
        {
            get
            {
                return (App ? "app/" : "web/") + Name;
            }
        }
        public int Depth
        {
            get
            {
                return App ? 0 : Name.Count(c => c == '.') + 1;
            }
        }
        public RouteEntry Move()
        {
            return new RouteEntry(App, !Proxy, Name);
        }
        public static string AppName(string value)
        {
            string s = (value ?? "").Trim().ToLowerInvariant();
            if (s.Length < 5 || s.Length > 255 || !s.EndsWith(".exe", StringComparison.Ordinal) ||
               s.StartsWith(".") || s.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0 ||
               s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw new DisplayError("Выберите программу или введите имя файла, например chrome.exe.");
            if (s == "relativeproxy.exe" || s == "sing-box.exe" || s == "relativeproxy.regionhost.exe")
                throw new DisplayError("Сетевые процессы клиента зарезервированы для работы туннеля.");
            return s;
        }
        public static string Domain(string value)
        {
            var s = (value ?? "").Trim();
            if (s.Length > 2048 || s.Any(char.IsControl))
                throw BadDomain();
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(s, UriKind.Absolute, out var url) || url.UserInfo.Length != 0 || url.HostNameType != UriHostNameType.Dns)
                    throw BadDomain();
                s = url.Host;
            }
            if (s.StartsWith("*.", StringComparison.Ordinal))
                s = s.Substring(2);
            if (s.EndsWith(".", StringComparison.Ordinal))
                s = s.Substring(0, s.Length - 1);
            if (s.Length == 0 || s.Length > 253 || s.Any(c => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw BadDomain();
            try
            {
                s = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(s).ToLowerInvariant();
            }
            catch (ArgumentException) { throw BadDomain(); }
            var labels = s.Split('.');
            if (s.Length > 253 || labels.Length < 2 || labels.Last().All(char.IsDigit) || IPAddress.TryParse(s, out _) ||
                s.EndsWith(".localhost", StringComparison.Ordinal) ||
                labels.Any(part => part.Length < 1 || part.Length > 63 || part.StartsWith("-") || part.EndsWith("-") ||
                    part.Any(c => !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-')))
                throw BadDomain();
            return s;
        }
        static DisplayError BadDomain()
        {
            return new DisplayError("Введите домен или ссылку, например example.org. IP-адреса и маски внутри имени не поддерживаются.");
        }
        // Go RE2, literal basename only. No user-supplied regular expressions.
        public static string ProcessPattern(string name)
        {
            var b = new StringBuilder(@"(?i)(?:^|[\\/])");
            foreach (char c in name)
            {
                if (@"\.+*?()|[]{}^$".IndexOf(c) >= 0)
                    b.Append('\\');
                b.Append(c);
            }
            return b.Append('$').ToString();
        }
    }

    internal sealed class TrafficPlan
    {
        public const int Limit = 128, MaxBytes = 65536;
        public static readonly TrafficPlan All = new TrafficPlan(true, new RouteEntry[0]);
        public readonly bool DefaultProxy;
        public readonly IReadOnlyList<RouteEntry> Items;
        public bool Split
        {
            get
            {
                return !DefaultProxy || Items.Any(x => !x.Proxy);
            }
        }
        public string Label
        {
            get
            {
                return !Split ? "Всё через прокси" : DefaultProxy ? "С исключениями" : "Только выбранные";
            }
        }
        public TrafficPlan(bool useProxy, IEnumerable<RouteEntry> items)
        {
            var entries = items.ToArray();
            if (entries.Length > Limit)
                throw new DisplayError("Для обоих списков действует общий лимит в 128 правил.");
            if (entries.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Length)
                throw new DisplayError("Для этого сайта или приложения уже есть правило. Перенесите его в нужный список.");
            if (!useProxy && !entries.Any(x => x.Proxy))
                throw new DisplayError("Добавьте хотя бы один сайт или приложение в список «Через прокси».");
            Items = Array.AsReadOnly(entries);
            DefaultProxy = useProxy;
        }
        public RouteEntry Match(string app, string domain)
        {
            if (!string.IsNullOrEmpty(domain))
            {
                var match = Items.Where(x => !x.App && (domain.Equals(x.Name, StringComparison.OrdinalIgnoreCase) ||
                    domain.EndsWith("." + x.Name, StringComparison.OrdinalIgnoreCase))).OrderByDescending(x => x.Depth).FirstOrDefault();
                if (match != null)
                    return match;
            }
            return Items.FirstOrDefault(x => x.App && x.Name.Equals(app, StringComparison.OrdinalIgnoreCase));
        }
        public bool BrowserDefault
        {
            get
            {
                return Match("chrome.exe", null)?.Proxy ?? DefaultProxy;
            }
        }
        public bool BrowserUsed
        {
            get
            {
                return BrowserDefault || Items.Any(x => !x.App && x.Proxy);
            }
        }
        public string BrowserMessage(string json)
        {
            if (!Split || !Items.Any(x => !x.App))
                return BrowserUsed ? json : BrowserOff;
            if (!BrowserUsed)
                return BrowserOff;
            // Domain() allows only ASCII DNS tokens. Never publish paths, executable names or credentials.
            var domains = Items.Where(x => !x.App).Select(x => "\"" + (x.Proxy ? "+" : "-") + x.Name + "\"");
            return json.Replace("\"state\":\"ready\"", "\"state\":\"scoped\",\"defaultProxy\":" +
                (BrowserDefault ? "true" : "false") + ",\"domains\":[" + string.Join(",", domains) + "]");
        }
        public const string BrowserOff = "{\"state\":\"direct\"}";
        public byte[] Encode()
        {
            using (var buffer = new MemoryStream())
            using (var w = new BinaryWriter(buffer, Encoding.UTF8))
            {
                w.Write((byte)1);
                w.Write((byte)(DefaultProxy ? 1 : 0));
                w.Write(Items.Count);
                foreach (var e in Items)
                {
                    w.Write((byte)((e.App ? 2 : 0) | (e.Proxy ? 1 : 0)));
                    w.Write(e.Name);
                }
                if (buffer.Length > MaxBytes)
                    throw new DisplayError("Слишком длинные списки. Сократите имена программ или число правил.");
                return buffer.ToArray();
            }
        }
        public static TrafficPlan Decode(byte[] data)
        {
            if (data == null || data.Length > MaxBytes)
                throw new InvalidDataException();
            using (var buffer = new MemoryStream(data, false))
            using (var r = new BinaryReader(buffer, new UTF8Encoding(false, true)))
            {
                if (r.ReadByte() != 1)
                    throw new InvalidDataException();
                int mode = r.ReadByte(), count = r.ReadInt32();
                if (mode > 1 || count < 0 || count > Limit)
                    throw new InvalidDataException();
                var entries = new List<RouteEntry>();
                for (int i = 0; i < count; i++)
                {
                    int flags = r.ReadByte();
                    if (flags > 3)
                        throw new InvalidDataException();
                    var raw = r.ReadString();
                    var item = new RouteEntry((flags & 2) != 0, (flags & 1) != 0, raw);
                    if (raw != item.Name)
                        throw new InvalidDataException();
                    entries.Add(item);
                }
                if (buffer.Position != buffer.Length)
                    throw new InvalidDataException();
                return new TrafficPlan(mode == 1, entries);
            }
        }
        public static TrafficPlan Sample()
        {
            return new TrafficPlan(false, new[]{
                new RouteEntry(true,true,"chrome.exe"),new RouteEntry(true,false,"player.exe"),
                new RouteEntry(false,true,"example.test"),new RouteEntry(false,false,"files.example.test"),
                new RouteEntry(false,true,"secure.files.example.test"),new RouteEntry(false,false,"local.test")
            });
        }
    }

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
