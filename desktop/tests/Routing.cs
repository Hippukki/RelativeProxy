// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <remarks>Проверки маршрутов сопоставляют план и фактическую конфигурацию ядра.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить отклонение ошибочного ввода.
    /// </summary>
    /// <param name="action">Проверяемая операция.</param>
    /// <returns>Истина при ожидаемой ошибке проверки данных.</returns>
    static bool Rejected(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception e) when (e is DisplayError || e is System.IO.IOException || e is System.IO.InvalidDataException || e is DecoderFallbackException)
        {
            return true;
        }
    }

    /// <summary>
    /// Воспроизвести порядок применения правил ядра к тестовому соединению.
    /// </summary>
    /// <param name="root">Конфигурация ядра.</param>
    /// <param name="process">Путь к программе.</param>
    /// <param name="host">Узел назначения.</param>
    /// <param name="network">Транспортный протокол.</param>
    /// <param name="port">Порт назначения.</param>
    /// <param name="cached">Признак адреса из кеша.</param>
    /// <param name="trace">Получатель промежуточных действий.</param>
    /// <param name="protocol">Протокол прикладного уровня.</param>
    /// <returns>Выбранное направление или действие ядра.</returns>
    static string Simulate(JsonElement root, string process, string host, string network = "tcp", int port = 443, bool cached = false,
        Action<string> trace = null, string protocol = "tls")
    {
        var route = root.GetProperty("route");
        bool sniffed = !cached;
        bool Matches(JsonElement rule)
        {
            if (rule.TryGetProperty("rules", out var nested))
                return rule.GetProperty("mode").GetString() == "and" && nested.EnumerateArray().All(Matches);
            return MatchesTransport(rule, process, host, network, port) &&
                MatchesDestination(rule, host, protocol, cached, sniffed);
        }
        foreach (var rule in route.GetProperty("rules").EnumerateArray())
        {
            if (!Matches(rule))
                continue;
            var action = rule.GetProperty("action").GetString();
            if (action == "sniff")
            {
                trace?.Invoke(action);
                sniffed = true;
                continue;
            }
            if (action == "route-options")
            {
                trace?.Invoke(rule.GetProperty("override_address").GetString());
                continue;
            }
            if (action == "route")
                return rule.GetProperty("outbound").GetString();
            return action;
        }
        return route.GetProperty("final").GetString();
    }

    /// <summary>
    /// Проверить одно строковое значение или любой элемент массива JSON.
    /// </summary>
    /// <param name="data">Значение поля конфигурации.</param>
    /// <param name="match">Условие совпадения.</param>
    /// <returns>Истина при наличии совпадения.</returns>
    static bool Any(JsonElement data, Func<string, bool> match) =>
        data.ValueKind == JsonValueKind.String
            ? match(data.GetString())
            : data.EnumerateArray().Any(item => match(item.GetString()));

    /// <summary>
    /// Сопоставить сетевые параметры и программу с условиями правила.
    /// </summary>
    /// <param name="rule">Правило ядра.</param>
    /// <param name="process">Путь к программе.</param>
    /// <param name="host">Узел назначения.</param>
    /// <param name="network">Транспортный протокол.</param>
    /// <param name="port">Порт назначения.</param>
    /// <returns>Истина при выполнении всех указанных ограничений.</returns>
    static bool MatchesTransport(JsonElement rule, string process, string host, string network, int port)
    {
        if (rule.TryGetProperty("network", out var net) && !Any(net, x => x == network))
            return false;
        if (rule.TryGetProperty("port", out var demand) && port != demand.GetInt32())
            return false;
        if (rule.TryGetProperty("ip_cidr", out var address) && address.GetString() != host + "/32")
            return false;
        if (rule.TryGetProperty("process_path_regex", out var patterns) && (process == null || !Any(patterns, x => Regex.IsMatch(process, x))))
            return false;
        return true;
    }

    /// <summary>
    /// Сопоставить известное ядру имя и протокол с доменными условиями.
    /// </summary>
    /// <param name="rule">Правило ядра.</param>
    /// <param name="host">Узел назначения.</param>
    /// <param name="protocol">Распознанный протокол.</param>
    /// <param name="cached">Соединение по адресу из кеша.</param>
    /// <param name="sniffed">Признак доступности имени.</param>
    /// <returns>Истина при выполнении доменных условий.</returns>
    static bool MatchesDestination(JsonElement rule, string host, string protocol, bool cached, bool sniffed)
    {
        if (rule.TryGetProperty("domain_regex", out var regex))
            return (sniffed && Regex.IsMatch(host, regex.GetString())) != rule.GetProperty("invert").GetBoolean();
        if (rule.TryGetProperty("protocol", out var proto) && (!cached || !sniffed || proto.GetString() != protocol))
            return false;
        if (rule.TryGetProperty("domain", out var exact) && (!sniffed || exact.GetString() != host))
            return false;
        return !rule.TryGetProperty("domain_suffix", out var list) || (sniffed && Any(
            list, x => x == host || host.EndsWith("." + x, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Проверить согласованность предпросмотра, настроек ядра и области Chrome.
    /// </summary>
    static void CheckRouting()
    {
        CheckProfileSlots();
        CheckRouteInputs();
        var plan = TrafficPlan.Sample();
        var profile = Sample();
        var ip = IPAddress.Parse("192.0.2.35");
        CheckPlanStorage(plan, profile);
        CheckBrowserScope(plan);
        CheckFullTunnelWithRule(profile, ip);
        CheckMixedRoutes(plan, profile, ip);
        CheckSingleRuleRoutes(profile, ip);
        CheckSharedAddresses(profile, ip);
    }

    /// <summary>
    /// Проверить уникальность названий, ключи и лимит профилей.
    /// </summary>
    static void CheckProfileSlots()
    {
        var old = ProfileSlot.FromTarget("RelativeProxy/Desktop/1", "Вход для одного сервера Relative Proxy Desktop");
        Check(old.Id == 1 && old.Name == "Основной", "Legacy generic credential");
        var second = ProfileSlot.Create(new[] { old }, " Работа ");
        Check(second.Id == 2 && second.Name == "Работа" && second.Target == "RelativeProxy/Desktop/2", "Stable vault keys");
        Check(ProfileSlot.FromTarget(second.Target, "Relative Proxy | " + second.Name).Name == second.Name, "Read title");
        Check(ProfileSlot.Create(new[] { second }, "Другой").Id == 1, "Reuse free slot");
        Check(ProfileSlot.Create(new[] { old, second }, "Дома", 2).Id == 2, "Rename keeps key");
        Check(Rejected(() => ProfileSlot.Create(new[] { old, second }, "РАБОТА")), "Duplicate title");
        foreach (var name in new[] { "", "  ", "abc\0d", new string('a', 29), "a\u202eb" })
            Check(Rejected(() => new ProfileSlot(1, name)), "Invalid profile name");
        foreach (var key in new[] { "Other/Desktop/1", "RelativeProxy/Desktop/0", "RelativeProxy/Desktop/1/child",
            "RelativeProxy/Desktop/65", "RelativeProxy/Desktop/01" })
            Check(ProfileSlot.FromTarget(key, null) == null, "Unrelated vault entry");
        var all = Enumerable.Range(1, ProfileSlot.Limit).Select(n => new ProfileSlot(n, n.ToString())).ToArray();
        Check(Rejected(() => ProfileSlot.Create(all, "Over")), "Do not overwrite a full vault");
    }

    /// <summary>
    /// Проверить нормализацию доменов и имён программ.
    /// </summary>
    static void CheckRouteInputs()
    {
        Check(RouteEntry.Domain("HTTPS://ExAmple.Org:443/path?p=1") == "example.org", "Normalized URL");
        Check(RouteEntry.Domain(" *.ПРИМЕР.РФ. ") == "xn--e1afmkfd.xn--p1ai", "IDN and wildcard");
        Check(RouteEntry.AppName("My App+.EXE") == "my app+.exe", "EXE canonical");
        foreach (string value in new[] { null, "localhost", "a.localhost", "example.com:3128",
            "127.0.0.1", "1.1", "::1", "file:///tmp/x", "foo*.example.org", "-foo.test", "bad-.test",
            "a..test", "*.com", "a*.test", "https://u:pw@test.test", "a b.test", new string('a', 64) + ".test",
            "a.test\nx" })
            Check(Rejected(() => RouteEntry.Domain(value)), "Bad domain " + value);
        foreach (string value in new[] { null, "", ".exe", "c:\\app.exe", "*program.exe",
            "../a.exe", "file", "a.ps1", "a/b.exe", "RelativeProxy.exe", "sing-box.exe", "a\u0001b.exe" })
            Check(Rejected(() => RouteEntry.AppName(value)), "Bad program " + value);
        var app = new RouteEntry(true, true, "a+(test).exe");
        var pattern = RouteEntry.ProcessPattern(app.Name);
        Check(Regex.IsMatch(@"C:\Program Files\App\A+(test).EXE", pattern) && !Regex.IsMatch(@"C:\App\aaaTest.exe", pattern) && !Regex.IsMatch(@"C:\App\za+(test).exe", pattern),
            "Literal path matching");
    }

    /// <summary>
    /// Проверить совместимость формата, ограничения и восстановление плана.
    /// </summary>
    /// <param name="plan">Исходные правила.</param>
    /// <param name="profile">Профиль для проверки разделения маршрутов и данных входа.</param>
    static void CheckPlanStorage(TrafficPlan plan, Profile profile)
    {
        // Версия, режим, число записей в little-endian, затем флаги, длина и имя в UTF-8.
        var savedV1 = new byte[]
        {
            1, 0, 2, 0, 0, 0,
            3, 5, 97, 46, 101, 120, 101, // a.exe через прокси
            0, 4, 97, 46, 99, 111       // a.co напрямую
        };
        var restored = TrafficPlan.Decode(savedV1);
        Check(!restored.DefaultProxy && restored.Match("a.exe", null).Proxy, "Read v1 application rule");
        Check(!restored.Match("a.exe", "a.co").Proxy, "Read v1 domain override");
        Check(restored.Encode().SequenceEqual(savedV1), "Write the existing v1 format");

        var copy = TrafficPlan.Decode(plan.Encode());
        Check(!copy.DefaultProxy && copy.Items.Count == 6 && copy.Split, "Policy round trip");
        Check(!TrafficPlan.Decode(TrafficPlan.All.Encode()).Split, "No implicit direct route");
        Check(copy.Match("chrome.exe", "static.files.example.test").Proxy == false, "Domain exception over app");
        Check(copy.Match("player.exe", "secure.files.example.test").Proxy, "Nested over parent");
        Check(copy.Match(null, "notexample.test") == null, "Suffix is label bound");
        Check(copy.Match("CHROME.EXE", null).Proxy, "Case insensitive app match");
        Check(copy.BrowserDefault && copy.BrowserUsed, "Browser default");
        Check(copy.DomainsByPriority.Select(rule => rule.Name).SequenceEqual(new[]
        {
            "secure.files.example.test", "files.example.test", "example.test", "local.test"
        }), "Rank by label depth and keep the original order at equal depth");
        Check(copy.Match("PLAYER.EXE", "CDN.SECURE.FILES.EXAMPLE.TEST").Proxy, "Nested domain overrides a direct app");
        Check(copy.ProxyForUnknownApp && !copy.AllAppsProxied, "An unidentified app and a known direct app differ");
        Check(Rejected(() => new TrafficPlan(false, Array.Empty<RouteEntry>())), "Prevent empty inclusion mode");
        Check(Rejected(() => new TrafficPlan(true, plan.Items.Append(plan.Items[0].Move()))), "Conflict between lists");
        Check(Rejected(() => new TrafficPlan(true, Enumerable.Range(1, 129).Select(i => new RouteEntry(false, true, "a" + i + ".test")))),
            "Limit enforced");
        var bytes = copy.Encode();
        Check(Rejected(() => TrafficPlan.Decode(bytes.Take(bytes.Length - 1).ToArray())), "Reject truncation");
        Check(Rejected(() => TrafficPlan.Decode(bytes.Append((byte)0).ToArray())), "Reject trailing data");
        foreach (int pos in new[] { 0, 1, 2, 6 })
        {
            var broken = (byte[])bytes.Clone();
            broken[pos] = 255;
            Check(Rejected(() => TrafficPlan.Decode(broken)), "Reject malformed plan");
        }
        Check(Profile.Decode(profile.Encode()).Address == profile.Address && !Encoding.UTF8.GetString(bytes).Contains(profile.Password),
            "No password in policy");
    }

    /// <summary>
    /// Проверить набор доменов и маршрут по умолчанию в сообщении Chrome.
    /// </summary>
    /// <param name="plan">План с правилами браузера и сайтов.</param>
    static void CheckBrowserScope(TrafficPlan plan)
    {
        var mixed = SampleRegion().PacketFor(plan);
        Check(!mixed.Contains(".exe") && !mixed.Contains("203.0.") && mixed.Contains("scoped"), "Only domains sent to Chrome");
        using (var scoped = JsonDocument.Parse(mixed))
        {
            var packet = scoped.RootElement;
            Check(packet.GetProperty("state").GetString() == "scoped", "Scoped state");
            Check(packet.GetProperty("defaultProxy").GetBoolean(), "Browser application rule overrides default");
            Check(packet.GetProperty("domains").EnumerateArray().Select(item => item.GetString())
                .SequenceEqual(new[] { "+example.test", "-files.example.test", "+secure.files.example.test", "-local.test" }),
                "Only signed domains in plan order");
        }
        Check(RegionData.Failed.PacketFor(plan) == RegionWire.Failed, "Do not attach a scope to a failed lookup");
        Check(RegionData.Mismatch.PacketFor(plan) == RegionWire.Mismatch, "Do not attach a scope to an IP mismatch");
        var noChrome = new TrafficPlan(true, new[] { new RouteEntry(true, false, "chrome.exe") });
        Check(!noChrome.BrowserUsed && SampleRegion().PacketFor(noChrome) == RegionWire.Direct, "Direct browser receives no region");
        var many = new TrafficPlan(false, Enumerable.Range(0, 128).Select(i => new RouteEntry(
            false, true, i + "." + new string('a', 60) + "." + new string('b', 60) + "." + new string('c', 60) + "." + new string('d', 60) + ".org")));
        Check(RegionWire.Frame(SampleRegion().PacketFor(many)).Length <= RegionWire.Limit + 4, "Max policy within native limit");
    }

    /// <summary>
    /// Проверить, что избыточное правило не меняет полный туннель.
    /// </summary>
    /// <param name="profile">Тестовый профиль.</param>
    /// <param name="ip">Адрес прокси.</param>
    static void CheckFullTunnelWithRule(Profile profile, IPAddress ip)
    {
        var singleRoute = new TrafficPlan(true, new[] { new RouteEntry(false, true, "one.test") });
        Check(!singleRoute.Split && SampleRegion().PacketFor(singleRoute) == SampleRegion().Packet,
            "A redundant proxy domain leaves the full tunnel and Chrome region unscoped");
        Check(TunnelConfig.Build(profile, ip, singleRoute).SequenceEqual(TunnelConfig.Build(profile, ip)),
            "Redundant domain rules leave full-tunnel DNS unchanged");
    }

    /// <summary>
    /// Сопоставить конфигурацию ядра и предпросмотр при обоих маршрутах по умолчанию.
    /// </summary>
    /// <param name="plan">План с вложенными доменными исключениями.</param>
    /// <param name="profile">Тестовый профиль.</param>
    /// <param name="ip">Адрес прокси.</param>
    static void CheckMixedRoutes(TrafficPlan plan, Profile profile, IPAddress ip)
    {
        foreach (bool defaultProxy in new[] { true, false })
        {
            var sample = new TrafficPlan(defaultProxy, plan.Items.Reverse());
            using var doc = JsonDocument.Parse(TunnelConfig.Build(profile, ip, sample));
            var root = doc.RootElement;
            Check(root.GetProperty("outbounds")[1].GetProperty("type").GetString() == "direct", "Direct outbound exists");
            Check(root.GetProperty("dns").GetProperty("servers")[0].GetProperty("detour").GetString() == "upstream",
                "DNS through proxy");
            Check(root.GetProperty("dns").GetProperty("rules")[0].GetProperty("domain_suffix").GetArrayLength() == 4,
                "Only declared DNS domains");
            Check(Simulate(root, null, "1.1.1.1") == "upstream" && Simulate(root, "RelativeProxy.exe", "local.test") == "upstream",
                "Health checks pinned to proxy");
            Check(Simulate(root, "player.exe", "x", "udp", 53) == "hijack-dns" && Simulate(root, "player.exe", "x", "tcp", 53) == "hijack-dns",
                "DNS first");
            Check(Simulate(root, null, "x") == "upstream", "PID failure defaults to proxy for protected apps");
            Check(Simulate(root, "chrome.exe", "unknown.test", "udp") == "reject", "CONNECT cannot forward arbitrary UDP");
            Check(Simulate(root, "player.exe", "unknown.test", "udp", 3000) == "direct", "Direct app UDP");
            foreach (string program in new[] { "chrome.exe", "player.exe", "unlisted.exe", "altchrome.exe", "CHROME.EXE" })
                foreach (string host in new[] { "example.test", "cdn.example.test", "files.example.test",
                    "secure.files.example.test", "child.secure.files.example.test", "notexample.test", "local.test", "no.test" })
                    foreach (bool cached in new[] { true, false })
                    {
                        bool proxied = sample.Match(program, host)?.Proxy ?? defaultProxy;
                        var path = @"C:\Program Files\Vendor\" + program;
                        var actual = Simulate(root, path, host, "tcp", 443, cached);
                        Check(actual == (proxied ? "upstream" : "direct"), "Core vs preview " + program + " " + host);
                        Check(Simulate(root, path, host, "udp", 443, cached) == (proxied ? "reject" : "direct"),
                            "QUIC route " + program + " " + host);
                    }
        }
    }

    /// <summary>
    /// Проверить планы с одним правилом и фильтры раздельной маршрутизации.
    /// </summary>
    /// <param name="profile">Тестовый профиль.</param>
    /// <param name="ip">Адрес прокси.</param>
    static void CheckSingleRuleRoutes(Profile profile, IPAddress ip)
    {
        var appsOnly = new TrafficPlan(true, new[] { new RouteEntry(true, false, "chat.exe") });
        using (var doc = JsonDocument.Parse(TunnelConfig.Build(profile, ip, appsOnly)))
        {
            Check(!doc.RootElement.GetProperty("dns").TryGetProperty("rules", out _) && Simulate(doc.RootElement, "chat.exe", "abc") == "direct",
                "App only mode, no synthetic DNS");
        }
        var sitesOnly = new TrafficPlan(false, new[] { new RouteEntry(false, true, "work.test") });
        using (var doc = JsonDocument.Parse(TunnelConfig.Build(profile, ip, sitesOnly)))
        {
            Check(Simulate(doc.RootElement, null, "work.test") == "upstream" && Simulate(doc.RootElement, null, "news.test") == "direct",
                "Domain-only inclusion");
        }
        var policy = Guard.SplitPolicy(ip, 8443, 42);
        Check(policy.Length == 12 && policy.All(x => x.Layer == Guard.Connect4 || x.Layer == Guard.Connect6),
            "Split uses ALE connect filters");
        Check(policy.Count(x => !x.Allow) == 2 && policy.Where(x => x.Allow).All(x => x.Conditions.Length > 0),
            "Deny physical by default");
    }

    /// <summary>
    /// Проверить приоритет имён при общем и кешированном IP.
    /// </summary>
    /// <param name="profile">Профиль прокси.</param>
    /// <param name="ip">IP-адрес прокси.</param>
    static void CheckSharedAddresses(Profile profile, IPAddress ip)
    {
        var directVideo = new RouteEntry(false, false, "twitch.tv");
        var cases = new[]{
            new TrafficPlan(true,new[]{directVideo}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(false,true,"chatgpt.com")}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(false,false,"mail.google.com")}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(false,false,"google.com"),
                new RouteEntry(false,true,"accounts.google.com")}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(false,false,"chatgpt.com"),
                new RouteEntry(false,true,"ws.chatgpt.com"),new RouteEntry(false,false,"auth.openai.com")}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(true,false,"chrome.exe")}),
            new TrafficPlan(false,new[]{directVideo,new RouteEntry(false,true,"openai.com")}),
            new TrafficPlan(true,new[]{directVideo,new RouteEntry(false,true,"private.example"),
                new RouteEntry(false,false,"files.private.example")})
        };
        foreach (var plan in cases)
        {
            using var doc = JsonDocument.Parse(TunnelConfig.Build(profile, ip, plan));
            var root = doc.RootElement;
            var dns = root.GetProperty("dns");
            Check(!dns.TryGetProperty("reverse_mapping", out _), "Never classify a shared IP by its last DNS answer");
            var select = dns.GetProperty("rules")[0];
            var names = select.GetProperty("domain_suffix").EnumerateArray().Select(x => x.GetString()).ToArray();
            Check(select.GetProperty("query_type").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "A", "AAAA" }) &&
                select.GetProperty("rewrite_ttl").GetInt32() == 1, "Only short-lived address records are synthesized");
            bool preserve = plan.DefaultProxy && plan.Items.All(x => !x.App || x.Proxy);
            var explicitNames = plan.Items.Where(rule => !rule.App).Select(rule => rule.Name);
            Check(names.Order().SequenceEqual(explicitNames.Order()), "Only user domains are listed");
            var rules = dns.GetProperty("rules").EnumerateArray().ToArray();
            Check(rules.Any(rule => rule.GetProperty("action").GetString() == "evaluate") == preserve,
                "Preserve public DNS names only when unlisted traffic cannot go direct");
            var overrides = root.GetProperty("route").GetProperty("rules").EnumerateArray()
                .Where(rule => rule.TryGetProperty("override_address", out _))
                .Select(rule => rule.GetProperty("override_address").GetString());
            Check(overrides.Order().SequenceEqual(plan.Items.Where(rule => !rule.App && rule.Proxy)
                .Select(rule => rule.Name).Order()), "No built-in CONNECT overrides");
            foreach (var host in new[]{"twitch.tv","video.twitch.tv","mail.google.com","accounts.google.com","notmail.google.com","mail.google.com.example","chatgpt.com","ws.chatgpt.com","auth.openai.com",
                "cdn.oaistatic.com","files.oaiusercontent.com","2ip.ru","notchatgpt.com","chatgpt.com.example",
                "nottwitch.tv","twitch.tv.example","private.example","files.private.example"})
            {
                bool through = plan.Match("chrome.exe", host)?.Proxy ?? plan.DefaultProxy;
                bool known = preserve || names.Any(name => host == name || host.EndsWith("." + name, StringComparison.Ordinal));
                foreach (bool cached in new[] { false, true })
                {
                    if (!known && !cached)
                        continue;
                    var trace = new System.Collections.Generic.List<string>();
                    Check(Simulate(root, "chrome.exe", host, cached: cached, trace: trace.Add) == (through ? "upstream" : "direct"),
                        "Respect site, app and default routes for " + host);
                    Check(trace.Contains("sniff") == cached, "Never re-sniff known DNS name " + host);
                    Check(trace.Where(s => s != "sniff").All(s => through && s == host && cached), "No cross-host rewrite " + host);
                    var explicitProxy = plan.Items.Any(rule => !rule.App && rule.Proxy && rule.Name == host);
                    Check(trace.Contains(host) == (cached && explicitProxy), "Exact cached override " + host);
                    Check(Simulate(root, "chrome.exe", host, "udp", 443, cached) == (through ? "reject" : "direct"),
                        "No proxied QUIC leak " + host);
                }
            }
            foreach (int port in new[] { 80, 443, 8443 })
            {
                var trace = new System.Collections.Generic.List<string>();
                Simulate(root, "chrome.exe", "chatgpt.com", "tcp", port, true, trace.Add, port == 443 ? "http" : "tls");
                Check(!trace.Contains("chatgpt.com"), "No rewrite for non-TLS or other ports");
            }
        }
    }
}
