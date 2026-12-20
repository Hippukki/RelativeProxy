using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal partial class Runner
{
    static int ReadNetworkTrace()
    {
        var trace = new NetworkTrace();
        string line;
        while ((line = Console.ReadLine()) != null)
            trace.Observe(line);
        trace.Flush((kind, record) =>
        {
            if (kind != "NET" || !NetworkTrace.IsRecord(record))
                throw new InvalidDataException("Malformed network event");
            Console.WriteLine(record);
        });
        return 0;
    }

    static void CheckNetworkTrace()
    {
        var trace = new NetworkTrace();
        var rows = new List<string>();
        void Collect(string kind, string record)
        {
            if (kind != "NET" || !NetworkTrace.IsRecord(record))
                throw new Exception("Invalid network report: " + kind);
            rows.Add(record);
        }

        trace.Observe("INFO[0001] [12 0ms] inbound/tun[tun-in]: inbound connection to [2001:db8::9]:443");
        trace.Observe(@"INFO[0001] [12 1ms] router: found process path: C:\Users\private-user\chrome.exe");
        trace.Observe("DEBUG[0001] [12 1ms] router: sniffed protocol: tls, domain: one.example, client: chrome");
        trace.Observe("DEBUG[0001] [13 2ms] router: found fakeip domain: two.example");
        trace.Observe("DEBUG[0001] [14 3ms] router: found fakeip domain: successful.example");
        trace.Observe("INFO[0001] [14 4ms] outbound/http[upstream]: outbound connection to successful.example:443");
        trace.Flush(Collect);
        Check(rows.Count == 0, "No browsing history for successes");

        const string failure = "connection: open connection to [2001:db8::9]:443 using outbound/http[upstream]: unexpected status: 502";
        trace.Observe("ERROR[0001] [12 32ms] " + failure + " Proxy-Authorization: Basic secret");
        trace.Observe("ERROR[0001] [13 12ms] " + failure);
        trace.Observe("ERROR[0001] [15 20ms] " + failure);
        trace.Observe("DEBUG[0001] [16 5ms] router: sniffed packet protocol: quic, domain: udp.example");
        trace.Observe("DEBUG[0001] [16 6ms] router: pre-match[7] network=udp => reject");
        trace.Observe("ERROR[0001] [17 1s] dns: exchange failed for lookup.example. IN AAAA: timeout");
        trace.Observe("ERROR[0001] [18 1s] connection: open connection to user:pw@secret.example:443 using outbound/http[upstream]: i/o timeout");
        trace.Observe("WARN[0001] strange warning with cookie=secret https://secret.example/path");
        trace.Observe("FATAL[0001] startup: invalid config with private-user");
        trace.Observe("DEBUG[0001] [19 1ms] dns: exchanged missing.example NXDOMAIN 0");
        trace.Flush(Collect);
        Check(rows.Count == 9, "Keep every warning, failure and policy rejection");
        Check(rows[0].Contains("code=502 id=12 age=32ms") && rows[0].Contains("domain=one.example source=sniff") &&
            rows[0].Contains("app=chrome network=tcp protocol=tls route=proxy"), "Correlate TLS and 502");
        Check(rows[1].Contains("domain=two.example source=dns") && !rows[1].Contains("one.example"), "Keep connection IDs distinct");
        Check(rows[2].Contains("target=[2001:db8::9]:443") && !rows[2].Contains("domain="), "Do not infer a site from an IP");
        Check(rows[3].Contains("RouteRejected") && rows[3].Contains("network=udp protocol=quic route=reject rule=7"), "QUIC rejection");
        Check(rows[4].Contains("DnsFailure") && rows[4].Contains("lookup.example") && rows[4].Contains("query=AAAA"),
            "DNS exchange failure");
        Check(rows[5].Contains("Timeout") && !rows[5].Contains("target="), "Drop an unsafe endpoint");
        Check(rows[8].Contains("DnsNameError"), "Record DNS name errors");
        foreach (var secret in new[] { "Basic", "secret", "private-user", "user:pw", "successful.example", "cookie", "://" })
            Check(rows.All(row => !row.Contains(secret)), "Omit raw engine data");
        Check(!NetworkTrace.IsRecord(rows[0] + "\nInjected") && !NetworkTrace.IsRecord(rows[0] + " password=leak"),
            "Reject extra fields and control characters");
        trace.Flush(Collect);
        Check(rows.Count == 9, "No duplicate records");
        for (int i = 0; i < 500; i++)
            trace.Observe("ERROR[0001] [" + i + " 1ms] " + failure);
        int burst = 0;
        trace.Flush((_, record) =>
        {
            if (record.Contains("code=502") && NetworkTrace.IsRecord(record))
                burst++;
        });
        Check(burst == 500, "No five-second sampling in the detailed stream");

        var dir = Path.Combine(Path.GetTempPath(), "RelativeProxy-Trace-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file, summary;
            using (var journal = new Journal(dir))
            {
                file = journal.NetworkFilePath;
                summary = journal.FilePath;
                journal.Add(EventId.StartHttp);
                foreach (string row in rows)
                    journal.AddNetwork(row);
                journal.AddNetwork("untrusted data");
                Check(!journal.Snapshot().Contains("one.example"), "Clipboard snapshot stays anonymous");
            }
            Check(File.ReadAllLines(file).Length == 10 && !File.ReadAllText(summary).Contains("one.example"),
                "Separate local network log");
            using (var journal = new Journal(dir, networkBytes: 512))
                foreach (string row in rows)
                    journal.AddNetwork(row);
            var rotated = Directory.GetFiles(dir, "relative-proxy-network*.log");
            Check(rotated.Length == 2 && rotated.All(name => new FileInfo(name).Length <= 512), "Bound network log size");
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
