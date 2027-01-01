// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <remarks>Проверки разбора сетевых событий и экспорта журнала.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Передать стандартный ввод в обработчик ядра и вывести проверенные записи.
    /// </summary>
    /// <returns>Ноль после обработки всех строк.</returns>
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
            if (!record.Contains(" INFO event=Traffic "))
                Console.WriteLine(record);
        }, includeTotals: true);
        return 0;
    }

    /// <summary>
    /// Проверить фильтрацию, привязку ошибок и итоговые счётчики.
    /// </summary>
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

        const string failure = "connection: open connection to [2001:db8::9]:443 using outbound/http[upstream]: unexpected status: 502";
        CheckTracePrivacy(trace, rows, Collect, failure);
        CheckTraceBurst(trace, rows, Collect, failure);
        CheckManagedTrace(rows, Collect);
        CheckProbeChallenges(rows, Collect);
        CheckConnectionDetails(rows, Collect);
        CheckJournalExport(rows);
    }

    /// <summary>
    /// Отделить успешные запросы от отказов и скрыть данные доступа в диагностике.
    /// </summary>
    /// <param name="trace">Разбор событий текущей сессии.</param>
    /// <param name="rows">Проверяемые строки журнала.</param>
    /// <param name="collect">Приёмник записей с проверкой допустимого формата.</param>
    /// <param name="failure">Пример отказа прокси при установке соединения.</param>
    static void CheckTracePrivacy(NetworkTrace trace, List<string> rows, Action<string, string> collect, string failure)
    {
        trace.Observe("INFO[0001] [12 0ms] inbound/tun[tun-in]: inbound connection to [2001:db8::9]:443");
        trace.Observe(@"INFO[0001] [12 1ms] router: found process path: C:\Users\private-user\chrome.exe");
        trace.Observe("INFO[0001] [12 1ms] router: sniffed protocol: tls, domain: one.example, client: chrome");
        trace.Observe("INFO[0001] [13 2ms] router: found fakeip domain: two.example");
        trace.Observe("INFO[0001] [14 3ms] router: found fakeip domain: successful.example");
        trace.Observe("INFO[0001] [14 4ms] outbound/http[upstream]: outbound connection to successful.example:443");
        trace.Observe("DEBUG[0001] [14 8ms] router: match[4] network=udp => reject");
        trace.Flush(collect);
        Check(rows.Count == 0, "No browsing history for successes");

        trace.Observe("ERROR[0001] [12 32ms] " + failure + " Proxy-Authorization: Basic secret");
        trace.Observe("ERROR[0001] [13 12ms] " + failure);
        trace.Observe("ERROR[0001] [15 20ms] " + failure);
        trace.Observe("INFO[0001] [16 5ms] router: sniffed packet protocol: quic, domain: udp.example");
        trace.Observe("INFO[0001] [16 6ms] router: pre-match[7] network=udp => reject");
        trace.Observe("ERROR[0001] [17 1s] dns: exchange failed for lookup.example. IN AAAA: timeout");
        trace.Observe("ERROR[0001] [18 1s] connection: open connection to user:pw@secret.example:443 " +
            "using outbound/http[upstream]: i/o timeout");
        trace.Observe("WARN[0001] strange warning with cookie=secret https://secret.example/path");
        trace.Observe("FATAL[0001] startup: invalid config with private-user");
        trace.Observe("INFO[0001] [19 1ms] dns: exchanged missing.example NXDOMAIN 0");
        trace.Flush(collect);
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
        trace.Flush(collect);
        Check(rows.Count == 9, "No duplicate records");
    }

    /// <summary>
    /// Проверить учёт серии отказов без пропусков и распознать разрыв уже открытой передачи.
    /// </summary>
    /// <param name="trace">Разбор событий текущей сессии.</param>
    /// <param name="rows">Проверяемые строки журнала.</param>
    /// <param name="collect">Приёмник записей с проверкой допустимого формата.</param>
    /// <param name="failure">Повторяемый пример отказа.</param>
    static void CheckTraceBurst(NetworkTrace trace, List<string> rows, Action<string, string> collect, string failure)
    {
        for (int flowId = 0; flowId < 500; flowId++)
            trace.Observe("ERROR[0001] [" + flowId + " 1ms] " + failure);
        int burst = 0;
        trace.Flush((_, record) =>
        {
            if (record.Contains("code=502") && NetworkTrace.IsRecord(record))
                burst++;
        });
        Check(burst == 500, "No five-second sampling in the detailed stream");

        trace.Flush(collect, includeTotals: true);
        Check(rows.Last().Contains("INFO event=Traffic proxyAttempts=1") &&
            rows.Last().Contains("httpErrors=500") &&
            rows.Last().Contains("affectedFlows=500"),
            "Count attempts independently and group repeated failures by ID");
        Check(rows[0].Contains("ERROR event=HttpStatus") && rows[0].Contains("phase=open"), "Classify HTTP errors");
        Check(rows[3].Contains("INFO event=RouteRejected") && rows[8].Contains("WARNING event=DnsNameError"),
            "Expected denials are not transport failures");
        Check(rows.All(row => !row.Contains("DEBUG")), "Debug is never persisted");
        trace.Observe("ERROR[0001] [499 2m7s] connection: connection download: read tcp: connection reset by peer");
        trace.Flush(collect);
        Check(rows.Last().Contains("WARNING event=Reset") && rows.Last().Contains("phase=download"),
            "Separate stream interruption from initial connect failure");
    }

    /// <summary>
    /// Распознать транспорт по метке выхода без записи частного идентификатора.
    /// </summary>
    /// <param name="rows">Проверяемые строки журнала.</param>
    /// <param name="collect">Приёмник записей с проверкой допустимого формата.</param>
    static void CheckManagedTrace(List<string> rows, Action<string, string> collect)
    {
        var managed = new NetworkTrace();
        managed.Observe("INFO[0001] [601 0ms] outbound/http[out-private-key]: outbound connection to api.example:443");
        managed.Observe("ERROR[0001] [601 10ms] connection: open connection to api.example:443 " +
            "using outbound/http[out-private-key]: i/o timeout");
        managed.Observe("INFO[0001] [602 0ms] outbound/hysteria2[out-do-not-export]: outbound packet connection to live.example:443");
        managed.Observe("ERROR[0001] [602 7ms] connection: open packet connection to live.example:443 " +
            "using outbound/hysteria2[out-do-not-export]: refused");
        managed.Observe("INFO[0001] [603 0ms] outbound/vless[out-private-key]: outbound connection to media.example:443");
        managed.Flush(collect, true);
        Check(rows.Any(row => row.Contains("id=601 ") && row.Contains("route=proxy")) &&
            rows.Any(row => row.Contains("id=602 ") && row.Contains("route=vpn")),
            "Recognize real managed transports without copying their private tags");
        Check(rows.Last().Contains("proxyAttempts=1 directAttempts=0 vpnAttempts=2"), "Count VPN attempts independently");
        Check(!rows.Any(row => row.Contains("private-key") || row.Contains("do-not-export")), "No profile ID in diagnostics");
    }

    /// <summary>
    /// Отличить согласование авторизации на локальном входе проверки от настоящего отказа.
    /// </summary>
    /// <param name="rows">Проверяемые строки журнала.</param>
    /// <param name="collect">Приёмник записей с проверкой допустимого формата.</param>
    static void CheckProbeChallenges(List<string> rows, Action<string, string> collect)
    {
        const string challenge = "inbound/http[probe]: process connection from 127.0.0.1:49152: " +
            "http: authentication failed, no Proxy-Authorization header";
        var trace = new NetworkTrace();
        int start = rows.Count;
        for (int i = 0; i < 20; i++)
        {
            trace.Observe($"ERROR[0001] [{i + 1} 1ms] {challenge}");
            trace.Flush(collect);
        }
        Check(rows.Count == start, "Probe challenges stay buffered across ordinary flushes");
        trace.Flush(collect, includeTotals: true);
        trace.Flush(collect, includeTotals: true);
        Check(rows.Count == start + 1 && rows.Last().EndsWith(" INFO event=ProbeChallenge count=20"),
            "Flush one anonymous count without a traffic failure or a duplicate");
        trace.Observe("ERROR[0002] [21 0ms] " + challenge);
        trace.Observe("INFO[0002] [22 1ms] outbound/direct[direct]: outbound connection to api.example:443");
        trace.Flush(collect, includeTotals: true);
        Check(rows.Count == start + 3 && rows[start + 1].EndsWith(" INFO event=ProbeChallenge count=1") &&
            rows.Last().EndsWith("openErrors=0 streamErrors=0 timeouts=0 httpErrors=0 affectedFlows=0"),
            "Reset the interval without counting a challenge as an affected flow");

        start = rows.Count;
        trace.Observe("ERROR[0003] [31 0ms] " + challenge.Replace("http[probe]", "tun[tun-in]"));
        trace.Observe("ERROR[0003] [32 0ms] " + challenge.Replace("127.0.0.1", "192.0.2.1"));
        trace.Observe("ERROR[0003] [33 0ms] " + challenge.Replace("49152", "65536"));
        trace.Observe("ERROR[0003] [34 0ms] " + challenge.Replace("49152", "0"));
        trace.Observe("ERROR[0003] [35 0ms] " + challenge.Replace("http[probe]", "http[foreign]"));
        trace.Observe("ERROR[0003] [36 0ms] inbound/http[probe]: process connection from 127.0.0.1:49152: " +
            "http: authentication failed, username=private-user password=secret inbound connection to secret.example:443");
        trace.Observe("ERROR[0003] [37 0ms] " + challenge + " unexpected suffix");
        trace.Observe("ERROR[0003] [38 1ms] connection: open connection to api.example:443 " +
            "using outbound/http[upstream]: unexpected status: 407");
        trace.Flush(collect, includeTotals: true);
        var errors = rows.Skip(start).Take(8).ToArray();
        Check(rows.Count == start + 9 && errors.All(row => row.Contains(" ERROR ")) &&
            rows.Last().EndsWith("httpErrors=1 affectedFlows=8"), "Only the exact local challenge is aggregated");
        Check(errors[0].Contains("input=tun") && !errors[4].Contains("input=") &&
            errors[5].Contains("event=ProbeAuthFailed") && errors[5].EndsWith("input=probe") &&
            errors[7].Contains("event=HttpStatus code=407") && errors[7].Contains("route=proxy"),
            "Keep TUN, unknown inputs, bad local credentials and upstream HTTP 407 distinct");
        foreach (var secret in new[] { "private-user", "secret", "Proxy-Authorization", "49152", "foreign" })
            Check(rows.Skip(start).All(row => !row.Contains(secret)), "Never copy credentials, raw probe addresses or arbitrary tags");
    }

    /// <summary>
    /// Проверить подробности сбоя при согласовании, совместимость записей и допустимые поля.
    /// </summary>
    /// <param name="rows">Проверяемые строки журнала.</param>
    /// <param name="collect">Приёмник записей с проверкой допустимого формата.</param>
    static void CheckConnectionDetails(List<string> rows, Action<string, string> collect)
    {
        var trace = new NetworkTrace();
        trace.Observe("INFO[0001] [41 0ms] inbound/tun[tun-in]: inbound connection to 192.0.2.9:443");
        trace.Observe(@"INFO[0001] [41 0ms] router: found process path: C:\Users\private-user\chrome.exe");
        trace.Observe("INFO[0001] [41 1ms] outbound/direct[direct]: outbound connection to api.example:443");
        trace.Observe("ERROR[0128] [41 2m7s] connection: report handshake success: i/o timeout");
        trace.Flush(collect);
        string row = rows.Last();
        Check(row.Contains("ERROR event=Timeout id=41 age=2m7s phase=handshake component=connection") &&
            row.Contains("app=chrome network=tcp route=direct") && row.Contains("target=api.example:443") &&
            row.Contains("input=tun") && !row.Contains("private-user"), "Handshake timeout retains the sanitized flow context");

        foreach (var (message, reason) in new[] { ("WSAEACCES", "AccessDenied"), ("WSAEADDRINUSE", "AddressInUse"),
            ("WSAEADDRNOTAVAIL", "AddressUnavailable"), ("WSAENOBUFS", "NoBuffers"), ("no such host", "DnsFailure") })
        {
            trace.Observe("ERROR[0001] [42 1ms] inbound/tun[tun-in]: connection failed: " + message);
            trace.Flush(collect);
            Check(rows.Last().Contains("ERROR event=" + reason + " ") && rows.Last().EndsWith("input=tun"),
                "Prefer the specific network failure over the general failure label");
        }

        const string stamp = "2026-01-01 10:11:12.123Z ";
        const string legacy = stamp + "ERROR event=Failed id=42 age=1ms phase=setup component=inbound";
        Check(NetworkTrace.IsRecord(legacy), "Accept records written before input tags");
        foreach (var invalid in new[] { legacy + " input=custom", legacy + " input=tun input=probe",
            legacy + " input=probe password=secret", stamp + "INFO event=ProbeChallenge count=0",
            stamp + "ERROR event=ProbeChallenge count=1", stamp + "INFO event=ProbeChallenge count=1 id=42",
            stamp + "INFO event=ProbeChallenge count=1 target=api.example:443" })
            Check(!NetworkTrace.IsRecord(invalid), "Reject unsupported fields and non-anonymous challenge summaries");
    }

    /// <summary>
    /// Проверить историю, ротацию и экспорт сетевых событий.
    /// </summary>
    /// <param name="rows">Подготовленные события ядра.</param>
    static void CheckJournalExport(List<string> rows)
    {
        var dir = Path.Combine(Path.GetTempPath(), "RelativeProxy-Trace-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file;
            using (var journal = new Journal(dir))
            {
                file = journal.FilePath;
                journal.Add(EventId.StartHttp);
                long cursor = 0;
                Check(journal.Entries(ref cursor).Length == 1, "First refresh includes the session start");
                Check(journal.Entries(ref cursor).Length == 0, "Unchanged journal has no new rows");
                foreach (string row in rows)
                    journal.AddNetwork(row);
                journal.AddNetwork("untrusted data");
                Check(journal.Entries(ref cursor).Length == rows.Count, "Only accepted rows advance the reader");
                Check(journal.Entries().Length == 1 + rows.Count, "One stream for both kinds of event");
                var export = journal.ExportAsync(Path.Combine(dir, "support.log")).GetAwaiter().GetResult();
                Check(File.ReadAllLines(export).SequenceEqual(journal.Entries()), "Queued writes included in export");
                Check(journal.Entries().Select(entry => entry.Split("session=")[1]).Distinct().Count() == 1, "Session ID stable");
                journal.Add(EventId.StartHttps);
                Check(journal.Entries().First().Split("session=")[1] != journal.Entries().Last().Split("session=")[1],
                    "New connection changes session ID");
            }
            Check(File.ReadAllLines(file).Length == 2 + rows.Count && Directory.GetFiles(dir, "relative-proxy*.log").Length == 1,
                "No secondary diagnostic file");
            using (var journal = new Journal(dir, 512))
                foreach (string row in rows)
                    journal.AddNetwork(row);
            var rotated = Directory.GetFiles(dir, "relative-proxy*.log");
            Check(rotated.Length == 2 && rotated.All(name => new FileInfo(name).Length <= 512), "Bound journal size");
            using (var journal = new Journal(dir, 512))
            {
                var export = journal.ExportAsync(Path.Combine(dir, "combined.log")).GetAwaiter().GetResult();
                var all = File.ReadAllText(Path.Combine(dir, "relative-proxy.previous.log")) + File.ReadAllText(file);
                Check(File.ReadAllText(export) == all, "Both rotated parts in chronological order");
            }
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
