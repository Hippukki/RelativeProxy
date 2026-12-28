// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Исполнитель проверок клиентской логики и локального обмена.
/// </summary>
internal partial class Runner
{
    /// <summary>
    /// Число выполненных утверждений.
    /// </summary>
    static int checks;

    /// <summary>
    /// Проверить условие теста.
    /// </summary>
    /// <param name="good">Ожидаемое истинное условие.</param>
    /// <param name="reason">Пояснение при нарушении.</param>
    static void Check(bool good, string reason)
    {
        if (!good)
            throw new Exception(reason);
        checks++;
    }

    /// <summary>
    /// Создать профиль с демонстрационными реквизитами.
    /// </summary>
    /// <param name="scheme">Протокол.</param>
    /// <param name="host">Адрес.</param>
    /// <param name="port">Порт.</param>
    /// <param name="user">Логин.</param>
    /// <param name="password">Пароль.</param>
    /// <returns>Профиль для теста.</returns>
    static Profile Sample(string scheme = "https", string host = "proxy.test", string port = "8443",
        string user = "demo", string password = "t:est@ #123")
    {
        return new Profile(scheme, host, port, user, password);
    }

    /// <summary>
    /// Проверить переходы состояний и необходимость восстановления.
    /// </summary>
    static void CheckSessionStatus()
    {
        var status = new SessionStatus();
        var failure = new DisplayError("test");
        status.SetCode("STAGE");
        Check(!status.RequiresRecovery(failure), "Normal failure before arming");
        Check(status.RequiresRecovery(new IOException()), "Unknown worker failure requires recovery");
        foreach (var code in new[] { "GUARD", "AUTH", "STARTING", "DEGRADED" })
        {
            status.SetCode(code);
            Check(status.RequiresRecovery(failure), "Recover after " + code);
        }
        status.SetCode("ONLINE");
        status.SetCode("HELD");
        Check(status.IsWarning && status.GuardActive, "Blocked state is both a warning and protected");
        status.SetCode("OFF");
        Check(status.HasBeenOnline && status.RequiresRecovery(failure), "Remember successful connection until restart");
        status.BeginSession();
        Check(!status.HasBeenOnline && !status.RequiresRecovery(failure), "Fresh session");
        foreach (var code in new[] { "STOPPED", "RECOVER", "ERROR" })
            Check(SessionStatus.IsTerminal(code), "Terminal worker message " + code);
        Check(!SessionStatus.IsTerminal("HELD"), "Blocked worker still awaits an explicit stop");
    }

    /// <summary>
    /// Проверить результаты и периоды контрольных запросов.
    /// </summary>
    static void CheckHealth()
    {
        CheckRouteReadiness();
        CheckRecoveryTiming();
        CheckProbeCancellation();
    }

    /// <summary>
    /// Не отправлять пакеты до готовности маршрутов и различать этапы сетевого отказа.
    /// </summary>
    static void CheckRouteReadiness()
    {
        const ulong tun = 0x100000026UL;
        int sent = 0;
        Func<bool> attempt = () =>
        {
            sent++;
            return true;
        };
        Check(RouteCheck.Evaluate(0, _ => 0, attempt, attempt) == RouteResult.WaitingForRoutes, "Missing interface");
        foreach (string miss in new[] { TunnelConfig.Dns, TunnelConfig.Resolver })
            Check(RouteCheck.Evaluate(tun, ip => ip == miss ? 3UL : tun, attempt, attempt) == RouteResult.WaitingForRoutes,
                "Pending " + miss);
        Check(sent == 0, "No packets before routes are ready");
        bool changed = false;
        Check(RouteCheck.Evaluate(tun, ip => changed ? 1UL : tun, () =>
        {
            changed = true;
            return true;
        }, attempt)
            == RouteResult.WaitingForRoutes && sent == 0, "Check route again before TLS");
        Check(RouteCheck.Evaluate(tun, _ => tun, () => false, attempt) == RouteResult.Dns && sent == 0,
            "Never attempt TLS if DNS failed");
        Check(RouteCheck.Evaluate(tun, _ => tun, () => true, () => { throw new TimeoutException(); }) == RouteResult.Tcp, "TCP failure");
        Check(RouteCheck.Evaluate(tun, _ => tun, () => true, () => { throw new System.IO.IOException(); }) == RouteResult.Tls,
            "TLS failure");
        Check(RouteCheck.Evaluate(tun, _ => tun, () => true, () =>
        {
            throw new System.Security.Authentication.AuthenticationException();
        })
            == RouteResult.TlsHandshake, "TLS authentication failure");
        Check(RouteCheck.Evaluate(tun, _ => tun, attempt, attempt) == RouteResult.Ready && sent == 2, "Both probes completed");
    }

