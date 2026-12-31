// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <remarks>Передача правил Desktop в Chrome без реальных профилей и внешней сети.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Сформировать пример из тех же групп, что и у сетевого стенда.
    /// </summary>
    /// <param name="large">Включить большую таблицу доменов для проверки границ кадров.</param>
    /// <param name="catalog">Использовать выпуск B с точными условиями.</param>
    /// <returns>Два независимых региона, прямые исключения и вложенный домен.</returns>
    static string BrowserSample(bool large, bool catalog = false)
    {
        var settings = catalog ? ReleasePlan(BusinessPlan()) : BusinessPlan();
        if (large)
            for (int index = 0; index < 1850; index++)
                settings.Groups[0].Items.Add(new RouteMember("domain", "catalog-" + index + ".large.example"));
        return ProjectBrowser(settings);
    }

    /// <summary>
    /// Три категории из стартового выпуска с более чем тысячей точных хостов.
    /// </summary>
    /// <returns>Пакет с одним подтверждённым регионом и прямым общим маршрутом.</returns>
    static string BrowserCategories()
    {
        var settings = BusinessPlan();
        var video = settings.Groups.Single(group => group.Id == "video");
        settings.Groups.RemoveAll(group => group != video);
        video.Items.Clear();
        foreach (var id in new[] { "category-game-platforms-download", "category-stun", "category-public-tracker" })
            video.Items.Add(new RouteMember("service", id));
        settings.Catalog = null;
        settings.Catalog = CatalogDirectory.Seed.Value.Pin(settings);
        var plan = new SessionPlan(settings);
        Check(plan.Index.Entries.Count() == 1119, "All conditions from the pinned release reach the projection");
        return ProjectBrowser(settings);
    }

    /// <summary>
    /// Соединяет действующие правила и тестовые показания выходов.
    /// </summary>
    /// <param name="settings">Настройки стенда.</param>
    /// <returns>Сообщение Desktop для расширения.</returns>
    static string ProjectBrowser(ClientSettings settings)
    {
        var projection = new BrowserProjection(new SessionPlan(settings));
        var selected = new Dictionary<string, string>
        {
            ["video"] = "a",
            ["work"] = "paid",
            ["bank"] = ExitRoute.Direct,
            ["exception"] = ExitRoute.Direct,
            [ExitRoute.Default] = ExitRoute.Direct
        };
        var readings = new Dictionary<string, ExitReading>
        {
            ["a"] = new ExitReading(36, ExitInfo.Decode("203.0.113.42,NL")),
            ["paid"] = new ExitReading(62, ExitInfo.Decode("203.0.113.43,JP"))
        };
        var japan = SampleJson.Replace("NL", "JP").Replace("113.42", "113.43")
            .Replace("Europe/Amsterdam", "Asia/Tokyo").Replace("52.37", "35.67").Replace("4.895", "139.65");
        return projection.Packet(selected, readings, new Dictionary<string, RegionData>
        {
            ["a"] = SampleRegion(),
            ["paid"] = RegionData.Parse(Encoding.UTF8.GetBytes(japan), readings["paid"].Exit)
        });
    }

    /// <summary>
    /// Проверить границы сообщений, отсутствие секретов, отзыв координат и отключение связи.
    /// </summary>
    static void CheckBrowser()
    {
        CheckBrowserProjection();
        CheckInspectionRequest();
        CheckRelatedDomains();
        if (OperatingSystem.IsWindows()) CheckInspectionPipe().GetAwaiter().GetResult();
        CheckBrowserRegionEvents();
        CheckBrowserSignals();
    }

    /// <summary>
    /// Сравнить опубликованные поля и собрать крупный ответ из кадров Native Messaging.
    /// </summary>
    static void CheckBrowserProjection()
    {
        var message = BrowserSample(false);
        Check(!message.Contains("203.0.") && !message.Contains(".exe") && !message.Contains("proxy.test") &&
            !message.Contains("password") && !message.Contains("demo") && !message.Contains("paid") &&
            !message.Contains("ignored"), "Chrome receives only the browser projection");
        using (var document = JsonDocument.Parse(message))
        {
            var browser = document.RootElement.GetProperty("browser");
            var routes = browser.GetProperty("routes").EnumerateArray().ToArray();
            var outputs = routes.Where(route => route.GetProperty("kind").GetString() is "vpn" or "proxy")
                .Select(route => route.GetProperty("exitIndex").GetInt32());
            Check(outputs.Order().SequenceEqual([0, 1]), "Opaque output numbers are local to the packet");
            var badge = routes.Single(route => route.GetProperty("kind").GetString() == "vpn").GetProperty("badge");
            Check(badge.GetProperty("icon").GetString() == "circle-play" &&
                badge.GetProperty("color").GetString() == "red" &&
                badge.GetProperty("key").GetString().Length == 32, "Chrome receives only public badge fields");
            Check(routes.Single(route => route.GetProperty("kind").GetString() == "proxy")
                .GetProperty("latencyMs").GetInt32() == 62, "Proxy latency is measured on its own output");
            Check(routes.Where(route => route.GetProperty("kind").GetString() == "direct")
                .All(route => !route.TryGetProperty("latencyMs", out _)), "Direct routes have no proxy latency");
            Check(browser.GetProperty("version").GetInt32() == 2 &&
                browser.GetProperty("routes").GetArrayLength() == 4, "No unrelated application rules");
            Check(document.RootElement.GetProperty("state").GetString() == "pending",
                "An older extension must not apply a global region");
        }
        var wide = BrowserSample(true);
        var parts = new BrowserMessage(wide);
        Check(parts.Frames.Length > 1 && parts.Frames.All(frame => frame.Length <= RegionWire.Limit + 4),
            "No Native Messaging frame exceeds the existing limit");
        var refresh = new BrowserMessage(wide.Replace("\"latencyMs\":36", "\"latencyMs\":88"), parts);
        var changed = new BrowserMessage(wide.Replace("Europe/Amsterdam", "Europe/Paris"), refresh);
        Check(refresh.Heartbeat.SequenceEqual(parts.Heartbeat) && !refresh.Frames.Last().SequenceEqual(parts.Frames.Last()),
            "Updated timing keeps the policy of a large message");
        Check(!changed.Heartbeat.SequenceEqual(refresh.Heartbeat), "Region changes invalidate the old batch");
        var merged = new MemoryStream();
        foreach (var frame in parts.Frames)
        {
            using var document = JsonDocument.Parse(frame.AsMemory(4));
            merged.Write(document.RootElement.GetProperty("data").GetBytesFromBase64());
        }
        Check(Encoding.UTF8.GetString(merged.ToArray()) == wide, "Large projection is transferred intact");
    }

    /// <summary>
    /// Проверить обновление и очистку региона без возврата запоздалых результатов после смены выхода.
    /// </summary>
    static void CheckBrowserRegionEvents()
    {
        var browserPlan = BusinessPlan();
        var selected = new Dictionary<string, string>
        {
            ["video"] = "a",
            ["work"] = ExitRoute.Block,
            ["exception"] = ExitRoute.Direct,
            [ExitRoute.Default] = ExitRoute.Direct
        };
        var readings = new Dictionary<string, ExitReading>
        {
            ["a"] = new ExitReading(36, ExitInfo.Decode("203.0.113.42,NL"))
        };
        int generation = 0;
        var requests = new List<string>();
        var waiting = new TaskCompletionSource<byte[]>();
        Task<byte[]> Lookup(string tag, CancellationToken token)
        {
            requests.Add(tag);
            return requests.Count == 1 ? Task.FromResult(Encoding.UTF8.GetBytes(SampleJson)) : waiting.Task;
        }
        using var regions = new BrowserRegions(new SessionPlan(browserPlan), () => generation, Lookup);
        Check(regions.Update(true, 100, selected, readings) == null && requests.Count == 0,
            "No region lookup without a connected browser");
        generation = 1;
        Check(regions.Update(false, 101, selected, readings).Contains("Europe/Amsterdam") &&
            requests.SequenceEqual(new[] { "cap-a" }), "Only active, allowed browser exits receive checks");
        Check(regions.Update(true, 102, selected, readings) == null, "Stable readings do not re-register scripts");
        readings["a"] = new ExitReading(25, readings["a"].Exit);
        Check(regions.Update(true, 103, selected, readings).Contains("\"latencyMs\":25") && requests.Count == 1,
            "Latency change does not cause a new region lookup");
        readings["a"] = new ExitReading(26, ExitInfo.Decode("203.0.113.44,NL"));
        Check(!regions.Update(true, 104, selected, readings).Contains("Europe/Amsterdam"),
            "IP rotation immediately revokes the previous region");
        selected["video"] = ExitRoute.Block;
        Check(regions.Update(true, 105, selected, readings).Contains("blocked"), "Stopped group retains its rule");
        waiting.SetResult(Encoding.UTF8.GetBytes(SampleJson));
        Check(regions.Update(false, 106, selected, readings) == null, "No stale reply after failover");
        generation = 0;
        Check(regions.Update(false, 107, selected, readings) == null, "Disconnect clears region state");
        browserPlan.Groups.Single(group => group.Id == "bank").Items.Add(new RouteMember("windows", "chrome.exe"));
        var direct = new BrowserProjection(new SessionPlan(browserPlan));
        selected["bank"] = ExitRoute.Direct;
        selected["video"] = "a";
        Check(direct.Outputs(selected).Count == 0, "An always-direct browser must not contact GeoJS");
        var packet = direct.Packet(selected, readings, new Dictionary<string, RegionData>());
        Check(!packet.Contains("youtube") && packet.Contains("always"), "Direct application priority removes dormant domains");
    }

    /// <summary>
    /// Исключить передачу URL, пути к программе или второй команды по каналу перехода.
    /// </summary>
    static void CheckInspectionRequest()
    {
        foreach (string value in new[] { "", "video.example", "www.xn--e1afmkfd.xn--p1ai" })
        {
            var frame = RegionWire.Frame("{\"inspect\":\"" + value + "\"}");
            Check(RegionWire.InspectionSite(frame.AsMemory(4)) == value, "Canonical browser request");
        }
        foreach (string value in new[] { "https://example.test", "login@example.test", "example.test/path?a=1",
            "x.example#bookmark", "Example.test", "127.0.0.1", "localhost", "private.localhost", "x..test",
            "x.-host", "x.0", "--worker", "x.y ", new string('a', 64) + ".test", new string('a', 500) })
        {
            var frame = RegionWire.Frame("{\"inspect\":\"" + value + "\"}");
            Check(RegionWire.InspectionSite(frame.AsMemory(4)) == null, "Reject non-domain argument");
        }
        foreach (string body in new[] { "{}", "[]", "{\"inspect\":null}", "{\"inspect\":false}", "{",
            "{\"inspect\":\"a.b\",\"inspect\":\"c.d\"}", "{\"inspect\":\"a.b\",\"path\":\"x\"}" })
            Check(RegionWire.InspectionSite(Encoding.UTF8.GetBytes(body)) == null, "Reject malformed request");
    }

    /// <summary>
    /// Проверить минимальный формат команды и раздельный учёт ответов программ.
    /// </summary>
    static void CheckRelatedDomains()
    {
        static DomainQuery Parse(string body) => DomainQuery.Parse(Encoding.UTF8.GetBytes(body));
        const string lookup = """{"domains":"lookup","site":"shop.test","hosts":["pay.test"]}""";
        const string preview = """{"domains":"preview","site":"shop.test","hosts":["pay.test"],"service":"payments"}""";
        Check(Parse(lookup) is { Preview: false, Hosts: ["pay.test"] } &&
            Parse(preview) is { Preview: true, Service: "payments" }, "Domain queries are explicit");
        foreach (var invalid in new[] {
            lookup.Replace("lookup", "save"), lookup.Replace("pay.test", "https://pay.test/private"),
            lookup.Replace("pay.test", "127.0.0.1"), lookup.Replace("shop.test", "SHOP.test"),
            lookup.Replace("pay.test", "pay.test\",\"pay.test"), preview.Replace("preview", "lookup"),
            preview.Replace("payments", "../data"), preview.Replace("pay.test", "pay.test\",\"more.test"),
            lookup.Replace("]}", "],\"site\":\"other.test\"}"), lookup.Replace("]}", "],\"save\":true}"),
            lookup.Replace("[\"pay.test\"]", "[]"), lookup.Replace("[\"pay.test\"]", "false"),
            JsonSerializer.Serialize(new { domains = "lookup", site = "a.test",
                hosts = Enumerable.Range(0, DomainQuery.Maximum + 1).Select(i => "a" + i + ".test") })
        }) Check(Parse(invalid) == null, "Reject unknown, excessive or unsafe domain request");

        static RouteObservation Seen(string app, string host, string exit) => new(
            new TrafficFlow([ExitRoute.RoutePrefix + "video"], ExitRoute.OutboundPrefix + exit,
                "tun-in", host, "", app));
        var replies = new[] {
            Seen("player.exe", "cdn.test", "first"), Seen("player.exe", "cdn.test", "backup"),
            Seen("other.exe", "cdn.test", "other"), Seen("", "api.test", "hidden"),
            Seen("player.exe", "127.0.0.1", "unknown"), Seen("other.exe", "different.test", "other")
        };
        Check(RouteObservation.Latest(replies, "Player.exe") is [{ Domain: "cdn.test", Exit: "backup" }],
            "The latest actual exit is specific to the application, not just to the host");
        Check(RouteObservation.Latest([], "player.exe").Length == 0, "Empty session has no previous observations");

        var saved = ServiceCatalog.Read(null);
        var catalog = CatalogDirectory.Seed.Value;
        var matches = catalog.FindServices(["js.stripe.com", "m.stripe.network", "notstripe.com", "api.anthropic.com"], saved);
        Check(matches[0]?.Id == "stripe" && matches[1] == matches[0] && matches[2] == null &&
            matches[3]?.Id == "anthropic", "Local service grouping respects label boundaries and excludes categories");
        var test = LimitDirectory(TagA, new()
        {
            ["payments"] = ["domain:pay.test", "domain:shared.test"],
            ["widget"] = ["full:widget.pay.test", "domain:shared.test"],
            ["category-other"] = ["domain:other.test"]
        });
        var result = test.FindServices(["widget.pay.test", "sub.widget.pay.test", "shared.test", "other.test"], saved);
        Check(result[0]?.Id == "widget" && result[1]?.Id == "payments" && result[2] == null && result[3] == null,
            "Exact match over suffix, no ambiguous suggestions or broad categories");
    }

    /// <summary>
    /// Пройти оба направления обмена на отдельном канале без регистрации в Chrome.
    /// </summary>
    /// <returns>Завершение проверки на Windows.</returns>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static async Task CheckInspectionPipe()
    {
        using var timeout = new CancellationTokenSource(10000);
        var token = timeout.Token;
        foreach (bool available in new[] { true, false })
        {
            string name = "RelativeProxy.Test." + Guid.NewGuid().ToString("N");
            using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
                System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous |
                System.IO.Pipes.PipeOptions.CurrentUserOnly);
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", name,
                System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous |
                System.IO.Pipes.PipeOptions.CurrentUserOnly, System.Security.Principal.TokenImpersonationLevel.Identification);
            await Task.WhenAll(server.WaitForConnectionAsync(token), client.ConnectAsync(token));
            Check(RegionWire.Verify(server.SafePipeHandle, true, Environment.ProcessPath) &&
                RegionWire.Verify(client.SafePipeHandle, false, Environment.ProcessPath), "Confirm both pipe peers");
            Check(!RegionWire.Verify(server.SafePipeHandle, true, Environment.ProcessPath + ".invalid"),
                "Reject an unrelated executable");
            string captured = null;
            var response = RegionPublisher.Respond(server, (site, cancel) =>
            {
                captured = site;
                return Task.FromResult(available);
            }, token);
            await client.WriteAsync(RegionWire.Frame("{\"inspect\":\"video.example\"}"), token);
            var result = new byte[1];
            await client.ReadExactlyAsync(result, token);
            await response;
            Check(captured == "video.example" && result[0] == (available ? 1 : 2), "Window navigation reply");
            const string reply = """{"domainResult":{"result":"ok","matches":[null]}}""";
            var lookup = RegionPublisher.Respond(server, (_, _) => throw new InvalidOperationException(), token,
                (query, _) => Task.FromResult(query.Hosts.Single() == "cdn.example" ? reply : ""));
            await client.WriteAsync(RegionWire.Frame(
                """{"domains":"lookup","site":"video.example","hosts":["cdn.example"]}"""), token);
            var responseBytes = new byte[RegionWire.Frame(reply).Length];
            await client.ReadExactlyAsync(responseBytes, token);
            await lookup;
            Check(responseBytes.SequenceEqual(RegionWire.Frame(reply)), "Domain replies use a separate framed response");
        }
    }

    /// <summary>
    /// Отделить изменение интереса расширения к регионам от явной команды отключения.
    /// </summary>
    static void CheckBrowserSignals()
    {
        var signals = new List<bool>();
        using var commands = new MemoryStream(new[] { SessionProtocol.BrowserOn, SessionProtocol.BrowserOff, SessionProtocol.Stop });
        Check(SessionProtocol.ReadStop(commands, signals.Add) == SessionProtocol.Stop &&
            signals.SequenceEqual(new[] { true, false }), "Browser interest does not disconnect the tunnel");
        using var lost = new MemoryStream(new[] { SessionProtocol.BrowserOn });
        Check(SessionProtocol.ReadStop(lost, signals.Add) != SessionProtocol.Stop, "A browser event is never a manual disconnect");
    }
}
