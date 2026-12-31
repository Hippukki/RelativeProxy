// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text;

/// <remarks>Проверки протокола используют потоки в памяти.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить обмен настройками, сообщениями и командой остановки.
    /// </summary>
    static void CheckSessionProtocol()
    {
        CheckTunnelName();
        CheckWorkerSignals();
        var originalProfile = Sample();
        var originalPlan = TrafficPlan.Sample();
        CheckLegacyWorker(originalProfile, originalPlan);
        CheckManagedWorker(originalProfile, originalPlan);
        CheckAssignedRoutes();
        CheckWorkerReports();
    }

    /// <summary>
    /// Проверить выбор свободного имени и одинаковую настройку обоих режимов ядра.
    /// </summary>
    static void CheckTunnelName()
    {
        const string name = TunnelConfig.Adapter;
        Check(TunnelAdapter.ChooseName([]) == name, "Use the default name when available");
        foreach (var state in new[] { OperationalStatus.Down, OperationalStatus.NotPresent })
        {
            string alternate = TunnelAdapter.ChooseName([(name.ToLowerInvariant(), state), (name + "-2", OperationalStatus.Up)]);
            Check(alternate == name + "-3", "Do not touch inactive or occupied adapters");
            using var managed = JsonDocument.Parse(TunnelConfig.Managed(DemoServers(), DemoRoutes(true), new EnginePorts(), alternate));
            using var legacy = JsonDocument.Parse(TunnelConfig.Build(Sample(), IPAddress.Parse("192.0.2.35"), adapterName: alternate));
            foreach (var config in new[] { managed, legacy })
                Check(config.RootElement.GetProperty("inbounds")[0].GetProperty("interface_name").GetString() == alternate,
                    "The worker passes the selected name to the TUN inbound");
        }
        foreach (var state in new[] { OperationalStatus.Up, OperationalStatus.Unknown, OperationalStatus.Dormant })
        {
            try
            {
                TunnelAdapter.ChooseName([(name, OperationalStatus.Down), (name, state)]);
                Check(false, "Do not override an existing tunnel");
            }
            catch (DisplayError error)
            {
                Check(error.Diagnostic.Id == EventId.AdapterBusy, "Report the name conflict before starting the engine");
            }
        }
    }

    /// <summary>
    /// Не снимать защиту при отказе хранения и не передавать браузеру неподтверждённый регион.
    /// </summary>
    static void CheckWorkerSignals()
    {
        using var signalsPipe = new MemoryStream(new[] { SessionProtocol.BrowserOn, SessionProtocol.StorageFailure,
            SessionProtocol.BrowserOff, SessionProtocol.Stop });
        var signals = new WorkerSignals();
        Check(SessionProtocol.ReadStop(signalsPipe, signals.SetBrowser, signals.StopMetered) == SessionProtocol.Stop &&
            signals.StorageFailed && signals.BrowserConnection() == 0, "Storage failure cannot release the network guard");
        signals.SetBrowser(true);
        signals.RoutesReady = false;
        Check(signals.BrowserConnection() == 0, "No regional overrides while the OS path is unconfirmed");
        signals.RoutesReady = true;
        Check(signals.BrowserConnection() > 0, "Browser interest resumes when routes recover");
    }

    /// <summary>
    /// Передать прежние настройки и исключить чтение повреждённых пакетов.
    /// </summary>
    /// <param name="originalProfile">Тестовый профиль.</param>
    /// <param name="originalPlan">Маршруты прежней версии.</param>
    static void CheckLegacyWorker(Profile originalProfile, TrafficPlan originalPlan)
    {
        using var pipe = new MemoryStream();
        SessionProtocol.WriteSettings(pipe, originalProfile, originalPlan);
        var settings = pipe.ToArray();
        pipe.WriteByte(0x44);
        pipe.Position = 0;
        Check(SessionProtocol.TryReadSettings(pipe, out var profile, out var plan), "Read worker settings");
        Check(profile.Encode().SequenceEqual(originalProfile.Encode()), "Worker receives complete profile");
        Check(plan.Encode().SequenceEqual(originalPlan.Encode()), "Worker receives complete ordered plan");
        Check(SessionProtocol.ReadStop(pipe) == SessionProtocol.Stop, "Stop byte follows both frames");
        Check(SessionProtocol.ReadStop(pipe) != SessionProtocol.Stop, "EOF is not an explicit stop");

        using var truncated = new MemoryStream(settings, 0, settings.Length - 1);
        Check(!SessionProtocol.TryReadSettings(truncated, out _, out _), "Truncated plan");
        using var oversized = new MemoryStream(BitConverter.GetBytes(6001));
        Check(!SessionProtocol.TryReadSettings(oversized, out _, out _), "Oversized profile");
        using var badPlan = new MemoryStream(settings);
        badPlan.Position = 4 + originalProfile.Encode().Length;
        badPlan.Write(BitConverter.GetBytes(TrafficPlan.MaxBytes + 1));
        badPlan.Position = 0;
        Check(!SessionProtocol.TryReadSettings(badPlan, out _, out _), "Oversized plan");
    }

    /// <summary>
    /// Передать только востребованные серверы и счётчики, не раскрывая ссылку подписки.
    /// </summary>
    /// <param name="originalProfile">Ручной профиль вне нового маршрута.</param>
    /// <param name="originalPlan">Правила до выбора сервера подписки.</param>
    static void CheckManagedWorker(Profile originalProfile, TrafficPlan originalPlan)
    {
        var source = new SubscriptionRecord
        {
            Name = "Источник", Url = "https://provider.test/hidden-token", Auto = true, SendDeviceId = true
        };
        var snapshot = ClientSettings.Migrate(new[] { new ProfileSlot(2, "Офис") }, _ => originalProfile, 2, originalPlan);
        var vpn = new ConnectionRecord { Name = "Финляндия", Source = source.Id, Server = DemoServers()["b"] };
        snapshot.Subscriptions.Add(source);
        snapshot.Connections.Add(vpn);
        snapshot.ActiveId = vpn.Id;
        using var v2 = new MemoryStream();
        SessionProtocol.WriteSettings(v2, snapshot, new[] { new TrafficSeed { Profile = vpn.Id, Period = 20261201, Used = 8000000000 } });
        v2.WriteByte(SessionProtocol.Stop);
        var packet = v2.ToArray();
        var text = Encoding.UTF8.GetString(packet);
        Check(!text.Contains("hidden-token") && !text.Contains(originalProfile.Password),
            "Worker never receives subscription URL or credentials of unused servers");
        v2.Position = 0;
        Check(SessionProtocol.TryReadSettings(v2, out _, out _, out var applied, out var budgets) &&
            applied.Active.Server.Scheme == "hysteria2" && applied.Connections.Count == 1, "Managed settings through worker pipe");
        var received = applied.Subscriptions.Single();
        Check(received.Url == null && !received.Auto && !received.SendDeviceId &&
            source.Url == "https://provider.test/hidden-token" && source.Auto && source.SendDeviceId,
            "The worker gets no update permissions and the saved subscription keeps its device binding");
        Check(SessionProtocol.ReadStop(v2) == SessionProtocol.Stop, "Control after managed settings");
        Check(budgets.Single().Used == 8000000000L, "64-bit budget independent of settings");
        using var shortPacket = new MemoryStream(packet, 0, packet.Length - 2);
        Check(!SessionProtocol.TryReadSettings(shortPacket, out _, out _, out _, out _), "Truncated managed frame");
        var live = new SessionPlan(applied);
        Check(live.Routes.Any(route => route.DirectOnly) && live.Routes.Any(route => route.Servers.Contains(vpn.Id)),
            "Previous rules follow selected subscription server");
        snapshot.Single = true;
        var simple = new SessionPlan(snapshot);
        Check(simple.Routes.Single().Servers.Single() == vpn.Id && snapshot.Groups.Count == 2,
            "Single mode preserves saved groups");
        snapshot.Subscriptions.Single().Expires = 10;
        Check(simple.Expired(vpn.Id, 10), "Access expires at the boundary");
        snapshot.ActiveId = "removed";
        Check(new SessionPlan(snapshot).Routes.Single().Servers.Length == 0 &&
            !new SessionPlan(snapshot).Routes.Single().AllowDirect, "Missing server never authorizes direct");
    }

    /// <summary>
    /// Проверить независимость назначений после переноса и передачи через рабочий канал.
    /// </summary>
    static void CheckAssignedRoutes()
    {
        var initial = new ClientSettings();
        initial.Put(new ProfileSlot(1, "Прокси"), Sample());
        Check(!initial.NeedsTunnel && initial.ActiveId == null && initial.Rest.Target == "direct",
            "Saving the first proxy does not start using it");
        var settings = BusinessPlan();
        var source = new SubscriptionRecord
        {
            Name = "VPN", Url = "https://provider.test/subscription", Auto = true, SendDeviceId = true
        };
        settings.Subscriptions.Add(source);
        foreach (var server in settings.Connections.Where(item => item.Id != "paid"))
            server.Source = source.Id;
        var work = settings.Groups.Single(group => group.Id == "work");
        work.Target = "active";
        work.Reference = null;
        var video = settings.Groups.Single(group => group.Id == "video");
        video.Target = "profile";
        video.Reference = "a";
        settings.Groups.Add(new RouteGroup
        {
            Name = "Общение", Target = "profile", Reference = "b", Items = { new RouteMember("domain", "social.test") }
        });
        var missing = settings.Copy();
        missing.ActiveId = "removed";
        missing.BindSavedRoutes();
        var blocked = new SessionPlan(missing).Routes.Single(route => route.Id == "work");
        Check(!blocked.AllowDirect && blocked.Servers.Length == 0, "Missing previous selection stays blocked");
        settings.BindSavedRoutes();
        settings.Put(new ProfileSlot(2, "Другой прокси"), Sample());
        settings.BindSavedRoutes();
        Check(work.Reference == "paid" && settings.ActiveId == null && settings.AllGroups.All(group => group.Target != "active"),
            "Migration is idempotent and adding another server changes no assignment");
        using var buffer = new MemoryStream();
        SessionProtocol.WriteSettings(buffer, settings);
        buffer.Position = 0;
        Check(SessionProtocol.TryReadSettings(buffer, out _, out _, out var received, out _), "Independent assignments decoded");
        var plan = new SessionPlan(received);
        ExitRoute Route(string domain) => plan.Routes.Single(route => route.Id == plan.Index.Match(null, domain).Group.Id);
        Check(Route("chatgpt.com").Servers.Single() == "paid" && Route("youtube.com").Servers.Single() == "a" &&
            Route("social.test").Servers.Single() == "b" && Route("other.test").DirectOnly && received.Connections.Count == 3,
            "The worker gets a proxy and two VPN exits simultaneously, with direct default and no unused profiles");
    }

    /// <summary>
    /// Проверить получение событий и обнаружение обрыва до завершающей записи.
    /// </summary>
    static void CheckWorkerReports()
    {
        using var reports = new MemoryStream(Encoding.UTF8.GetBytes("noise\nTRACE|a|b\nSTOPPED|готово\n"));
        var received = new List<string>();
        SessionProtocol.ReadReports(reports, (kind, message) => received.Add(kind + "/" + message));
        Check(received.SequenceEqual(new[] { "TRACE/a|b", "STOPPED/готово" }), "Report framing and UTF-8");
        using var lost = new MemoryStream(Encoding.UTF8.GetBytes("HELD|blocked\n"));
        bool disconnected = false;
        try
        {
            SessionProtocol.ReadReports(lost, (_, _) => { });
        }
        catch (IOException)
        {
            disconnected = true;
        }
        Check(disconnected, "The worker must send a terminal status before closing");
    }
}