    /// <summary>
    /// Проверить паузы между повторами и выход из состояния частичной недоступности.
    /// </summary>
    static void CheckRecoveryTiming()
    {
        var health = new ConnectionHealth();
        Check(health.NextMs == 0 && health.Code == null, "No online state on creation");
        Check(health.Record(RouteResult.WaitingForRoutes, 200) && health.Code == "STARTING" && health.NextMs == 700, "Wait for Windows");
        Check(!health.Record(RouteResult.WaitingForRoutes, 700), "No repeated message");
        Check(health.Record(RouteResult.Dns, 1400) && health.Code == "STARTING" && health.NextMs == 2400, "First DNS delay");
        Check(health.Record(RouteResult.Tcp, 3000) && health.Code == "STARTING" && health.NextMs == 5000, "Second delay");
        Check(health.Record(RouteResult.Ready, 10000) && health.Code == "ONLINE" && health.NextMs == 70000, "Recovery on startup");
        Check(health.Message.Contains("RelativeProxy") && health.Message.Contains("1.1.1.1"), "Show confirmed probe route");
        Check(!health.Record(RouteResult.Ready, 70000) && health.NextMs == 130000, "No duplicate online banner");
        Check(health.Record(RouteResult.Dns, 130000) && health.Code == "DEGRADED" && health.NextMs == 145000, "Post-connect alert");
        Check(health.Record(RouteResult.Ready, 145000) && health.Code == "ONLINE", "Post-connect recovery");
        foreach (var error in new[] { RouteResult.WaitingForRoutes, RouteResult.Dns, RouteResult.Tcp, RouteResult.Tls })
        {
            var pending = new ConnectionHealth();
            pending.Record(error, 14900);
            Check(pending.Code == "STARTING" && pending.NextMs == 15000, "Startup retry budget");
            pending.Record(error, 15000);
            Check(pending.Code == "DEGRADED" && pending.NextMs == 30000, "Persistent fault");
        }
        foreach (var error in new[] { RouteResult.TlsHandshake, RouteResult.LocalError })
        {
            var immediately = new ConnectionHealth();
            immediately.Record(error, 600);
            Check(immediately.Code == "DEGRADED", "Serious failures have no grace period");
        }
        var fast = new ConnectionHealth();
        fast.Record(RouteResult.Ready, 300);
        Check(fast.Code == "ONLINE", "No artificial delay");
        fast.Record(RouteResult.Tls, 1200);
        Check(fast.Code == "DEGRADED", "No warmup once connected");
    }

