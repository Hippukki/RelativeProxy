using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    // Temporary diagnostics. Keep only parsed metadata, never raw sing-box output.
    // The worker is elevated. The normal desktop process owns all log files.
    internal sealed class NetworkTrace
    {
        const int Capacity = 4096;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex Header = new Regex(
            @"^(?<level>DEBUG|INFO|WARN|ERROR|FATAL|PANIC)\[[^\]]{0,32}\] (?:\[(?<id>[0-9]{1,10}) (?<age>[0-9a-z.µ]{1,20})\] )?(?<body>.*)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Host = new Regex(
            @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex HttpStatus = new Regex(@"\bunexpected status: ([1-5][0-9]{2})(?: |$)");
        static readonly Regex RuleIndex = new Regex(@"^router: (?:pre-)?match\[([0-9]{1,6})\]");
        static readonly Regex Record = new Regex(
            @"\A[0-9-]{10} [0-9:.]{12}Z (?:ERROR|WARN|FATAL|PANIC|DEBUG|INFO) " +
            @"event=(?:RouteRejected|DnsNameError|DnsServerFailure|DnsRefused|DnsFailure|HttpStatus|Timeout|Reset|" +
            @"Refused|Unreachable|Certificate|Closed|MissingDnsMapping|Failed|EngineMessage|Overflow|TraceError)" +
            @"(?: count=[0-9]{1,10})?(?: code=[0-9]{3})?(?: id=[0-9]{1,10})?(?: age=[0-9a-z.]{1,20})?" +
            @"(?: component=(?:dns|router|connection|inbound|outbound|engine))?(?: app=(?:chrome|edge|firefox|other))?" +
            @"(?: network=(?:tcp|udp))?(?: protocol=(?:http|tls|quic|dns))?(?: query=(?:A|AAAA|HTTPS|SVCB|PTR))?" +
            @"(?: route=(?:proxy|direct|reject))?" +
            @"(?: rule=[0-9]{1,6})?(?: domain=[a-z0-9.-]{1,253})?(?: source=(?:dns|sniff))?" +
            @"(?: inbound=[a-z0-9.\[\]:-]{1,263})?(?: target=[a-z0-9.\[\]:-]{1,263})?\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        sealed class Flow
        {
            public string Protocol, Network, Inbound, Target, Domain, Source, Route, Application, Rule, Query;
        }

        // Connection IDs, never IPs, associate a sniffed name with a later failure.
        readonly Dictionary<uint, Flow> flows = new Dictionary<uint, Flow>();
        readonly Queue<uint> order = new Queue<uint>();
        readonly Queue<string> pending = new Queue<string>();
        readonly object sync = new object();
        int dropped;

        Flow Context(string rawId)
        {
            if (!uint.TryParse(rawId, NumberStyles.None, Inv, out uint id))
                return new Flow();

            if (!flows.TryGetValue(id, out var flow))
            {
                if (order.Count == Capacity)
                    flows.Remove(order.Dequeue());
                order.Enqueue(id);
                flow = new Flow();
                flows.Add(id, flow);
            }
            return flow;
        }

        static string WordAfter(string text, string prefix)
        {
            int start = text.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += prefix.Length;
            int end = text.IndexOfAny(new[] { ' ', ',', '\t' }, start);
            return end < 0 ? text.Substring(start) : text.Substring(start, end - start);
        }

        static string Domain(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 254)
                return null;
            name = name.TrimEnd('.').ToLowerInvariant();
            return Host.IsMatch(name) ? name : null;
        }

        static string Endpoint(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 263)
                return null;
            int colon = value.LastIndexOf(':');
            if (colon < 1 || !ushort.TryParse(value.Substring(colon + 1), NumberStyles.None, Inv, out var port))
                return null;
            string host = value.Substring(0, colon);
            if (host.Contains("%"))
                return null;

            if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
                host = ip.GetAddressBytes().Length == 16 ? "[" + ip + "]" : ip.ToString();
            else
                host = Domain(host);

            return host == null ? null : host + ":" + port.ToString(Inv);
        }

        static string Browser(string text)
        {
            if (text.EndsWith(@"\chrome.exe", StringComparison.OrdinalIgnoreCase))
                return "chrome";
            if (text.EndsWith(@"\msedge.exe", StringComparison.OrdinalIgnoreCase))
                return "edge";
            if (text.EndsWith(@"\firefox.exe", StringComparison.OrdinalIgnoreCase))
                return "firefox";
            return "other";
        }

        static void Remember(Flow flow, string body)
        {
            if (body.StartsWith("inbound/", StringComparison.Ordinal))
            {
                if (body.Contains("connection to "))
                {
                    flow.Network = body.Contains("packet connection") ? "udp" : "tcp";
                    flow.Inbound = Endpoint(WordAfter(body, "connection to "));
                }
            }
            else if (body.StartsWith("router: found process path: ", StringComparison.Ordinal))
                flow.Application = Browser(body);
            else if (body.StartsWith("router: found fakeip domain: ", StringComparison.Ordinal))
            {
                flow.Domain = Domain(WordAfter(body, "domain: "));
                flow.Source = "dns";
            }
            else if (body.StartsWith("router: sniffed ", StringComparison.Ordinal))
            {
                string protocol = WordAfter(body, "protocol: ");
                if (protocol == "tls" || protocol == "http" || protocol == "quic" || protocol == "dns")
                    flow.Protocol = protocol;
                if (protocol == "quic")
                    flow.Network = "udp";
                string domain = Domain(WordAfter(body, "domain: "));
                if (domain != null)
                {
                    flow.Domain = domain;
                    flow.Source = "sniff";
                }
            }
            else if (body.StartsWith("router: ", StringComparison.Ordinal))
            {
                var rule = RuleIndex.Match(body);
                if (rule.Success)
                {
                    flow.Rule = rule.Groups[1].Value;
                    if (body.Contains("network=udp"))
                        flow.Network = "udp";
                    if (body.Contains("=> reject"))
                        flow.Route = "reject";
                    else if (body.Contains("=> route(direct)"))
                        flow.Route = "direct";
                    else if (body.Contains("=> route(upstream)"))
                        flow.Route = "proxy";
                }
            }
            else if (body.StartsWith("dns: ", StringComparison.Ordinal))
            {
                flow.Protocol = "dns";
                string name = WordAfter(body, "dns: exchange failed for ") ??
                    WordAfter(body, "dns: exchange ") ?? WordAfter(body, "dns: exchanged ");
                flow.Domain = Domain(name) ?? flow.Domain;
                string query = WordAfter(body, " IN ")?.TrimEnd(':');
                if (query == "A" || query == "AAAA" || query == "HTTPS" || query == "SVCB" || query == "PTR")
                    flow.Query = query;
            }

            if (body.StartsWith("outbound/", StringComparison.Ordinal) ||
                body.StartsWith("connection: open ", StringComparison.Ordinal))
            {
                if (body.Contains("outbound/http[upstream]"))
                    flow.Route = "proxy";
                else if (body.Contains("[direct]"))
                    flow.Route = "direct";
                flow.Target = Endpoint(WordAfter(body, "connection to ")) ?? flow.Target;
            }
        }

        static string Failure(string body, bool error, out string status)
        {
            status = null;
            if (body.StartsWith("router: ", StringComparison.Ordinal) && body.Contains("=> reject"))
                return "RouteRejected";
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
            {
                if (body.Contains(" NXDOMAIN "))
                    return "DnsNameError";
                if (body.Contains(" SERVFAIL "))
                    return "DnsServerFailure";
                if (body.Contains(" REFUSED "))
                    return "DnsRefused";
                if (error || body.Contains("exchange failed") || body.Contains("response rejected"))
                    return "DnsFailure";
            }
            if (!error && !body.StartsWith("connection: ", StringComparison.Ordinal) &&
                !body.StartsWith("inbound/", StringComparison.Ordinal))
                return null;
            if (!error && (body.Contains("connection closed:") || body.Contains("connection upload finished") ||
                body.Contains("connection download finished")))
                return null;

            var http = HttpStatus.Match(body);
            if (http.Success)
            {
                status = http.Groups[1].Value;
                return "HttpStatus";
            }
            string text = body.ToLowerInvariant();
            if (text.Contains("timeout") || text.Contains("deadline exceeded"))
                return "Timeout";
            if (text.Contains("connection reset") || text.Contains("forcibly closed"))
                return "Reset";
            if (text.Contains("refused"))
                return "Refused";
            if (text.Contains("unreachable") || text.Contains("no route"))
                return "Unreachable";
            if (text.Contains("x509:") || text.Contains("certificate"))
                return "Certificate";
            if (text.Contains("eof") || text.Contains("closed by"))
                return "Closed";
            if (text.Contains("missing fakeip"))
                return "MissingDnsMapping";
            if (text.Contains("failed"))
                return "Failed";
            return error ? "EngineMessage" : null;
        }

        static string Component(string body)
        {
            if (body.StartsWith("dns: ", StringComparison.Ordinal)) return "dns";
            if (body.StartsWith("router: ", StringComparison.Ordinal)) return "router";
            if (body.StartsWith("connection: ", StringComparison.Ordinal)) return "connection";
            if (body.StartsWith("inbound/", StringComparison.Ordinal)) return "inbound";
            if (body.StartsWith("outbound/", StringComparison.Ordinal)) return "outbound";
            return "engine";
        }

        public void Observe(string line)
        {
            try
            {
                ObserveLine(line);
            }
            catch (Exception)
            {
                // Parsing diagnostics must not terminate the engine's output readers.
                lock (sync)
                {
                    if (pending.Count < Capacity)
                        pending.Enqueue(Timestamp() + " WARN event=TraceError");
                    else
                        dropped++;
                }
            }
        }

        void ObserveLine(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;
            if (line.Length > 4096)
                line = line.Substring(0, 4096);
            var match = Header.Match(line);
            if (!match.Success)
                return;
            string id = match.Groups["id"].Value;
            string body = match.Groups["body"].Value;
            string level = match.Groups["level"].Value;
            lock (sync)
            {
                var flow = Context(id);
                Remember(flow, body);
                var reason = Failure(body, level != "DEBUG" && level != "INFO", out string status);
                if (reason == null)
                    return;

                if (pending.Count == Capacity)
                {
                    dropped++;
                    return;
                }
                var record = new StringBuilder(Timestamp()).Append(' ').Append(level);
                void Field(string name, string value)
                {
                    if (!string.IsNullOrEmpty(value))
                        record.Append(' ').Append(name).Append('=').Append(value);
                }
                Field("event", reason);
                Field("code", status);
                Field("id", id);
                Field("age", match.Groups["age"].Value.Replace("µ", "u"));
                Field("component", Component(body));
                Field("app", flow.Application);
                Field("network", flow.Network);
                Field("protocol", flow.Protocol);
                Field("query", flow.Query);
                Field("route", flow.Route);
                Field("rule", flow.Rule);
                Field("domain", flow.Domain);
                Field("source", flow.Source);
                Field("inbound", flow.Inbound);
                Field("target", flow.Target);
                pending.Enqueue(record.ToString());
            }
        }

        static string Timestamp() => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", Inv);

        public static bool IsRecord(string record) =>
            !string.IsNullOrEmpty(record) && record.Length <= 1200 && Record.IsMatch(record);

        public void Flush(Action<string, string> report)
        {
            if (report == null)
                return;
            string[] records;
            int lost;
            lock (sync)
            {
                if (pending.Count == 0 && dropped == 0)
                    return;
                records = pending.ToArray();
                pending.Clear();
                lost = dropped;
                dropped = 0;
            }
            foreach (string record in records)
                report("NET", record);
            if (lost != 0)
                report("NET", Timestamp() + " WARN event=Overflow count=" + lost.ToString(Inv));
        }
    }
}
