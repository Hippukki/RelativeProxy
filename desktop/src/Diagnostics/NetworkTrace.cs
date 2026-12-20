using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    // Keep only parsed metadata, never raw sing-box output.
    // The worker is elevated. The normal desktop process owns all log files.
    internal sealed class NetworkTrace
    {
        const int Capacity = 4096;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex Header = new Regex(
            @"^(?<level>INFO|WARN|ERROR|FATAL|PANIC)\[[^\]]{0,32}\] (?:\[(?<id>[0-9]{1,10}) (?<age>[0-9a-z.µ]{1,20})\] )?(?<body>.*)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Host = new Regex(
            @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex HttpStatus = new Regex(@"\bunexpected status: ([1-5][0-9]{2})(?: |$)");
        static readonly Regex RuleIndex = new Regex(@"^router: (?:pre-)?match\[([0-9]{1,6})\]");
        static readonly Regex Record = new Regex(
            @"\A[0-9-]{10} [0-9:.]{12}Z (?:ERROR|WARNING|INFO) " +
            @"event=(?:RouteRejected|DnsNameError|DnsServerFailure|DnsRefused|DnsFailure|HttpStatus|Timeout|Reset|" +
            @"Refused|Unreachable|Certificate|Closed|MissingDnsMapping|Failed|EngineMessage|Overflow|TraceError|Aborted|BrokenPipe|Cancelled|TlsHandshake|Traffic)" +
            @"(?: proxyAttempts=[0-9]+ directAttempts=[0-9]+ openErrors=[0-9]+ streamErrors=[0-9]+ timeouts=[0-9]+ httpErrors=[0-9]+ affectedFlows=[0-9]+)?" +
            @"(?: count=[0-9]{1,10})?(?: code=[0-9]{3})?(?: id=[0-9]{1,10})?(?: age=[0-9a-z.]{1,20})?" +
            @"(?: phase=(?:open|upload|download|read|write|resolve|transfer|setup))?" +
            @"(?: component=(?:dns|router|connection|inbound|outbound|engine))?(?: app=(?:chrome|edge|firefox|other))?" +
            @"(?: network=(?:tcp|udp))?(?: protocol=(?:http|tls|quic|dns))?(?: query=(?:A|AAAA|HTTPS|SVCB|PTR))?" +
            @"(?: route=(?:proxy|direct|reject))?" +
            @"(?: rule=[0-9]{1,6})?(?: domain=[a-z0-9.-]{1,253})?(?: source=(?:dns|sniff))?" +
            @"(?: inbound=[a-z0-9.\[\]:-]{1,263})?(?: target=[a-z0-9.\[\]:-]{1,263})?\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        sealed class Flow
        {
            public string Protocol, Network, Inbound, Target, Domain, Source, Route, Application, Rule, Query;
            public bool HasIssue, HttpError, TimedOut, OpenError, StreamError;
        }

        // Connection IDs, never IPs, associate a sniffed name with a later failure.
        readonly Dictionary<uint, Flow> flows = new Dictionary<uint, Flow>();
        readonly Queue<uint> order = new Queue<uint>();
        readonly Queue<string> pending = new Queue<string>();
        readonly object sync = new object();
        int dropped;
        long proxyAttempts, directAttempts, openErrors, streamErrors, timeouts, httpErrors, affectedFlows;
        bool activity;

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

        void Remember(Flow flow, string body)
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
                if (body.StartsWith("outbound/", StringComparison.Ordinal) && body.Contains("outbound connection to "))
                {
                    if (flow.Route == "proxy")
                        proxyAttempts++;
                    if (flow.Route == "direct")
                        directAttempts++;
                    activity = true;
                }
            }
        }

        static string Failure(string body, bool error, out string status)
        {
            status = null;
            if (body.StartsWith("router: ", StringComparison.Ordinal) && body.Contains("=> reject"))
                return "RouteRejected";
            var http = HttpStatus.Match(body);
            if (error && http.Success)
            {
                status = http.Groups[1].Value;
                return "HttpStatus";
            }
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
            if (!error)
                return null;

            // Restrict keyword matching to the reported error. A domain can itself
            // contain words such as "timeout" or "certificate".
            int marker = body.IndexOf(" using outbound/", StringComparison.Ordinal);
            int separator = marker < 0 ? -1 : body.IndexOf(": ", marker, StringComparison.Ordinal);
            string text = (separator < 0 ? body : body.Substring(separator + 2)).ToLowerInvariant();
            if (text.Contains("context canceled") || text.Contains("operation was canceled"))
                return "Cancelled";
            if (text.Contains("aborted") || text.Contains("wsaeconnaborted") || text.Contains("прервано"))
                return "Aborted";
            if (text.Contains("broken pipe") || text.Contains("closed pipe"))
                return "BrokenPipe";
            if (text.Contains("timeout") || text.Contains("timed out") || text.Contains("deadline exceeded") ||
                text.Contains("did not properly respond") || text.Contains("period of time") ||
                text.Contains("время ожидания") || text.Contains("срок ожидания"))
                return "Timeout";
            if (text.Contains("connection reset") || text.Contains("forcibly closed") || text.Contains("принудительно разорван"))
                return "Reset";
            if (text.Contains("refused"))
                return "Refused";
            if (text.Contains("unreachable") || text.Contains("no route"))
                return "Unreachable";
            if (text.Contains("x509:") || text.Contains("certificate"))
                return "Certificate";
            if (text.Contains("eof") || text.Contains("closed by") || text.Contains("closed network connection"))
                return "Closed";
            if (text.Contains("tls handshake"))
                return "TlsHandshake";
            if (body.IndexOf("missing fakeip", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MissingDnsMapping";
            if (body.Contains("connection download closed:") || body.Contains("connection upload closed:"))
                return "Closed";
            if (text.Contains("failed"))
                return "Failed";
            return "EngineMessage";
        }

        static string Phase(string body)
        {
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
                return "resolve";
            if (body.Contains("open connection") || body.Contains("open packet connection"))
                return "open";
            if (body.Contains("upload"))
                return "upload";
            if (body.Contains("download"))
                return "download";
            if (body.Contains("wsarecv") || body.Contains("read tcp"))
                return "read";
            if (body.Contains("wsasend") || body.Contains("write tcp"))
                return "write";
            return body.StartsWith("connection: ", StringComparison.Ordinal) ? "transfer" : "setup";
        }

        static string Severity(string reason, string level)
        {
            if (reason == "RouteRejected" || reason == "Cancelled")
                return "INFO";
            if (reason == "Closed" || reason == "Reset" || reason == "Aborted" ||
                reason == "BrokenPipe" || reason == "DnsNameError" || level == "WARN")
                return "WARNING";
            return "ERROR";
        }

        static string Component(string body)
        {
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
                return "dns";
            if (body.StartsWith("router: ", StringComparison.Ordinal))
                return "router";
            if (body.StartsWith("connection: ", StringComparison.Ordinal))
                return "connection";
            if (body.StartsWith("inbound/", StringComparison.Ordinal))
                return "inbound";
            if (body.StartsWith("outbound/", StringComparison.Ordinal))
                return "outbound";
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
                        pending.Enqueue(Timestamp() + " WARNING event=TraceError");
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
                var reason = Failure(body, level != "INFO", out string status);
                if (reason == null)
                    return;

                string phase = Phase(body);
                // Retain every event, but count a failure at most once per connection and category.
                string severity = Severity(reason, level);
                if (severity != "INFO" && id.Length != 0 && !flow.HasIssue)
                {
                    affectedFlows++;
                    flow.HasIssue = true;
                }
                if (reason == "HttpStatus" && !flow.HttpError)
                {
                    httpErrors++;
                    flow.HttpError = true;
                }
                if (reason == "Timeout" && !flow.TimedOut)
                {
                    timeouts++;
                    flow.TimedOut = true;
                }
                if (phase == "open" && !flow.OpenError && severity != "INFO")
                {
                    openErrors++;
                    flow.OpenError = true;
                }
                else if (phase != "open" && body.StartsWith("connection: ", StringComparison.Ordinal) &&
                    severity != "INFO" && !flow.StreamError)
                {
                    streamErrors++;
                    flow.StreamError = true;
                }
                activity = true;
                if (pending.Count == Capacity)
                {
                    dropped++;
                    return;
                }
                var record = new StringBuilder(Timestamp()).Append(' ').Append(severity);
                void Field(string name, string value)
                {
                    if (!string.IsNullOrEmpty(value))
                        record.Append(' ').Append(name).Append('=').Append(value);
                }
                Field("event", reason);
                Field("code", status);
                Field("id", id);
                Field("age", match.Groups["age"].Value.Replace("µ", "u"));
                Field("phase", phase);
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

        public void Flush(Action<string, string> report, bool includeTotals = false)
        {
            if (report == null)
                return;
            string[] records;
            int lost;
            lock (sync)
            {
                if (includeTotals && activity)
                {
                    // An outbound dial is an attempt. Only the end-to-end probe proves success.
                    pending.Enqueue(string.Format(Inv, "{0} INFO event=Traffic proxyAttempts={1} directAttempts={2} " +
                        "openErrors={3} streamErrors={4} timeouts={5} httpErrors={6} affectedFlows={7}",
                        Timestamp(), proxyAttempts, directAttempts, openErrors, streamErrors, timeouts, httpErrors, affectedFlows));
                    activity = false;
                }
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
                report("NET", Timestamp() + " WARNING event=Overflow count=" + lost.ToString(Inv));
        }
    }
}
