// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>
/// Автономные испытания смены каталога и принятых маршрутов.
/// </summary>
internal partial class Runner
{
    /// <summary>
    /// Первая версия тестового выпуска.
    /// </summary>
    const string TagA = "20990101000000";

    /// <summary>
    /// Следующая версия с изменённой доставкой видео.
    /// </summary>
    const string TagB = "20990102000000";

    /// <summary>
    /// Подменяет ответы публичного источника без изменения проверок клиента.
    /// </summary>
    /// <param name="tag">Тестовая версия.</param>
    /// <param name="bytes">Данные выпуска.</param>
    /// <returns>Локальные ответы API, файла и его суммы.</returns>
    static Func<string, int, byte[]> LocalRelease(string tag, byte[] bytes)
    {
        const string name = "dlc.dat_plain.yml";
        var root = "https://github.com/v2fly/domain-list-community/releases/download/" + tag + "/";
        var digest = V2FlyRelease.Digest(bytes);
        var files = new Dictionary<string, byte[]>
        {
            [name] = bytes,
            [name + ".sha256sum"] = Encoding.ASCII.GetBytes(digest + "  " + name + "\n")
        };
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = tag,
            draft = false,
            prerelease = false,
            assets = files.Select(pair => new
            {
                name = pair.Key,
                size = pair.Value.Length,
                browser_download_url = root + pair.Key,
                digest = "sha256:" + V2FlyRelease.Digest(pair.Value)
            })
        });
        return (url, limit) =>
        {
            var response = url == CatalogDownload.Latest ? manifest : files[url.Substring(root.Length)];
            if (response.Length > limit)
                throw new InvalidDataException();
            return response;
        };
    }

    /// <summary>
    /// Готовит закреплённые условия для испытаний с реальным ядром.
    /// </summary>
    /// <param name="draft">Исходные группы.</param>
    /// <returns>Настройки после согласования.</returns>
    static ClientSettings ReleasePlan(ClientSettings draft)
    {
        var file = Encoding.UTF8.GetBytes(Fixture("v2fly-b.yml"));
        var release = new V2FlyRelease(TagB, file, V2FlyRelease.Digest(file));
        draft.Catalog = new CatalogDirectory(release).Propose(draft).Build();
        return draft;
    }

    /// <summary>
    /// Проверяет реальный объём и переходы на двух меньших выпусках.
    /// </summary>
    static void CheckCatalog()
    {
        long initial = GC.GetTotalMemory(true);
        var timer = Stopwatch.StartNew();
        var builtIn = CatalogDirectory.Seed.Value;
        var choices = builtIn.Choices(ServiceCatalog.Read(null)).ToArray();
        timer.Stop();
        Console.WriteLine($"V2Fly .NET {builtIn.Release.Tag}: {builtIn.Release.Sets.Count} sets, " +
            $"{builtIn.Release.Sets.Values.Sum(entry => entry.Count)} conditions, {timer.ElapsedMilliseconds} ms, " +
            $"{GC.GetTotalMemory(true) - initial} retained managed bytes incl. search");
        Check(choices.Length > 1500 && choices.Any(pair => pair.Value.Contains("npm")), "Whole release, including GitHub warning");
        var github = builtIn.Release.Rules(builtIn.Release.Sets["github"]).ToArray();
        Check(github.Contains("domain:npmjs.org") && github.Any(rule => rule.StartsWith("full:")), "Compiled GitHub includes npm");
        Check(builtIn.Release.Sets["openai"].Unsupported > 0, "Incompatible expressions are visible before selection");
        Check(choices.Any(pair => pair.Value.Contains("категория")), "Categories are distinct");
        var ads = builtIn.Release.Rules(builtIn.Release.Sets["category-ads"]).ToArray();
        Check(ads.Contains("domain:ads.youtube.com") && !ads.Contains("domain:youtube.com"),
            "The compiled category includes the filtered entry only");
        var old = BusinessPlan();
        old.Catalog = ServiceCatalog.Migrate(old);
        Check(ServiceCatalog.Read(old.Catalog).Services.Length == 4 && ServiceCatalog.Migrate(old) == old.Catalog,
            "Pin only previously assigned factory definitions, exactly once");
        old.Catalog = Fixture("catalog-v1.json").Replace("youtube-nocookie.com", "custom.test");
        Check(ServiceCatalog.Migrate(old) == old.Catalog, "Never discard user-defined sets");
        CheckUpdateLimit(builtIn);
        var folder = Directory.CreateTempSubdirectory("rp-catalog-");
        try
        { CheckReleaseTransaction(folder.FullName); }
        finally { folder.Delete(true); }
    }

    /// <summary>
    /// Проверяет лимит при росте и сокращении частичного набора на данных стартового выпуска.
    /// </summary>
    /// <param name="current">Встроенный каталог с частичным набором Google.</param>
    static void CheckUpdateLimit(CatalogDirectory current)
    {
        var ids = new[] { "apple", "category-ecommerce", "adobe", "google" };
        var release = current.Release;
        var earlier = ids.ToDictionary(id => id, id => release.Rules(release.Sets[id]).Skip(1).ToList());
        earlier["google"].Add("regexp:^fixture$");
        var data = new ClientSettings { Rest = RouteGroup.Default(false) };
        data.Groups.Add(new RouteGroup
        {
            Id = "sites",
            Name = "Сайты",
            Target = "direct",
            Items = ids.Select(id => new RouteMember("service", id)).ToList()
        });
        data.Catalog = LimitDirectory(TagA, earlier).Pin(data);
        var original = data.Catalog;
        Check(ServiceCatalog.Read(original).Services.Sum(service => service.Count) == 4093, "Four pinned sets before update");

        var update = current.Propose(data);
        Check(update.HasComplete && update.HasPartial && update.Notice != null, "Both choices reach the review");
        var selected = update.Build();
        var complete = ServiceCatalog.Read(selected);
        Check(complete.Services.Sum(service => service.Count) == ClientSettings.MaxRules &&
            complete.Get("google").Release == TagA && complete.Get("apple").Release == release.Tag,
            "The complete sets and the old Google definition fit exactly");
        var draft = data.Copy();
        draft.Catalog = selected;
        var impact = CatalogImpact.Compare(data, draft);
        Check(impact.Added == 3 && impact.Removed == 0, "Review opens with only the three complete additions");
        Check(Rejected(() => update.Build(true)), "Adding the partial update exceeds the limit by one");
        Check(update.Build() == selected && data.Catalog == original, "Retry leaves the original intact");

        // При сокращении частичного набора допустим только совместный вариант.
        for (int index = 0; index < 4; index++)
            earlier["apple"].Add("domain:extra" + index + ".test");
        earlier["google"].RemoveAt(0);
        var shrinking = LimitDirectory(TagB, earlier).Propose(data);
        Check(Rejected(() => shrinking.Build()), "The old partial set also counts toward the limit");
        var combined = ServiceCatalog.Read(shrinking.Build(true));
        Check(combined.Services.Sum(service => service.Count) == ClientSettings.MaxRules &&
            combined.Get("google").Release == TagB && combined.Get("adobe").Release == TagA &&
            data.Catalog == original, "A smaller partial set can make the complete selection fit");
    }

    /// <summary>
    /// Создаёт локальный выпуск без копии адресов из поставки в исходниках теста.
    /// </summary>
    /// <param name="tag">Версия.</param>
    /// <param name="sets">Условия из проверенного снимка.</param>
    /// <returns>Каталог для сравнения у порога размера.</returns>
    static CatalogDirectory LimitDirectory(string tag, Dictionary<string, List<string>> sets)
    {
        var lines = new List<string> { "lists:" };
        foreach (var pair in sets)
        {
            lines.Add("  - name: \"" + pair.Key + "\"");
            lines.Add("    length: " + pair.Value.Count);
            lines.Add("    rules:");
            lines.AddRange(pair.Value.Select(rule => "      - \"" + rule + "\""));
        }
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", lines));
        return new CatalogDirectory(new V2FlyRelease(tag, bytes, V2FlyRelease.Digest(bytes)));
    }

    /// <summary>
    /// Проверяет планирование, отказ и выбор нового набора.
    /// </summary>
    /// <param name="folder">Изолированное хранилище теста.</param>
    static void CheckReleaseTransaction(string folder)
    {
        var first = Encoding.UTF8.GetBytes(Fixture("v2fly-a.yml"));
        var second = Encoding.UTF8.GetBytes(Fixture("v2fly-b.yml"));
        var sourceA = LocalRelease(TagA, first);
        var sourceB = LocalRelease(TagB, second);
        var store = new CatalogStore(folder);
        const long now = 1800000000;
        Check(store.Directory == CatalogDirectory.Seed.Value, "Offline seed");
        store.Check(now - 7200, false, (_, _) => throw new IOException("Offline"));
        Check(store.Success == 0 && store.Directory == CatalogDirectory.Seed.Value, "Offline check retains seed");
        store.Configure(false);
        Check(!store.Check(now, false, sourceA), "Automatic checks disabled");
        Check(store.Check(now, true, sourceA) && store.Directory.Release.Tag == TagA, "Manual download of A");
        store.Configure(true);
        Check(!store.Check(now + 600, false, sourceB), "No background checks within a day");
        var data = BusinessPlan();
        data.Rest = RouteGroup.Default(true);
        var legacy = data.Catalog;
        var migration = store.Directory.Propose(data);
        var notes = migration.Notes;
        data.Catalog = migration.Build();
        Check(notes.Count == 2 && notes.All(note => note.Contains("OpenAI")), "Keep separate ChatGPT and Codex");
        Check(ServiceCatalog.Read(legacy).Get("codex").Domains.SequenceEqual(ServiceCatalog.Read(data.Catalog).Get("codex").Domains),
            "No new OpenAI binding on migration");
        Check(store.Directory.Pin(data) == data.Catalog && store.Directory.Propose(data).Build() == data.Catalog, "Idempotent binding");
        data.Groups[0].Items.Add(new RouteMember("service", "disappears"));
        data.Groups[0].Items.Add(new RouteMember("service", "partial"));
        data.Catalog = store.Directory.Pin(data);
        var partial = BusinessPlan();
        partial.Groups.RemoveAll(group => group.Id != "video");
        partial.Groups[0].Items.Clear();
        partial.Groups[0].Items.Add(new RouteMember("service", "partial-video"));
        partial.Catalog = store.Directory.Pin(partial);
        var running = new SessionPlan(data);
        Check(store.Check(now + 90000, false, sourceB) && store.Directory.Release.Tag == TagB, "Catch up on B");
        Check(running.Index.Match(null, "old.delivery.test").Group.Id == "video" &&
            running.Index.Match(null, "new.delivery.test").Group.Id == "default", "A until consent");
        var candidate = data.Copy();
        var update = store.Directory.Propose(data);
        candidate.Catalog = update.Build();
        CheckPartialUpdate(store, partial);
        CheckBrowserFallback(data, candidate);
        Check(update.Notes.Count == 4 && store.Notice(data) != null, "Removed and unsupported keep A");
        Check(CatalogImpact.Compare(data, candidate).Details.Any(line => line.Contains("old.delivery.test") &&
            line.Contains("платный прокси") && line.Contains("потеря покрытия")), "Explain paid fallback");
        store.Configure(dismiss: TagB);
        Check(store.Notice(data) == null && new SessionPlan(data).Index.Match(null, "old.delivery.test").Group.Id == "video",
            "Dismissal does not apply the draft");
        Check(store.Directory.Choices(ServiceCatalog.Read(data.Catalog)).Any(pair => pair.Key == "new-player"), "B searchable");
        candidate.Groups[0].Items.Add(new RouteMember("service", "new-player"));
        candidate.Catalog = store.Directory.Pin(candidate);
        CheckCatalogRoutes(candidate);
        CheckCatalogRollback(data, candidate);
        CheckConflictingServices(store.Directory);
        CheckCacheRecovery(folder, store, sourceB, now + 90000);
    }

    /// <summary>
    /// Сопоставляет предупреждение с инспектором, родительским доменом и безусловным исключением.
    /// </summary>
    /// <param name="first">Выпуск A.</param>
    /// <param name="second">Выпуск B без прежнего хоста.</param>
    static void CheckBrowserFallback(ClientSettings first, ClientSettings second)
    {
        var before = first.Copy();
        before.Rest = RouteGroup.Default(false);
        var work = before.Groups.Single(group => group.Id == "work");
        work.Items.Add(new RouteMember("windows", "chrome.exe"));
        var after = before.Copy();
        after.Catalog = second.Catalog;
        var impact = CatalogImpact.Compare(before, after);
        Check(impact.Summary.Any(line => line.Contains("chrome.exe") && line.Contains("платный прокси")) &&
            impact.Summary.Any(line => line.Contains("old.delivery.test") && line.Contains("напрямую")),
            "The same address can use the paid browser or the direct fallback");
        Check(impact.Details.Any(line => line.Contains("Всегда напрямую")) &&
            !impact.Summary.Any(line => line.Contains("bank.exe")), "Bank does not inherit the browser fallback");

        CheckBrowserPolicy(before, true);
        CheckBrowserPolicy(after, false);
        after.Groups.Single(group => group.Id == "exception").Items.Add(new RouteMember("domain", "delivery.test"));
        var covered = CatalogImpact.Compare(before, after);
        Check(covered.Details.Any(line => line.Contains("old.delivery.test") && line.Contains("Исключение") &&
            !line.Contains("потеря покрытия")), "A matching parent has priority over the application");
    }

    /// <summary>
    /// Проверяет реальную проекцию браузера и приоритет правил ядра для одного и того же снимка.
    /// </summary>
    /// <param name="data">Снимок для проверки.</param>
    /// <param name="listed">Хост ещё входит в сервис.</param>
    static void CheckBrowserPolicy(ClientSettings data, bool listed)
    {
        const string host = "old.delivery.test";
        var plan = new SessionPlan(data);
        Check(plan.Index.Match("chrome.exe", host).Group.Id == (listed ? "video" : "work"), "Inspector for Chrome");
        Check(plan.Index.Match("other.exe", host).Group.Id == (listed ? "video" : ExitRoute.Default), "Other process");
        Check(plan.Index.Match("bank.exe", host).Group.AlwaysDirect, "Always direct overrides both releases");

        using var config = JsonDocument.Parse(TunnelConfig.Managed(plan.Servers, plan.Routes, new EnginePorts()));
        var route = config.RootElement.GetProperty("route");
        var rules = route.GetProperty("rules").EnumerateArray().Where(rule =>
            rule.GetProperty("action").GetString() == "route").ToArray();
        int browser = Array.FindIndex(rules, rule => rule.TryGetProperty("process_path_regex", out var names) &&
            names.EnumerateArray().Any(name => name.GetString() == RouteEntry.ProcessPattern("chrome.exe")));
        int domain = Array.FindIndex(rules, rule => rule.TryGetProperty("domain_suffix", out var names) &&
            names.EnumerateArray().Any(name => name.GetString() == host));
        Check(browser >= 0 && rules[browser].GetProperty("outbound").GetString() == "via-work" &&
            route.GetProperty("final").GetString() == "via-default", "The engine retains the paid process and default selectors");
        Check(listed ? domain >= 0 && domain < browser && rules[domain].GetProperty("outbound").GetString() == "via-video" :
            domain < 0, "The service wins only while the host is covered");

        using var packet = JsonDocument.Parse(ProjectBrowser(data));
        var projection = packet.RootElement.GetProperty("browser");
        var entry = projection.GetProperty("domains").EnumerateArray().SingleOrDefault(rule => rule[0].GetString() == host);
        int target = entry.ValueKind == JsonValueKind.Undefined ? 0 : entry[1].GetInt32();
        Check(projection.GetProperty("basis").GetString() == "app" &&
            projection.GetProperty("routes")[target].GetProperty("kind").GetString() == (listed ? "vpn" : "proxy"),
            "Desktop sends the same transition to Chrome");
    }

    /// <summary>
    /// Изменение домена при неизменном regexp требует отдельного выбора.
    /// </summary>
    /// <param name="store">Индекс выпуска B.</param>
    /// <param name="data">Снимок пользователя из A.</param>
    static void CheckPartialUpdate(CatalogStore store, ClientSettings data)
    {
        const string host = "new.stream-delivery.test";
        var running = new SessionPlan(data);
        var update = store.Directory.Propose(data);
        Check(update.HasPartial && !update.HasComplete && update.Build() == data.Catalog, "Partial coverage is opt-in");
        Check(store.Notice(data)?.Contains("частичным") == true && store.Notice(data) == update.Notice,
            "A partial-only change is announced on repeated inspection");
        var draft = data.Copy();
        draft.Catalog = update.Build(includePartial: true);
        Check(CatalogImpact.Compare(data, draft).Details.Any(line => line.Contains(host)), "Show the supported delta");
        Check(running.Index.Match(null, host).Group.Id == ExitRoute.Default &&
            new SessionPlan(draft).Index.Match(null, host).Group.Id == "video", "Consent does not mutate A");
        draft.Revision = ClientSettings.NewId();
        Check(store.Notice(draft) == null && store.Directory.Propose(draft).Build(true) == draft.Catalog,
            "Same partial release has no pending changes after acceptance");
    }

    /// <summary>
    /// Сопоставляет принятый снимок с индексом и пакетом переноса.
    /// </summary>
    /// <param name="accepted">Настройки после подтверждения.</param>
    static void CheckCatalogRoutes(ClientSettings accepted)
    {
        var plan = new SessionPlan(accepted);
        foreach (var host in new[] { "only.edge.test", "new.delivery.test", "child.player.test", "channel.youtube", "gone.test" })
            Check(plan.Index.Match(null, host).Group.Id == "video", "Accepted or pinned " + host);
        foreach (var host in new[] { "old.delivery.test", "nested.only.edge.test", "notonly.edge.test", "notyoutube.com" })
            Check(plan.Index.Match(null, host).Group.Id == "default", "No broadening " + host);
        Check(plan.Index.Match("bank.exe", "only.edge.test").Group.Id == "bank", "Always direct above full");
        var conflict = accepted.Copy();
        conflict.Groups[3].Items.Add(new RouteMember("domain", "only.edge.test"));
        Check(new SessionPlan(conflict).Index.Match(null, "only.edge.test").Group.Id == "exception", "Manual rule wins");
        var video = plan.Routes.Single(route => route.Id == "video");
        var failures = new Dictionary<string, int> { ["a"] = 0, ["b"] = 0, ["paid"] = 5 };
        Check(plan.Choose(video, failures, null, null, 0).Selected == ExitRoute.Block, "Failure never falls through to paid");
        var videoOnly = accepted.Copy();
        videoOnly.Groups.RemoveAll(group => group.Id != "video");
        var exported = ServiceCatalog.Read(ServiceCatalog.ForTransfer(videoOnly));
        Check(exported.Version == 0 && exported.Get("youtube").Release == TagB,
            "V2Fly-only transfers omit the unrelated local version");
        var transfer = new TransferBundle(accepted, Array.Empty<string>(), true, Array.Empty<string>(), false);
        Check(!transfer.Settings.Catalog.Contains("discord") && !transfer.Settings.Catalog.Contains("category-media") &&
            new SessionPlan(transfer.Settings).Index.Match(null, "only.edge.test").Group.Id == "video", "Only selected versions in QR");
    }

    /// <summary>
    /// Возвращает состав A после назначения нового сервиса B, сохраняя настройки остальных групп.
    /// </summary>
    /// <param name="original">Ранее принятые адреса.</param>
    /// <param name="updated">Новое назначение и набор.</param>
    static void CheckCatalogRollback(ClientSettings original, ClientSettings updated)
    {
        var restored = updated.Copy();
        restored.Catalog = ServiceCatalog.Read(restored.Catalog).Merge(ServiceCatalog.Read(original.Catalog));
        var index = new SessionPlan(restored).Index;
        Check(index.Match(null, "old.delivery.test").Group.Id == "video" &&
            index.Match(null, "new.delivery.test").Group.Id == ExitRoute.Default, "Rollback restores the accepted addresses");
        Check(index.Match(null, "only.new.test").Group.Id == "video", "Rollback keeps later assignments");
    }

    /// <summary>
    /// Общее условие двух привязок требует выбора независимо от порядка.
    /// </summary>
    /// <param name="directory">Источник с общим набором.</param>
    static void CheckConflictingServices(CatalogDirectory directory)
    {
        var data = BusinessPlan();
        data.Catalog = null;
        data.Groups[1].Items.RemoveAll(item => item.Name == "codex");
        data.Groups[0].Items.Add(new RouteMember("service", "codex"));
        data.Groups[3].Items.Add(new RouteMember("domain", "shared.test"));
        data.Catalog = directory.Pin(data);
        foreach (bool reverse in new[] { false, true })
        {
            var next = data.Copy();
            if (reverse)
                next.Groups.Reverse();
            Check(!RuleIndex.Resolve(next, _ => null), "No implicit winner for OpenAI");
            Check(RuleIndex.Resolve(next, conflict => "work"), "Explicit choice for the remaining shared host");
            var index = new SessionPlan(next).Index;
            Check(index.Match(null, "shared.test").Group.Id == "exception" &&
                index.Match(null, "openai.test").Group.Id == "work", "Manual exception and selected owner are stable");
        }
    }

    /// <summary>
    /// Воспроизводит прерывание записи, повторные попытки, откат и перезапуск.
    /// </summary>
    /// <param name="folder">Изолированное хранилище.</param>
    /// <param name="store">Первоначальный экземпляр.</param>
    /// <param name="source">Выпуск B.</param>
    /// <param name="last">Момент получения.</param>
    static void CheckCacheRecovery(string folder, CatalogStore store, Func<string, int, byte[]> source, long last)
    {
        int calls = 0;
        byte[] Count(string url, int size)
        { calls++; return source(url, size); }
        store.Check(last + 60, true, Count);
        Check(calls == 1, "Unchanged release only fetches the manifest");
        store = new CatalogStore(folder);
        Check(store.Directory.Release.Tag == TagB && store.Dismissed, "Restart retains B and dismissal");
        store.Rollback();
        store = new CatalogStore(folder);
        store.Check(last + 100000, false, Count);
        Check(store.Directory.Release.Tag == TagA && calls == 2, "Rollback survives restart without reinstall");
        var broken = LocalRelease("20990103000000", Encoding.ASCII.GetBytes("lists:\n"));
        store.Check(last + 200000, false, broken);
        Check(store.Directory.Release.Tag == TagA && store.Success == last + 100000, "Reject empty or malformed releases");
        Check(!store.Check(last + 200001, false, broken), "Retry delay");
        const string tag = "20990104000000";
        var bytes = Encoding.UTF8.GetBytes(Fixture("v2fly-b.yml"));
        var tampered = LocalRelease(tag, bytes);
        bytes[0]++;
        store.Check(last + 210000, false, tampered);
        Check(store.Success == last + 100000, "Checksum mismatch");
        bytes[0]--;
        Directory.CreateDirectory(Path.Combine(folder, "state.json.tmp"));
        store.Check(last + 220000, false, LocalRelease(tag, bytes));
        Check(new CatalogStore(folder).Directory.Release.Tag == TagA, "Interrupted publication keeps A");
    }
}
