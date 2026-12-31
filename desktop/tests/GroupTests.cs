// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using RelativeProxy.EngineApi;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <remarks>Приёмочные сценарии каталога, групп, приоритетов и переключения серверов.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить, что быстрый платный резерв не опережает первичные проверки и не обходит лимит.
    /// </summary>
    /// <param name="plan">Сеанс с явно заданным платным резервом.</param>
    /// <param name="route">Маршрут видео через два основных сервера.</param>
    static void CheckBackupPriority(SessionPlan plan, ExitRoute route)
    {
        var partial = new Dictionary<string, int> { ["a"] = 0, ["paid"] = 3 };
        Check(plan.Choose(route, partial, null, null, 0).Pending, "Wait for the other primary before a paid backup");
        partial["b"] = 75;
        Check(plan.Choose(route, partial, "paid", null, 0).Selected == "b", "Return to a recovered primary");
        partial.Remove("paid");
        partial["b"] = 0;
        Check(plan.Choose(route, partial, null, null, 0).Pending, "Wait for the selected backup measurement");
        partial["paid"] = 3;
        var blocked = new HashSet<string> { "a", "b" };
        Check(plan.Choose(route, partial, null, blocked, 0).Selected == ExitRoute.Block, "Limits do not trigger failover");
    }

    /// <summary>
    /// Сопоставить типичные подписи и состав, проверить перенос и независимый сброс.
    /// </summary>
    static void CheckGroupAppearance()
    {
        var data = BusinessPlan();
        var group = data.Groups.Single(item => item.Id == "work");
        Check(GroupStyle.For(group).Icon.Id == "briefcase-business", "Title before services");
        group.Name = "Нейросети";
        Check(GroupStyle.For(group).Icon.Id == "sparkles", "AI group");
        group.Name = "Для меня";
        Check(GroupStyle.For(group).Icon.Id == "sparkles", "Majority of services");
        Check(GroupStyle.Automatic("Запрещённые соцсети", new[] { "instagram", "telegram" }, false)
            .Icon.Id == "users", "Whole words in a title");
        Check(GroupStyle.Automatic("mailbox", new[] { "instagram", "telegram" }, false)
            .Icon.Id == "layers", "Tie without substring matches");
        Check(GroupStyle.Automatic("", new[] { "Codex.EXE" }, false).Icon.Id == "sparkles" &&
            GroupStyle.Automatic("", new[] { "www.youtube.com" }, false).Icon.Id == "circle-play" &&
            GroupStyle.Automatic("", new[] { "notyoutube.com" }, false).Icon.Id == "layers", "Apps and domain labels");
        var plan = new SessionPlan(data.Copy());
        group.GroupIcon = "rocket";
        Check(GroupStyle.For(group).Color.Id == "violet", "Manual icon with automatic color");
        group.GroupColor = "mint";
        var transfer = new TransferBundle(data, data.Connections.Select(item => item.Id), true,
            Array.Empty<string>(), false);
        var received = transfer.Settings.Groups.Single(item => item.Id == "work");
        Check(received.GroupIcon == "rocket" && received.GroupColor == "mint" &&
            plan.SameConditions(new SessionPlan(data), group.Id), "RP2 keeps style without changing conditions");
        var chosen = GroupStyle.For(received);
        received.Target = "direct";
        received.Reference = null;
        Check(GroupStyle.For(received) == chosen, "Changing direction preserves style");
        received.GroupIcon = "future-icon";
        Check(GroupStyle.For(received).Icon.Id == "sparkles" && GroupStyle.For(received).Color.Id == "mint",
            "Newer icon falls back independently");
        Check(GroupStyle.For(data.Rest).Icon.Id == "globe", "Rest keeps its own icon");
        var legacy = data.Copy();
        legacy.Single = true;
        legacy.Rest.GroupColor = "mint";
        legacy.BindSavedRoutes();
        Check(!legacy.Single && legacy.Rest.GroupColor == "mint", "Legacy route conversion keeps fallback appearance");
        var options = CatalogDirectory.Seed.Value.Choices(ServiceCatalog.Read(null)).ToDictionary();
        Check(options["youtube"].StartsWith("YouTube") && options["chatgpt"].StartsWith("ChatGPT"),
            "No symbol prefix in the catalog");
    }

    /// <summary>
    /// Создать данные групп с вымышленными ключами, одинаковыми на Windows и Android.
    /// </summary>
    /// <returns>Два VPN, рабочий профиль, банк и независимое прямое правило.</returns>
    static ClientSettings BusinessPlan()
    {
        var data = new ClientSettings { Rest = RouteGroup.Default(false), ActiveId = "paid" };
        foreach (var item in DemoServers())
            data.Connections.Add(new ConnectionRecord
            {
                Id = item.Key,
                Server = item.Value,
                Country = item.Key == "a" ? "DE" : "FI",
                Name = item.Key
            });
        data.Pools.Add(new ServerPool { Id = "europe", Name = "Европа", Members = { "a", "b" } });
        data.Groups.Add(new RouteGroup
        {
            Id = "video",
            Name = "Видео",
            Target = "pool",
            Reference = "europe",
            Items = { new RouteMember("service", "youtube"), new RouteMember("service", "twitch"),
                new RouteMember("windows", "player.exe") }
        });
        data.Groups.Add(new RouteGroup
        {
            Id = "work",
            Name = "Работа",
            Target = "profile",
            Reference = "paid",
            Items = { new RouteMember("service", "chatgpt"), new RouteMember("service", "codex"),
                new RouteMember("domain", "private.files.youtube.com") }
        });
        data.Groups.Add(new RouteGroup
        {
            Id = "bank",
            Name = "Банк",
            Target = "direct",
            AlwaysDirect = true,
            Items = { new RouteMember("windows", "bank.exe") }
        });
        data.Groups.Add(new RouteGroup
        {
            Id = "exception",
            Name = "Исключение",
            Target = "direct",
            Items = { new RouteMember("domain", "files.youtube.com") }
        });
        data.Catalog = Fixture("catalog-v1.json");
        Check(RuleIndex.Resolve(data, _ => null), "No conflicts for shared domains inside one group");
        return data;
    }

    /// <summary>
    /// Перенести Twitch в прямую группу, оставив доставку YouTube и запросы рабочего профиля раздельными.
    /// </summary>
    /// <returns>Назначения для локальной проверки страниц, прямого эфира и чата.</returns>
    static ClientSettings SitePlan()
    {
        var settings = BusinessPlan();
        var video = settings.Groups.Single(group => group.Id == "video");
        video.Items.RemoveAll(member => member.Kind == "service" && member.Name == "twitch");
        settings.Groups.Add(new RouteGroup
        {
            Id = "live",
            Name = "Эфир",
            Target = "direct",
            Items = { new RouteMember("service", "twitch"), new RouteMember("domain", "edge.test"),
                new RouteMember("domain", "delivery.test") }
        });
        return settings;
    }

    /// <summary>
    /// Подтвердить границы каталога, выбор по задержке, разрешённые замены и явную остановку.
    /// </summary>
    static void CheckGroups()
    {
        var data = BusinessPlan();
        var plan = new SessionPlan(data);
        CheckGroupAppearance();
        CheckRulePriority(plan);
        CheckSavedConditions(plan);
        CheckExitRecovery(plan);
        CheckPinnedCountry(data);
        CheckFailureOptions(data);
        CheckCatalogConflicts(data, plan);
        CheckFlowEvents();
        CheckProbeSchedule();
        CheckImmediateStop();
    }

    /// <summary>
    /// Сравнить объявленные и раскрытые условия независимо от названия, порядка и выбранного сервера.
    /// </summary>
    /// <param name="active">Действующий план с группами сервисов и исключениями.</param>
    static void CheckSavedConditions(SessionPlan active)
    {
        var data = active.Settings;
        var edited = data.Copy();
        var video = edited.Groups.Single(group => group.Id == "video");
        video.Items.Reverse();
        video.Name = "Медиа";
        video.Target = "direct";
        video.Reference = null;
        Check(active.SameConditions(new SessionPlan(edited), "video"), "A different exit can still be compared");

        var explicitRule = new RouteMember("domain", "youtu.be");
        video.Items.Add(explicitRule);
        Check(!active.SameConditions(new SessionPlan(edited), "video"),
            "A new manual condition matters even when the service already covered the address");

        var moved = data.Copy();
        moved.Groups.Single(group => group.Id == "exception").Items.Add(explicitRule);
        var overridden = new SessionPlan(moved);
        Check(active.Index.Match(null, "youtu.be").Group.Id == "video" &&
            overridden.Index.Match(null, "youtu.be").Group.Id == "exception" &&
            !active.SameConditions(overridden, "video") && !active.SameConditions(overridden, "exception") &&
            active.SameConditions(overridden, "work"), "A manual override changes both owners of the address");

        var catalog = data.Copy();
        catalog.Catalog = catalog.Catalog.Replace("youtu.be", "new.video.test");
        var revised = new SessionPlan(catalog);
        Check(!active.SameConditions(revised, "video") && active.SameConditions(revised, "work"),
            "Catalog changes only invalidate groups with different effective conditions");

        var mode = data.Copy();
        mode.Single = true;
        var single = new SessionPlan(mode);
        Check(active.SameConditions(single, "bank") && !active.SameConditions(single, ExitRoute.Default) &&
            !active.SameConditions(single, "video") && !single.SameConditions(active, "work"),
            "Only unconditional exceptions retain their scope across modes");
        mode = data.Copy();
        mode.Groups.Single(group => group.Id == "bank").AlwaysDirect = false;
        Check(!active.SameConditions(new SessionPlan(mode), "bank"), "Application priority is part of the rule");
    }

    /// <summary>
    /// Сопоставить результаты с общими примерами приоритетов и пересечений доменов.
    /// </summary>
    /// <param name="plan">Активный план демонстрационного сеанса.</param>
    static void CheckRulePriority(SessionPlan plan)
    {
        using var scenarios = JsonDocument.Parse(Fixture("routes.json"));
        foreach (var test in scenarios.RootElement.EnumerateArray())
        {
            var domain = test.TryGetProperty("domain", out var host) ? host.GetString() : null;
            var app = test.TryGetProperty("windows", out var process) ? process.GetString() : null;
            var result = plan.Index.Match(app, domain);
            Check(result.Group.Id == test.GetProperty("group").GetString(), "Rule " + domain + " " + app);
        }
        Check(plan.Index.Match(null, "chatgpt.com").Services.Count == 2, "Shared domain does not fabricate a service");
    }

    /// <summary>
    /// Проверить переходы видео между серверами и независимость рабочего выхода при сбое.
    /// </summary>
    /// <param name="plan">Активный план демонстрационного сеанса.</param>
    static void CheckExitRecovery(SessionPlan plan)
    {
        var video = plan.Routes.Single(route => route.Id == "video");
        var work = plan.Routes.Single(route => route.Id == "work");
        Check(video.Servers.SequenceEqual(new[] { "a", "b" }) && !video.AllowDirect, "VPN-only selection");
        Check(plan.Estimate("a").Contains("0 ГБ") && plan.Estimate("paid").Contains("около 1 ГБ"), "Cost estimate");
        var latency = new Dictionary<string, int> { ["a"] = 42, ["b"] = 50, ["paid"] = 16 };
        Check(plan.Choose(video, latency, null, null, 0).Selected == "a", "Fastest permitted exit");
        latency["b"] = 41;
        Check(plan.Choose(video, latency, "a", null, 0).Selected == "a", "Small changes do not break a stream");
        latency["a"] = 0;
        Check(plan.Choose(video, latency, "a", null, 0).Selected == "b", "Only authorised alternative");
        latency["b"] = 0;
        Check(plan.Choose(video, latency, "b", null, 0).Selected == "stopped", "No spillover to paid or direct");
        Check(plan.Choose(work, latency, "paid", null, 0).Selected == "paid", "Work unaffected");
        latency["a"] = 28;
        latency["paid"] = 0;
        Check(plan.Choose(video, latency, "b", null, 0).Selected == "a" &&
            plan.Choose(work, latency, "paid", null, 0).Selected == "stopped", "Recovery with paid offline");
    }

    /// <summary>
    /// Проверить общую страну двух сервисов и несовпадение фактического выхода с меткой подписки.
    /// </summary>
    /// <param name="data">Исходные назначения и разрешённые серверы.</param>
    static void CheckPinnedCountry(ClientSettings data)
    {
        var pinned = data.Copy();
        pinned.Pools[0].Country = "FI";
        var fi = new SessionPlan(pinned);
        Check(fi.Routes.Single(route => route.Id == "video").Servers.SequenceEqual(new[] { "b" }), "Country pin");
        Check(fi.Choose(fi.Routes[0], new Dictionary<string, int> { ["b"] = 20 }, null,
            null, 0, new Dictionary<string, string> { ["b"] = "SE" }).Selected == "stopped",
            "Measured country differs from subscription label");
        Check(fi.Index.Match(null, "twitch.tv").Group.Reference == fi.Index.Match(null, "youtube.com").Group.Reference,
            "One country changes two services");
    }

    /// <summary>
    /// Разрешать платный и прямой резервы только по решению пользователя и с учётом лимита.
    /// </summary>
    /// <param name="data">Исходные назначения и разрешённые серверы.</param>
    static void CheckFailureOptions(ClientSettings data)
    {
        var disabled = data.Copy();
        disabled.Groups[0].Disabled = true;
        var skipped = new SessionPlan(disabled);
        Check(skipped.Index.Match(null, "youtube.com").Group.Id == ExitRoute.Default &&
            skipped.Index.Match(null, "private.files.youtube.com").Group.Id == "work",
            "Disabling a group leaves other matches and the default route in force");
        var blocked = data.Copy();
        blocked.Groups[0].Paused = true;
        var denied = new SessionPlan(blocked);
        var video = denied.Routes.Single(route => route.Id == "video");
        Check(denied.Index.Match(null, "youtube.com").Group.Id == video.Id &&
            !video.AllowDirect && video.Servers.Length == 0 &&
            denied.Choose(video, new Dictionary<string, int> { ["a"] = 12 }, null, null, 0).Selected == ExitRoute.Block,
            "A manual block still matches even with a healthy primary");
        var backup = data.Copy();
        backup.Groups[0].Failure = "backup";
        backup.Groups[0].Backup = "paid";
        var fallback = new SessionPlan(backup);
        var fallbackVideo = fallback.Routes.Single(route => route.Id == "video");
        CheckBackupPriority(fallback, fallbackVideo);
        var latency = new Dictionary<string, int> { ["a"] = 0, ["b"] = 0, ["paid"] = 8 };
        Check(fallback.Choose(fallbackVideo, latency, "b", null, 0).Selected == "paid", "Explicit paid backup");
        var capped = new HashSet<string> { "paid" };
        var stopped = fallback.Choose(fallbackVideo, latency, "paid", capped, 0);
        Check(stopped.Selected == "stopped" && stopped.LimitedProfile == "paid", "Cap wins");
        CheckCapRecovery(fallback, latency, capped);
        var direct = data.Copy();
        direct.Groups[0].Failure = "direct";
        var bypass = new SessionPlan(direct);
        Check(bypass.Choose(bypass.Routes[0], latency, "a", null, 0).Selected == "direct", "Explicit direct consent");
        var closedPrimary = new HashSet<string> { "a" };
        Check(bypass.Choose(bypass.Routes[0], latency, "a", closedPrimary, 0).Selected == ExitRoute.Block,
            "Do not switch to direct on exhaustion of the primary");
        Check(fallback.Choose(fallbackVideo, latency, "a", closedPrimary, 0).Selected == ExitRoute.Block,
            "Do not charge a backup when the primary is capped");
    }

    /// <summary>
    /// Вернуть видео на основной выход, не открывая закрытый профиль другим группам.
    /// </summary>
    /// <param name="plan">План с платным резервом.</param>
    /// <param name="before">Результаты до восстановления.</param>
    /// <param name="capped">Закрытый резерв.</param>
    static void CheckCapRecovery(SessionPlan plan, Dictionary<string, int> before, HashSet<string> capped)
    {
        var video = plan.Routes.Single(route => route.Id == "video");
        var work = plan.Routes.Single(route => route.Id == "work");
        var bank = plan.Routes.Single(route => route.Id == "bank");
        var readings = new Dictionary<string, int>(before) { ["a"] = 42 };
        readings.Remove("paid");
        Check(plan.Choose(video, readings, "paid", capped, 0).Selected == "a", "Capped backup permits primary recovery");
        Check(plan.Choose(work, readings, "paid", capped, 0).Selected == ExitRoute.Block, "Shared paid exit stays closed");
        Check(plan.Choose(bank, readings, ExitRoute.Direct, capped, 0).Selected == ExitRoute.Direct, "Independent direct route");
        var stop = plan.Choose(video, before, "paid", capped, 0).WithAccounting(capped);
        var revision = plan.Settings.Revision;
        string message = RouteReport.Encode(video.Id, revision, stop);
        Check(RouteReport.TryRead(message, revision, out string group, out var shown) && group == "video" &&
            shown.AccountingUnavailable && shown.LimitedProfile == "paid" && shown.Reason == stop.Reason, "Storage failure round trip");
        Check(!RouteReport.TryRead(message, "other", out _, out _), "No previous revision");
        Check(RouteReport.TryRead("bank|direct|OK", revision, out _, out _), "Legacy reports still work");
    }

    /// <summary>
    /// Проверить отмену, выбор владельца общего домена и независимость черновика каталога.
    /// </summary>
    /// <param name="data">Исходные назначения и разрешённые серверы.</param>
    /// <param name="plan">Активный план демонстрационного сеанса.</param>
    static void CheckCatalogConflicts(ClientSettings data, SessionPlan plan)
    {
        var moved = data.Copy();
        moved.Groups[3].Items.Add(new RouteMember("service", "twitch"));
        Check(!RuleIndex.Resolve(moved, _ => null), "Cancel duplicate");
        Check(RuleIndex.Resolve(moved, conflict => "exception"), "Resolve duplicate explicitly");
        var movedPlan = new SessionPlan(moved);
        Check(movedPlan.Index.Match(null, "irc-ws.chat.twitch.tv").Group.Id == "exception" &&
            movedPlan.Index.Match(null, "chatgpt.com").Group.Id == "work", "Move service and chat together");
        var split = data.Copy();
        split.Groups[1].Items.RemoveAll(member => member.Name == "codex");
        split.Groups[0].Items.Add(new RouteMember("service", "codex"));
        Check(RuleIndex.Resolve(split, conflict => "work") &&
            new SessionPlan(split).Index.Match(null, "chatgpt.com").Group.Id == "work", "Explicit shared host decision");
        var other = data.Copy();
        other.Catalog = other.Catalog.Replace("\"version\": 1", "\"version\": 2")
            .Replace("youtube-nocookie.com", "new.example");
        Check(CatalogImpact.Compare(data, other).Details.Any(line => line.Contains("new.example")) &&
            ServiceCatalog.Read(data.Catalog).Import(ServiceCatalog.Read(other.Catalog)).Contains("new.example"),
            "Catalog changes identified before save");
        Check(plan.Index.Match(null, "new.example").Group.Id == "default" &&
            new SessionPlan(other).Index.Match(null, "new.example").Group.Id == "video", "Accepted versus draft");
        Check(Rejected(() => ServiceCatalog.Read("{}")), "Bad catalog");
    }

    /// <summary>
    /// Различить ожидание первой пробы и подтверждённый отказ закреплённого выхода.
    /// </summary>
    static void CheckImmediateStop()
    {
        var strict = BusinessPlan();
        strict.Groups[0].Failure = "immediate";
        var strictPlan = new SessionPlan(strict);
        var pending = new Dictionary<string, int>();
        Check(strictPlan.Choose(strictPlan.Routes[0], pending, "a", null, 0).Pending, "No false failure before first probe");
        pending["a"] = 0;
        Check(!strictPlan.Choose(strictPlan.Routes[0], pending, "a", null, 0).Pending, "Failed attempt ends the pending stage");
        pending["b"] = 15;
        pending["paid"] = 10;
        Check(strictPlan.Choose(strictPlan.Routes[0], pending, "a", null, 0).Selected == ExitRoute.Block,
            "Immediate stop holds even if B responds");
        Check(strictPlan.Choose(strictPlan.Routes[1], pending, "paid", null, 0).Selected == "paid", "Work unaffected");
        pending["a"] = 42;
        Check(strictPlan.Choose(strictPlan.Routes[0], pending, "a", null, 0).Selected == "a", "Strict route resumes on A");
    }

    /// <summary>
    /// Большой список одной группы не задерживает другие выходы, включая повторные измерения после сбоя.
    /// </summary>
    static void CheckProbeSchedule()
    {
        var settings = BusinessPlan();
        var single = settings.Copy();
        single.Groups.Clear();
        single.Single = true;
        single.ActiveId = "paid";
        var once = new ProbeSchedule(new SessionPlan(single));
        Check(!once.TakeOrigin(false) && once.TakeOrigin(true) && !once.TakeOrigin(true),
            "At most one country request after a server is confirmed");
        Check(!new ProbeSchedule(new SessionPlan(settings)).TakeOrigin(true),
            "Reuse normal direct probes whenever available");
        for (int index = 0; index < 512; index++)
        {
            string key = "alternative-" + index;
            settings.Connections.Add(new ConnectionRecord { Id = key, Name = key, Server = settings.Connections[0].Server });
            settings.Pools[0].Members.Add(key);
        }
        var schedule = new ProbeSchedule(new SessionPlan(settings));
        var active = new[] { "a", "paid", ExitRoute.Direct };
        var first = schedule.Take(100, 4, Array.Empty<string>(), id => true, id => false).ToArray();
        Check(active.All(first.Contains), "First batch reaches all groups despite a large video pool");
        foreach (var id in first)
            schedule.Complete(id, id != "paid", 100);
        var retry = schedule.Take(109, 2, active, id => true, id => false).ToArray();
        Check(retry.Contains("paid") && !retry.Contains("a"), "Failed group retries before walking the large pool");
        var closed = schedule.Take(121, 6, active, id => id != "paid", id => id == "b").ToArray();
        Check(closed.Contains("a") && !closed.Contains("paid") && !closed.Contains("b"),
            "No expired, capped or already running probes");
        schedule.Forget("paid");
        Check(schedule.Take(121, 4, active, id => true, id => false).Contains("paid"),
            "Paid exit is rechecked when the period reopens");
    }

    /// <summary>
    /// Проверить итоговые значения короткого соединения и повтор начального снимка.
    /// </summary>
    static void CheckFlowEvents()
    {
        var tracker = new ConnectionTracker();
        long bytes = 0;
        int seen = 0;
        void Event(ConnectionEvent connectionEvent, bool reset = false)
        {
            tracker.Receive(new ConnectionEvents { Events = { connectionEvent }, Reset = reset }, (flow, up, down, first) =>
            {
                Check(flow.Group == "video" && flow.Exit == "b" && flow.Domain == "r1.googlevideo.com" &&
                    flow.Application == "player.exe", "Actual outbound chain, no filesystem paths");
                bytes += up + down;
                if (first)
                    seen++;
            });
        }
        var connection = new Connection
        {
            Inbound = "tun-in",
            Outbound = "out-b",
            Domain = "r1.googlevideo.com",
            ChainList = { "out-b", "cap-b", "via-video" },
            ProcessInfo = new ProcessInfo { ProcessPath = @"C:\Demo\Player.exe" }
        };
        Event(new ConnectionEvent { Id = "one", Connection = connection });
        Event(new ConnectionEvent { Id = "one", Type = ConnectionEventType.Update, UplinkDelta = 2, DownlinkDelta = 5 });
        connection.UplinkTotal = 4;
        connection.DownlinkTotal = 100;
        Event(new ConnectionEvent { Id = "one", Type = ConnectionEventType.Closed, Connection = connection });
        Event(new ConnectionEvent { Id = "one", Connection = connection }, true);
        Event(new ConnectionEvent { Id = "two", Type = ConnectionEventType.Closed, Connection = connection });
        Check(bytes == 208 && seen == 2, "Final bytes once even after reset and short close");
    }
}
