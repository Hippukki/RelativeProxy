// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <remarks>Управление несколькими выходами и обмен с локальным тестовым ядром.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Подготовить вымышленные серверы разных типов для сетевых проверок.
    /// </summary>
    /// <returns>Набор тестовых подключений.</returns>
    static Dictionary<string, ServerSpec> DemoServers() => new Dictionary<string, ServerSpec>
    {
        ["a"] = new ServerSpec("vless-tcp", "192.0.2.10", 443, "00000000-0000-4000-8000-000000000001",
            sni: "test.example.org", publicKey: "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA",
            shortId: "0123456789abcdef", fingerprint: "chrome", flow: "xtls-rprx-vision"),
        ["b"] = new ServerSpec("hysteria2", "192.0.2.11", 443, "demo", sni: "test.example.org"),
        ["c"] = new ServerSpec("vless-grpc", "grpc.example.org", 443, "00000000-0000-4000-8000-000000000002",
            sni: "test.example.org", publicKey: "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA",
            shortId: "01", fingerprint: "chrome", serviceName: "demo"),
        ["paid"] = new ServerSpec(Sample())
    };

    /// <summary>
    /// Связать два маршрута с общим профилем, оставив отдельную группу виртуальных серверов.
    /// </summary>
    /// <param name="apps">Включить безусловное исключение приложения.</param>
    /// <returns>Маршруты локального стенда.</returns>
    static ExitRoute[] DemoRoutes(bool apps) => new[]
    {
        new ExitRoute(ExitRoute.Default, Array.Empty<string>(), true),
        new ExitRoute("video", new[] { "a", "b", "c" }, domains: new[] { "media.test", "live.test" }
            .Concat(ServiceCatalog.Read(Fixture("catalog-v1.json")).Get("youtube").Domains).Concat(ServiceCatalog.Read(Fixture("catalog-v1.json")).Get("twitch").Domains)),
        new ExitRoute("work", new[] { "paid" }, domains: new[] { "work.test" }.Concat(ServiceCatalog.Read(Fixture("catalog-v1.json")).Get("chatgpt").Domains)),
        new ExitRoute("shared", new[] { "paid" }, domains: new[] { "other.test" }),
        new ExitRoute("exception", Array.Empty<string>(), true, new[] { "direct.media.test" }),
        new ExitRoute("bank", Array.Empty<string>(), true,
            applications: apps ? new[] { "bank.exe" } : null, alwaysDirect: true)
    };

    /// <summary>
    /// Проверить структуру групп, фильтров и независимых резолверов без настройки системы.
    /// </summary>
    static void CheckManaged()
    {
        var ports = new EnginePorts();
        var servers = DemoServers();
        using var config = JsonDocument.Parse(TunnelConfig.Managed(servers, DemoRoutes(true), ports));
        var root = config.RootElement;
        var api = root.GetProperty("services")[0];
        Check(api.GetProperty("listen").GetString() == "127.0.0.1" &&
            ports.Api != ports.Probe && ports.ApiSecret.Length >= 32 && ports.ApiSecret != ports.ProbeSecret,
            "Private controller and separate probe credential");
        var outs = root.GetProperty("outbounds").EnumerateArray().ToDictionary(element => element.GetProperty("tag").GetString());
        Check(outs["via-video"].GetProperty("outbounds").EnumerateArray().Select(member => member.GetString())
            .SequenceEqual(new[] { "stopped", "cap-a", "cap-b", "cap-c" }), "Video cannot select paid or direct");
        Check(outs["cap-paid"].GetProperty("default").GetString() == "stopped", "Budget closed on startup");
        Check(outs["via-default"].GetProperty("default").GetString() == "direct", "Default direct independent");
        Check(outs["out-c"].GetProperty("transport").GetProperty("type").GetString() == "grpc", "gRPC retained");
        Check(outs["out-b"].GetProperty("type").GetString() == "hysteria2", "Hysteria2 retained");
        var resolvers = root.GetProperty("dns").GetProperty("servers").EnumerateArray()
            .ToDictionary(element => element.GetProperty("tag").GetString());
        Check(!resolvers["bootstrap"].TryGetProperty("detour", out _), "Independent endpoint DNS");
        Check(resolvers["dns-video"].GetProperty("detour").GetString() == "via-video", "Scoped video DNS");
        Check(resolvers["remote"].GetProperty("detour").GetString() == "via-default", "Default DNS follows rest");
        var rules = root.GetProperty("route").GetProperty("rules").EnumerateArray().ToList();
        Check(rules.FindIndex(rule => rule.TryGetProperty("process_path_regex", out _)) <
            rules.FindIndex(rule => rule.TryGetProperty("domain_suffix", out _)), "Bank has priority over domain rules");
        Check(Rejected(() => new ServerSpec("xhttp", "test.example", 443, "demo")), "No conversion of unknown transport");
        Check(Rejected(() => TunnelConfig.Managed(new Dictionary<string, ServerSpec>(), DemoRoutes(true), ports)),
            "No unresolved server references at execution");
        foreach (var reserved in new[] { ExitRoute.Direct, ExitRoute.Block, ExitRoute.Default })
        {
            var invalid = DemoServers();
            invalid.Add(reserved, servers["paid"]);
            Check(Rejected(() => new ExitRoute("video", new[] { reserved })), "Reserved names cannot be profile references");
            Check(Rejected(() => TunnelConfig.Managed(invalid, DemoRoutes(false), ports)),
                "Reserved names cannot create extra selectors");
        }
        CheckDirectProbeScope(ports, rules);
        CheckDirectProbeRetry();
        CheckExitFailureCodes();
        var policy = Guard.ConnectPolicy(Guard.BasePolicy(), 1234);
        Check(policy.Count(rule => !rule.Allow) == 2 && policy.All(rule => rule.Number >= 1 && rule.Number <= 12) &&
            policy.All(rule => rule.Layer == Guard.Connect4 || rule.Layer == Guard.Connect6), "WFP protection and recovery range");
        Check(!policy.Any(rule => rule.Conditions.Any(condition => condition.Field == Guard.Peer)),
            "No endpoint exceptions for other processes");
    }

    /// <summary>
    /// Сохранить только категорию и код отказа контрольного запроса без текста исключения.
    /// </summary>
    static void CheckExitFailureCodes()
    {
        (Exception Error, string Result)[] cases =
        [
            (new TaskCanceledException("private URL"), "timeout"),
            (new HttpRequestException(HttpRequestError.NameResolutionError), "dns"),
            (new HttpRequestException(HttpRequestError.SecureConnectionError), "tls"),
            (new HttpRequestException(HttpRequestError.ProxyTunnelError, "private", null, HttpStatusCode.BadGateway), "proxy,502"),
            (new ExitReading.ResponseError(HttpStatusCode.ServiceUnavailable), "http,503"),
            (new HttpRequestException(HttpRequestError.InvalidResponse), "response"),
            (new HttpRequestException(HttpRequestError.ConnectionError), "transport"),
            (new InvalidOperationException("private"), "other")
        ];
        foreach (var (error, result) in cases)
        {
            var failure = ExitReading.Failed(error);
            Check(!failure.Available && failure.EncodeResult() == result &&
                ExitReading.Decode(0, failure.EncodeResult()).EncodeResult() == result, "Safe exit check result " + result);
        }
        Check(ExitReading.Decode(24, "203.0.113.1,NL").EncodeResult() == "203.0.113.1,NL" &&
            ExitReading.Decode(0, "-").Failure == "other", "Preserve legacy readings and successful exit checks");
        Check(ExitReading.Decode(0, "tls,407").StatusCode == 0 && ExitReading.Decode(0, "http,999").StatusCode == 0 &&
            ExitReading.Decode(0, "private,403").EncodeResult() == "other", "Reject arbitrary exit check fields");
    }

    /// <summary>
    /// Ограничить повторную проверку прямого выхода авторизованным входом и одним контрольным узлом.
    /// </summary>
    /// <param name="ports">Одноразовые реквизиты локального стенда.</param>
    /// <param name="rules">Правила сеанса с прямым выходом.</param>
    static void CheckDirectProbeScope(EnginePorts ports, List<JsonElement> rules)
    {
        var retry = rules.Single(rule => rule.TryGetProperty("auth_user", out var user) &&
            user.GetString() == TunnelConfig.DirectProbeRetry);
        Check(retry.GetProperty("inbound").GetString() == "probe" && retry.GetProperty("port").GetInt32() == 443 &&
            retry.GetProperty("domain").GetString() == "one.one.one.one" &&
            retry.GetProperty("outbound").GetString() == ExitRoute.Direct &&
            retry.GetProperty("override_address").GetString() == TunnelConfig.Resolver,
            "Only the authenticated direct check may retry the same HTTPS host through the resolver address");

        var profile = DemoServers()["paid"];
        var onlyPaid = new[] { new ExitRoute(ExitRoute.Default, new[] { "paid" }) };
        var settings = TunnelConfig.Managed(new Dictionary<string, ServerSpec> { ["paid"] = profile }, onlyPaid, ports);
        bool IsOrigin(JsonElement rule) => rule.TryGetProperty("auth_user", out var user) &&
            user.GetString() == TunnelConfig.OriginProbe;
        Check(!rules.Any(IsOrigin), "No extra origin probe with a direct route");
        using var config = JsonDocument.Parse(settings);
        var origin = config.RootElement.GetProperty("route").GetProperty("rules").EnumerateArray().Single(IsOrigin);
        Check(origin.GetProperty("inbound").GetString() == "probe" && origin.GetProperty("port").GetInt32() == 443 &&
            origin.GetProperty("domain").GetString() == TunnelConfig.TraceHost &&
            origin.GetProperty("outbound").GetString() == ExitRoute.Direct &&
            origin.GetProperty("override_address").GetString() == TunnelConfig.Resolver,
            "The isolated origin probe only reaches the trace service");
        Check(!System.Text.Encoding.UTF8.GetString(TunnelConfig.Test(profile, ports)).Contains(TunnelConfig.OriginProbe),
            "The manual server test must not request the origin");
        foreach (var bytes in new[] { settings, TunnelConfig.Test(profile, ports) })
            Check(!System.Text.Encoding.UTF8.GetString(bytes).Contains(TunnelConfig.DirectProbeRetry),
                "No direct retry in a protected session or a manual server test");
    }

    /// <summary>
    /// Проверить единый срок, отмену и отсутствие прямого запроса после отказа прокси или VPN.
    /// </summary>
    static void CheckDirectProbeRetry()
    {
        var targets = new List<string>();
        var tokens = new List<CancellationToken>();
        var success = ExitReading.ReadTrace(ExitRoute.Direct, CancellationToken.None, (tag, cancel) =>
        {
            targets.Add(tag);
            return Task.FromResult(new byte[] { 1 });
        });
        Check(success.GetAwaiter().GetResult().Single() == 1 && targets.SequenceEqual(new[] { ExitRoute.Direct }),
            "The normal direct check uses only one request");
        targets.Clear();
        var trace = ExitReading.ReadTrace(ExitRoute.Direct, CancellationToken.None, (tag, cancel) =>
        {
            targets.Add(tag);
            tokens.Add(cancel);
            return targets.Count == 1 ? Task.FromException<byte[]>(new HttpRequestException()) :
                Task.FromResult(new byte[] { 1 });
        });
        Check(trace.GetAwaiter().GetResult().Single() == 1 &&
            targets.SequenceEqual(new[] { ExitRoute.Direct, TunnelConfig.DirectProbeRetry }),
            "The failed direct request may retry once without changing exit");
        Check(tokens.Count == 2 && tokens[0].CanBeCanceled && tokens[0] == tokens[1], "Both attempts share one deadline");

        foreach (string target in new[] { "cap-paid", "cap-a", "test", TunnelConfig.OriginProbe, ExitRoute.Direct })
        {
            targets.Clear();
            var failed = ExitReading.ReadTrace(target, CancellationToken.None, (tag, cancel) =>
            {
                targets.Add(tag);
                return Task.FromException<byte[]>(new HttpRequestException());
            });
            Check(failed.Exception?.GetBaseException() is HttpRequestException && targets.First() == target &&
                targets.Count == (target == ExitRoute.Direct ? 2 : 1), "Never probe a different direction");
        }

        using var stop = new CancellationTokenSource();
        targets.Clear();
        var stopped = ExitReading.ReadTrace(ExitRoute.Direct, stop.Token, (tag, cancel) =>
        {
            targets.Add(tag);
            stop.Cancel();
            return Task.FromCanceled<byte[]>(cancel);
        });
        Check(stopped.IsCanceled && targets.Count == 1, "Cancellation prevents the fallback request");
        targets.Clear();
        var refused = ExitReading.ReadTrace(ExitRoute.Direct, CancellationToken.None, (tag, _) =>
        {
            targets.Add(tag);
            return Task.FromException<byte[]>(new ExitReading.ResponseError(HttpStatusCode.Forbidden));
        });
        Check(refused.Exception?.GetBaseException() is ExitReading.ResponseError && targets.Count == 1,
            "An HTTP response still does not trigger a transport retry");
    }
}