    /// <summary>
    /// Прервать проверки DNS и TLS при отключении.
    /// </summary>
    static void CheckProbeCancellation()
    {
        bool cancelled = false;
        try
        {
            Probe.CheckDns(new System.Threading.CancellationToken(true));
        }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "Abort DNS on disconnect");
        cancelled = false;
        try
        {
            Probe.CheckTls(new System.Threading.CancellationToken(true));
        }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "Abort TLS on disconnect");
    }

    /// <summary>
    /// Проверить состав журнала, ограничение частоты и ротацию файлов.
    /// </summary>
    static void CheckJournal()
    {
        Diagnostic parsed;
        Check(new Diagnostic(EventId.Online).Level == "INFO", "Successful connection is information");
        Check(new Diagnostic(EventId.Degraded).Level == "WARNING", "Temporary degradation is a warning");
        Check(new Diagnostic(EventId.ProxyRejected).Level == "ERROR", "Authentication error");
        Check(Enum.GetValues<EventId>().All(id => new Diagnostic(id).Level is "ERROR" or "WARNING" or "INFO"),
            "No debug level");
        Check(Diagnostic.Routing(TrafficPlan.All).Format(DateTime.UnixEpoch).EndsWith("RoutesFull rules=0"),
            "Log full routing without names");
        Check(Diagnostic.Routing(TrafficPlan.Sample()).Format(DateTime.UnixEpoch).EndsWith("RoutesSplitDirect rules=6"),
            "Log split routing without names");
        var oneDirect = new TrafficPlan(true, new[] { new RouteEntry(false, false, "direct.example") });
        Check(Diagnostic.Routing(oneDirect).Format(DateTime.UnixEpoch).EndsWith("RoutesSplitProxy rules=1"),
            "Log proxy default with a direct exception");
        var probe = Diagnostic.Probe(RouteResult.Dns, 6137, 1000);
        Check(Diagnostic.TryDecode(probe.Encode(), out parsed) && parsed.Id == EventId.DnsFailed &&
            parsed.ElapsedMs == 6137 && parsed.NextMs == 1000, "Probe metadata roundtrip");
        foreach (var value in new[]{null,"","999,0,0,0","1,0,0,0,1","2,-1,-50,0","3,10,20,900000",
               "2,user:pw@proxy.test,12,1000","2,0,0,10\nInjected","1,4294967296,0,0",new string('x',100)})
            Check(!Diagnostic.TryDecode(value, out parsed), "Reject malformed log metadata");
        foreach (RouteResult result in Enum.GetValues(typeof(RouteResult)))
        {
            var data = Diagnostic.Probe(result, 200, 1000);
            Check((data.Id == EventId.ProbeOk) == (result == RouteResult.Ready), "Health log classification " + result);
        }
        var dir = Path.Combine(Path.GetTempPath(), "RelativeProxy-Check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string target = CheckJournalSanitization(dir, probe);
            CheckJournalRotation(dir, target);
            CheckJournalDiskError(dir, target);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// Записать ошибки разных источников и исключить попадание реквизитов в файл.
    /// </summary>
    /// <param name="dir">Временный каталог журнала.</param>
    /// <param name="probe">Проверенное диагностическое событие.</param>
    /// <returns>Текущий файл для последующих проверок ротации.</returns>
    static string CheckJournalSanitization(string dir, Diagnostic probe)
    {
        string target;
        var unsafeText = "Proxy-Authorization: Basic token-example\r\nsecret-user:secret-password@proxy.test:8080/hello 198.51.100.15";
        using (var log = new Journal(dir))
        {
            log.Add(EventId.AppStart);
            log.Error(new DisplayError(unsafeText, EventId.ProxyRejected, 407));
            log.Error(new IOException(unsafeText));
            log.Error(new Exception(unsafeText));
            log.Error(new System.ComponentModel.Win32Exception(1223, unsafeText));
            log.Add(new Diagnostic(EventId.WfpError, 0x80320009));
            log.Add(probe);
            log.Add(new Diagnostic((EventId)99999));
            var current = string.Join("\r\n", log.Entries());
            Check(log.Entries().Length == 7, "Reject unknown event");
            Check(current.Contains("ProxyRejected code=407") && current.Contains("WindowsError code=1223") &&
                current.Contains("WfpError code=0x80320009") && current.Contains("DnsFailed ms=6137 next_ms=1000"), "Error codes preserved");
            target = log.FilePath;
        }
        var disk = File.ReadAllText(target);
        Check(disk.Contains("AppStart") && disk.Contains("DnsFailed"), "Flushed to disk");
        foreach (string secret in new[] { "Proxy-Authorization", "secret-user", "secret-password",
            "token-example", "proxy.test", "hello", "198.51.100.15", "8080" })
            Check(!disk.Contains(secret), "Sanitized journal");
        return target;
    }

    /// <summary>
    /// Проверить ограничение памяти, продолжение чтения и полноту экспорта после ротации.
    /// </summary>
    /// <param name="dir">Временный каталог журнала.</param>
    /// <param name="target">Путь к текущему файлу.</param>
    static void CheckJournalRotation(string dir, string target)
    {
        using (var log = new Journal(dir, 600))
        {
            long cursor = 0;
            log.Add(EventId.AppStart);
            log.Entries(ref cursor);
            for (int elapsed = 0; elapsed < 318; elapsed++)
                log.Add(new Diagnostic(EventId.TcpFailed, 0, elapsed, 15000));
            var entries = log.Entries();
            Check(entries.Length == 300 && entries.First().Contains("ms=18 "), "Last 300 only");
            Check(log.Entries(ref cursor).SequenceEqual(entries), "Paused reader catches up after history rolls over");
            Check(log.Entries(ref cursor).Length == 0, "Resume without duplicates");

            // Экспорт ждёт все записи в очереди. Время ожидания в Dispose ограничено.
            var export = log.ExportAsync(Path.Combine(dir, "rotation.log")).GetAwaiter().GetResult();
            Check(File.ReadLines(export).Last() == entries.Last(), "Export includes the latest event after rotation");
        }
        var files = Directory.GetFiles(dir, "relative-proxy.*");
        Check(files.Length == 2 && files.All(file => new FileInfo(file).Length <= 600), "Rolling files bounded");
        Check(File.ReadAllText(target).Contains("ms=317 "), "Latest event in current file");
    }

    /// <summary>
    /// Убедиться, что отказ записи оставляет журнал в памяти и не обнуляет прежний файл.
    /// </summary>
    /// <param name="dir">Временный каталог журнала.</param>
    /// <param name="target">Путь к текущему файлу.</param>
    static void CheckJournalDiskError(string dir, string target)
    {
        var unavailable = new Journal(target);
        unavailable.Add(EventId.Online);
        unavailable.Dispose();
        Check(unavailable.Failed && unavailable.Entries().Single().Contains("Online"), "Non-fatal disk failure with in-memory view");
        unavailable.Dispose();
        var tail = File.ReadAllText(target);
        using (var log = new Journal(dir))
            log.Add(EventId.AppExit);
        Check(File.ReadAllText(target).StartsWith(tail), "Append on subsequent runs");
    }

    /// <summary>
    /// Подготовить результат определения тестового региона.
    /// </summary>
    /// <param name="body">Ответ GeoJS или <see langword="null"/> для типового ответа.</param>
    /// <returns>Результат проверки региона.</returns>
    static RegionData SampleRegion(string body = null)
    {
        return RegionData.Parse(Encoding.UTF8.GetBytes(body ?? SampleJson), ExitInfo.Decode("203.0.113.42,NL"));
    }

    /// <summary>
    /// Тестовый ответ с координатами Амстердама.
    /// </summary>
    const string SampleJson = "{\"ip\":\"203.0.113.42\",\"country_code\":\"NL\",\"timezone\":\"Europe/Amsterdam\"," +
        "\"latitude\":\"52.37\",\"longitude\":\"4.895\",\"accuracy\":20,\"ignored\":\"do not send\"}";

    /// <summary>
    /// Проверить границы данных региона и протокол Chrome.
    /// </summary>
    static void CheckRegion()
    {
        var result = SampleRegion();
        Check(result.Ready && result.Country == "NL" && result.Zone == "Europe/Amsterdam", "Valid region");
        CheckRegionResponse(result);
        CheckRegionLookup();
        CheckRegionFrames(result);
    }

    /// <summary>
    /// Проверить привязку к текущему адресу и допустимые значения региона.
    /// </summary>
    /// <param name="result">Проверенный ответ для Нидерландов.</param>
    static void CheckRegionResponse(RegionData result)
    {
        using (var doc = JsonDocument.Parse(result.Packet))
        {
            var root = doc.RootElement;
            Check(root.GetProperty("accuracy").GetInt32() == 20000, "GeoJS km converted to metres");
            Check(root.GetProperty("longitude").GetDouble() == 4.895 && root.GetProperty("latitude").GetDouble() == 52.37,
                "Decimal coordinates");
            Check(root.GetProperty("state").GetString() == "ready" && root.EnumerateObject().Count() == 6 &&
                !result.Packet.Contains("ignored") && !result.Packet.Contains("203.0."), "Only six region fields, no address");
        }
        Check(SampleRegion(SampleJson.Replace("113.42", "113.43")) == RegionData.Mismatch, "IP mismatch");
        Check(SampleRegion(SampleJson.Replace("NL", "US")) == RegionData.Mismatch, "Country mismatch");
        Check(SampleRegion(SampleJson.Replace("20,", "null,")).Packet.Contains("50000"), "Fallback accuracy");
        Check(SampleRegion(SampleJson.Replace("20,", "0.0001,")).Packet.Contains("\"accuracy\":1}"), "Minimum accuracy");
        Check(SampleRegion(SampleJson.Replace("52.37", "-90").Replace("4.895", "180")).Ready, "Coordinate edges");
        Check(SampleRegion(SampleJson.Replace("\"52.37\"", "52.37").Replace("\"4.895\"", "-4.895")).Ready, "Numeric coordinates");
        foreach (string value in new[] { "", "XX", "ZZ", "DE/../", "nl", "NL\\n", "US\\\"" })
            Check(SampleRegion(SampleJson.Replace("NL", value)) == RegionData.Failed, "Unknown country");
        foreach (string value in new[] { "", "/", "UTC\\n", "../region", "Europe/../zone", "Etc/GMT+2\\\"", "A/" + new string('x', 80) })
            Check(SampleRegion(SampleJson.Replace("Europe/Amsterdam", value)) == RegionData.Failed, "Zone validation");
        foreach (string value in new[] { "", "91", "-90.00001", "52,37", "-Infinity", "NaN", "-", "52.37-" })
            Check(SampleRegion(SampleJson.Replace("52.37", value)) == RegionData.Failed, "Latitude validation");
        Check(SampleRegion(SampleJson.Replace("4.895", "-181")) == RegionData.Failed, "Longitude validation");
        Check(SampleRegion("{}") == RegionData.Failed && SampleRegion("[]") == RegionData.Failed &&
            SampleRegion("null") == RegionData.Failed && SampleRegion("{") == RegionData.Failed, "Invalid JSON");
        Check(SampleRegion(SampleJson.PadRight(4097)) == RegionData.Failed, "Reject oversized response");
        Check(RegionData.Parse(null, ExitInfo.Decode("203.0.113.42,NL")) == RegionData.Failed, "Missing response");
        Check(RegionData.Parse(Encoding.UTF8.GetBytes(SampleJson), null) == RegionData.Failed, "Missing verified IP");
    }

    /// <summary>
    /// Отклонить запрос без действующего туннеля и поддержать отмену проверки.
    /// </summary>
    static void CheckRegionLookup()
    {
        Check(RegionData.Fetch(ExitInfo.Decode("203.0.113.42,NL"), 0, CancellationToken.None) == RegionData.Failed,
            "No request without a tunnel");
        bool cancelled = false;
        try
        {
            RegionData.Fetch(null, 0, new CancellationToken(true));
        }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "Abort region lookup on disconnect");
    }

    /// <summary>
    /// Проверить ограничение размера, кодировку и порядок передачи кадров Native Messaging.
    /// </summary>
    /// <param name="result">Сведения о подтверждённом регионе.</param>
    static void CheckRegionFrames(RegionData result)
    {
        var first = RegionWire.Frame(result.Packet);
        var second = RegionWire.Frame(RegionWire.Offline);
        using (var stream = new MemoryStream(first.Concat(second).ToArray()))
        {
            Check(BitConverter.ToInt32(first, 0) == first.Length - 4 && first[4] == '{', "Native messaging frame");
            Check(RegionWire.Read(stream).SequenceEqual(first), "Region roundtrip");
            Check(RegionWire.Read(stream).SequenceEqual(second) && stream.Position == stream.Length, "Consecutive frames");
        }
        foreach (var bytes in new[]{new byte[0],new byte[1],new byte[4],BitConverter.GetBytes(-1),BitConverter.GetBytes(RegionWire.Limit+1),
            first.Take(first.Length-1).ToArray(),new byte[]{1,0,0,0,255}})
        {
            bool refused = false;
            try
            {
                RegionWire.Read(new MemoryStream(bytes));
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is DecoderFallbackException)
            {
                refused = true;
            }
            Check(refused, "Reject malformed length, UTF-8 or truncated packet");
        }
        foreach (var body in new[] { "", new string('x', RegionWire.Limit + 1), new string('ñ', RegionWire.Limit / 2 + 1) })
        {
            bool refused = false;
            try
            {
                RegionWire.Frame(body);
            }
            catch (InvalidDataException) { refused = true; }
            Check(refused, "Check frame size in bytes");
        }
    }

    /// <summary>
    /// Проверить обновление и отмену фоновых измерений.
    /// </summary>
    static void CheckReadings()
    {
        var sample = CheckExitFormat();
        CheckExitLookup(sample);
        CheckReadingUpdates(sample);
        CheckEmptyPing();
    }

    /// <summary>
    /// Проверить код страны, адрес и разбор служебных сообщений.
    /// </summary>
    /// <returns>Вымышленный валидный ответ для следующих проверок.</returns>
    static ExitInfo CheckExitFormat()
    {
        const string address = "203.0.113.42";
        var sample = ExitInfo.Parse("fl=00\r\nip=" + address + "\r\ncolo=LHR\r\nloc=NL\r\nwarp=off\r\n");
        Check(sample.Address == address && sample.Country == "NL", "IP and loc, not the PoP");
        Check(Countries.Name(sample.Country) == "Нидерланды" && Countries.Name("RU") == "Россия", "Russian labels");
        Check(ExitInfo.Decode(sample.Encode()).Address == address, "Exit protocol");
        Check(ExitInfo.Parse("ip=2001:DB8::8\nloc=de\n").Encode() == "2001:db8::8,DE", "IPv6 canonical");
        foreach (var body in new[]{null,"","loc=NL","html","ip=127.0.0.1","ip=10.1.1.1","ip=host.example",
            "ip=169.254.2.1","ip=192.168.10.1","ip=172.30.217.1","ip=100.64.0.2","ip=172.20.255.255",
            "ip=::1","ip=fe80::222%7","ip=fd00::7","ip=::ffff:127.0.0.1","ip=1.1",
            "ip=203.0.113.55\nip=198.51.100.1","ip=203.0.113.5\nloc=US\nloc=FR",
            "ip=203.0.113.5\n"+new string('x',4096)})
            Check(ExitInfo.Parse(body) == null, "Reject bad trace");
        foreach (string country in new[] { "XX", "", "T1", "\r\nsecret", "X9", "NL|PING" })
        {
            var info = ExitInfo.Parse("ip=" + address + "\nloc=" + country);
            Check(info.Encode() == address + "," && info.Country == null && ExitInfo.Decode(info.Encode()).Address == address,
                "Preserve IP without a valid country");
        }
        foreach (string bad in new[]{null,"","203.0.113.42","203.0.113.42,DE,0","user@203.0.113.42,FR",
            "198.51.100.23\r\n|ONLINE,US",new string('x',60)})
            Check(ExitInfo.Decode(bad) == null, "Reject bad IPC");
        return sample;
    }

    /// <summary>
    /// Получать сведения о выходе только по подтверждённому маршруту.
    /// </summary>
    /// <param name="sample">Вымышленный ответ с IP и кодом страны.</param>
    static void CheckExitLookup(ExitInfo sample)
    {
        int calls = 0;
        var cancel = CancellationToken.None;
        Func<ExitInfo> fetch = () =>
        {
            calls++;
            return sample;
        };
        Check(ExitLookup.ThroughTunnel(0, _ => 0, fetch, cancel) == null, "Zero LUID");
        Check(ExitLookup.ThroughTunnel(4, _ => 3, fetch, cancel) == null && calls == 0, "No trace before routes");
        Check(ExitLookup.ThroughTunnel(4, _ => calls == 0 ? 4UL : 5UL, fetch, cancel) == null && calls == 1, "Route changed");
        Check(ExitLookup.ThroughTunnel(4, address => address == "1.1.1.1" ? 4UL : 3UL, fetch, cancel) == sample, "Route matched");
        bool cancelled = false;
        try
        {
            ExitLookup.ThroughTunnel(4, _ => 4, fetch, new CancellationToken(true));
        }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && calls == 2, "Cancelled before lookup");
    }

    /// <summary>
    /// Проверить первое и повторное измерения и отбрасывание устаревших результатов.
    /// </summary>
    /// <param name="sample">Вымышленный ответ с IP и кодом страны.</param>
    static void CheckReadingUpdates(ExitInfo sample)
    {
        using var stop = new CancellationTokenSource();
        int pings = 0, lookups = 0;
        var messages = new System.Collections.Generic.List<string>();
        Action<string, string> publish = (code, text) => messages.Add(code + "|" + text);
        var metrics = new ConnectionReadings(18, _ =>
        {
            lookups++;
            return sample;
        }, _ =>
        {
            pings++;
            return 67;
        }, stop.Token);
        metrics.Checked(false);
        metrics.Publish(publish);
        Check(messages.Count == 0 && pings == 0 && lookups == 0, "No stats while offline");
        metrics.Checked(true);
        Check(SpinWait.SpinUntil(() =>
        {
            metrics.Publish(publish);
            return messages.Count == 2;
        }, 4000), "Nonblocking first update");
        Check(messages.Contains("PING|18") && messages.Contains("EXIT_IP|203.0.113.42,NL") &&
            pings == 0 && lookups == 1, "Use original proxy socket timing");
        metrics.Publish(publish);
        Check(messages.Count == 2, "No repeated samples");
        messages.Clear();
        metrics.Checked(true);
        Check(SpinWait.SpinUntil(() =>
        {
            metrics.Publish(publish);
            return messages.Count == 2;
        }, 4000), "Periodic update");
        Check(messages.Contains("PING|67") && pings == 1 && lookups == 2, "Refresh both");
        messages.Clear();
        metrics.Checked(true);
        metrics.Checked(false);
        metrics.Publish(publish);
        Check(messages.Count == 0, "Stale results discarded");
        CheckMissingReadings(stop.Token, publish, messages);
        metrics.Checked(true);
        stop.Cancel();
        metrics.Publish(publish);
        Check(messages.Count == 0, "Stop discards pending readings");
    }

    /// <summary>
    /// Показать отсутствие измерений после ошибки или тайм-аута.
    /// </summary>
    /// <param name="cancel">Сигнал отключения.</param>
    /// <param name="publish">Получатель событий измерения.</param>
    /// <param name="messages">Список фактически опубликованных данных.</param>
    static void CheckMissingReadings(CancellationToken cancel, Action<string, string> publish,
        System.Collections.Generic.List<string> messages)
    {
        var unavailable = new ConnectionReadings(0, _ => throw new IOException(), _ => throw new TimeoutException(), cancel);
        unavailable.Checked(true);
        Check(SpinWait.SpinUntil(() =>
        {
            unavailable.Publish(publish);
            return messages.Count == 2;
        }, 4000), "Optional checks finite");
        Check(messages.Contains("EXIT_IP|-") && messages.Contains("PING|-"), "Local lookup failure");
        messages.Clear();
    }

    /// <summary>
    /// Проверить, что измерение TCP-задержки не отправляет авторизацию или полезную нагрузку.
    /// </summary>
    static void CheckEmptyPing()
    {
        using (var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            server.Start();
            using (var client = new System.Net.Sockets.TcpClient(System.Net.Sockets.AddressFamily.InterNetwork))
            {
                int ms = ProxyTiming.Connect(client, IPAddress.Loopback, ((IPEndPoint)server.LocalEndpoint).Port, CancellationToken.None);
                Check(ms >= 1 && ms < 5000, "Loopback TCP timing");
            }
            using (var socket = server.AcceptTcpClient())
            {
                socket.ReceiveTimeout = 1000;
                Check(socket.GetStream().ReadByte() == -1, "No payload or credentials in TCP ping");
            }
        }
    }

    /// <summary>
    /// Запросить сведения о выходе у локального тестового сервера.
    /// </summary>
    /// <param name="args">Порт, имя сервера и необязательная команда отмены.</param>
    /// <returns>Ноль при получении корректных сведений или единица при сбое.</returns>
    static int LocalTrace(string[] args)
    {
        try
        {
            using (var cancel = new CancellationTokenSource())
            {
                if (args.Length > 3)
                    cancel.CancelAfter(600);
                var url = new Uri("https://127.0.0.1:" + args[1] + "/cdn-cgi/trace");
                var exit = ExitLookup.Fetch(url, args[2], IPAddress.Parse("127.0.0.2"), cancel.Token);
                if (exit == null)
                    return 1;
                Console.Write(exit.Encode());
                return 0;
            }
        }
        catch (Exception ex)
        {
            Console.Write(ex.GetType().Name);
            return 1;
        }
    }

    /// <summary>
    /// Выполнить набор тестов или выбранный вспомогательный сценарий.
    /// </summary>
    /// <param name="args">Аргументы командной строки.</param>
    /// <returns>Код завершения сценария.</returns>
    static int Main(string[] args)
    {
        var result = RunCommand(args);
        if (result.HasValue)
            return result.Value;

        CheckRouting();
        CheckManaged();
        CheckSettings();
        CheckSubscriptions();
        CheckGroups();
        CheckTraffic();
        CheckRouteEditor();
        CheckRegion();
        CheckBrowser();
        CheckReadings();
        if (args.Length == 1 && (args[0] == "--pair-local" || args[0] == "--pair-local-v2"))
            return LocalPair(args[0] == "--pair-local-v2");
        CheckCatalog();
        CheckPair();
        CheckHealth();
        CheckSessionStatus();
        CheckSessionProtocol();
        CheckConnectionService().GetAwaiter().GetResult();
        CheckJournal();
        CheckNetworkTrace();
        Guard.ValidateLayout();
        Check(true, "x64 layouts");
        CheckProfileInputs();
        CheckFullTunnel();
        CheckGuardPolicy();
        Console.WriteLine(checks + " assertions passed. No Windows network settings changed.");
        return 0;
    }

    /// <summary>
    /// Проверить допустимые и ошибочные параметры подключения.
    /// </summary>
    static void CheckProfileInputs()
    {
        foreach (var bad in new[] {"", "127.0.0.1", "localhost", "::1","0.0.0.0","::", "127.1", "127.0.0.01",
            "http://host","example.com:3128", "name:secret@remote","proxy/test","proxy\\test","host\nother",
            "172.30.217.2","[::ffff:127.0.0.1]","ff02::1","239.6.7.8","169.254.1.1","127.999.999.999"})
        {
            Check(Rejected(() => Sample(host: bad)), "Host " + bad);
        }
        foreach (var attempt in new Action[]{()=>Sample("socks"),()=>Sample(port:"0"),()=>Sample(port:"65536"),
            ()=>Sample(port:"1.2"),()=>Sample(user:"a:b"),()=>Sample(password:""),()=>Sample(user:""),
            ()=>Sample(password:"a\rb"),()=>Sample(password:"a\0b")})
        {
            Check(Rejected(attempt), "invalid profile");
        }
        Check(Sample(host: "[2001:db8::1]").Host == "2001:db8::1", "IPv6");
        Check(Sample(host: "PROxy.TeST").Host == "proxy.test", "DNS canonical");
        Check(Sample(host: "Пример.РФ").Host == RouteEntry.Domain("*.пример.рф."), "Shared IDN normalization");
        Check(Sample(host: "gateway").Host == "gateway" && Rejected(() => RouteEntry.Domain("gateway")),
            "A single DNS label is valid only for a proxy server");
        foreach (var host in new[] { "bad-.test", "bad..test", new string('a', 64) + ".test" })
            Check(Rejected(() => Sample(host: host)) && Rejected(() => RouteEntry.Domain(host)),
                "Both inputs reject invalid DNS labels");
    }

    /// <summary>
    /// Проверить настройки полного туннеля для обоих протоколов.
    /// </summary>
    static void CheckFullTunnel()
    {
        var pw = "пример @ \" \\ 🚀 :  ";
        foreach (string scheme in new[] { "http", "https" })
        {
            var profile = Sample(scheme, password: pw);
            var copy = Profile.Decode(profile.Encode());
            Check(profile.User == copy.User && pw == copy.Password && profile.Address == copy.Address, "Credential serialization");
            using (var doc = JsonDocument.Parse(TunnelConfig.Build(profile, IPAddress.Parse("192.0.2.35"))))
            {
                var root = doc.RootElement;
                var inbound = root.GetProperty("inbounds")[0];
                var outbound = root.GetProperty("outbounds")[0];
                var rules = root.GetProperty("route").GetProperty("rules");
                var dns = root.GetProperty("dns").GetProperty("servers")[0];
                Check(root.GetProperty("outbounds").GetArrayLength() == 1 && outbound.GetProperty("type").GetString() == "http",
                    "No direct outbound");
                Check(outbound.GetProperty("server").GetString() == "192.0.2.35", "Pinned IP");
                Check(outbound.GetProperty("password").GetString() == pw &&
                    outbound.GetProperty("username").GetString() == "demo", "Escaping");
                Check(outbound.TryGetProperty("tls", out var tls) == (scheme == "https"), "TLS policy");
                if (scheme == "https")
                    Check(tls.GetProperty("server_name").GetString() == profile.Host && !tls.TryGetProperty("insecure", out _),
                        "Verify server");
                Check(inbound.GetProperty("strict_route").GetBoolean() && inbound.GetProperty("auto_route").GetBoolean(),
                    "Strict route");
                Check(inbound.GetProperty("address").GetArrayLength() == 2, "Dual stack");
                Check(root.GetProperty("log").GetProperty("level").GetString() == "info", "No debug logging");
                Check(dns.GetProperty("type").GetString() == "https" && dns.GetProperty("detour").GetString() == "upstream",
                    "DoH via proxy");
                Check(rules[0].GetProperty("action").GetString() == "hijack-dns" && rules[0].GetProperty("port").GetInt32() == 53,
                    "DNS before UDP");
                Check(rules[1].GetProperty("action").GetString() == "reject" && rules[1].GetProperty("network")[0].GetString() == "udp",
                    "UDP rejected");
                Check(rules[1].GetProperty("no_drop").GetBoolean(), "Reject UDP even in a burst");
                Check(root.GetProperty("dns").GetProperty("rules").EnumerateArray().All(rule =>
                    rule.GetProperty("inbound").GetString() == "tun-in" &&
                    rule.GetProperty("query_type").EnumerateArray().Select(value => value.GetString())
                        .SequenceEqual(new[] { "A", "AAAA" }) &&
                    !rule.TryGetProperty("domain_suffix", out _) && !rule.TryGetProperty("domain", out _)),
                    "Unscoped DNS rules are address-only and contain no built-in sites");
                Check(root.GetProperty("route").GetProperty("final").GetString() == "upstream", "No fallback");
            }
        }
    }

    /// <summary>
    /// Проверить ограничения фильтров для IPv4 и IPv6.
    /// </summary>
    static void CheckGuardPolicy()
    {
        foreach (var addr in new[] { "192.0.2.35", "2001:db8::1" })
        {
            var ip = IPAddress.Parse(addr);
            var rules = Guard.Policy(ip, 3128);
            Check(rules.Count(rule => !rule.Allow) == 2, "Two block rules");
            Check(new[] { Guard.Layer4, Guard.Layer6 }.All(layer =>
                rules.Any(rule => !rule.Allow && rule.Layer == layer && rule.Conditions.Length == 0)),
                "dual stack default deny");
            Check(rules.Where(rule => rule.Allow).All(rule => rule.Conditions.Length > 0), "No broad permit");
            var remote = rules.Single(rule => rule.Conditions.Any(condition => condition.Field == Guard.Peer));
            Check(remote.Conditions.Single(condition => condition.Field == Guard.Protocol).Val.Bits == 6, "Proxy TCP only");
            Check(remote.Conditions.Single(condition => condition.Field == Guard.RemotePort).Val.Bits == 3128, "Proxy port");
            Check(ip.GetAddressBytes().Length == 4 ? remote.Conditions[0].Val.Bits == 0xc0000223 :
                remote.Indirect.SequenceEqual(ip.GetAddressBytes()), "Proxy address encoding");
            Check(rules.All(rule => !rule.Conditions.Any(condition =>
                condition.Field == Guard.RemotePort && condition.Val.Bits == 53)), "No direct DNS rule");
            var tunnel = Guard.TunnelRules(0x100000123UL);
            Check(tunnel.Length == 2 && tunnel.All(tunnelRule => tunnelRule.Conditions.Single().Field == Guard.LocalInterface &&
                BitConverter.ToUInt64(tunnelRule.Indirect, 0) == 0x100000123UL), "Permit tunnel LUID only");
            Check(rules.Concat(tunnel).Select(rule => rule.Number).OrderBy(number => number).SequenceEqual(Enumerable.Range(1, 12)),
                "Recovery covers all filter IDs");
        }
    }
}
