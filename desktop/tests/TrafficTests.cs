// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using RelativeProxy.EngineApi;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Text;

/// <remarks>Фиксированные даты и объёмы для границ расчётного месяца и сохранения расхода.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Сформировать приращение и одну метку за весь период для проверки повторов.
    /// </summary>
    /// <param name="date">Местная дата.</param>
    /// <param name="bytes">Число полученных байтов.</param>
    /// <returns>Данные одного платного выхода.</returns>
    static TrafficDay ArchivePacket(DateTime date, long bytes) => new()
    {
        Day = TrafficDates.Key(date),
        Alerts = { "paid/" + TrafficDates.Key(date) },
        Rows = { new TrafficRow { Direction = "proxy", Profile = "paid", Group = "work", Down = bytes } }
    };

    /// <summary>
    /// Остановить запись в середине замены файла. Читатель уже видит новые суммы, следующий писатель ждёт.
    /// </summary>
    /// <param name="date">Первый день расчётного периода.</param>
    /// <param name="limit">Обязательная остановка платного профиля.</param>
    static void CheckSlowArchive(DateTime date, TrafficLimit limit)
    {
        using var writing = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var persisted = new ConcurrentQueue<long>();
        var archive = new TrafficArchive(_ => null, (_, bytes) =>
        {
            writing.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            persisted.Enqueue(SettingsCodec.Read<TrafficDay>(bytes).Rows.Single().Total);
        });
        var first = Task.Run(() => archive.Add(ArchivePacket(date, 10)));
        try
        {
            Check(writing.Wait(TimeSpan.FromSeconds(5)), "Writer reached the storage boundary");
            var snapshot = Task.Run(() => archive.Read(date, date).Single());
            Check(snapshot.Wait(TimeSpan.FromSeconds(3)), "A slow write does not lock the overview");
            var day = snapshot.Result;
            Check(day.Rows.Single().Total == 10 && archive.Revision == 1, "Publish before disk commit");
            day.Rows.Clear();
            day.Alerts.Clear();
            var seed = archive.Seed([limit], date).Single();
            Check(seed.Used == 10 && seed.Warned, "Snapshots cannot mutate archived rows or alerts");
        }
        finally { release.Set(); }
        first.GetAwaiter().GetResult();
        Parallel.For(0, 20, _ => archive.Add(ArchivePacket(date, 1)));
        Check(persisted.SequenceEqual(Enumerable.Range(10, 21).Select(value => (long)value)),
            "No stale write can overwrite a later packet");
        Check(archive.Read(date, date).Single().Alerts.Count == 1, "Keep one marker per billing period");
    }

    /// <summary>
    /// Повторить чтение прежней истории и запись итогов без потери или повторного учёта пакетов.
    /// </summary>
    /// <param name="date">Начало периода.</param>
    /// <param name="limit">Параметры защищённого выхода.</param>
    static void CheckArchiveRetry(DateTime date, TrafficLimit limit)
    {
        int key = TrafficDates.Key(date);
        bool readFailed = true, writeFailed = false;
        var files = new Dictionary<int, byte[]> { [key] = SettingsCodec.Write(ArchivePacket(date, 100)) };
        var archive = new TrafficArchive(day => day == key && readFailed
            ? throw new IOException("read") : files.GetValueOrDefault(day)?.ToArray(), (day, bytes) =>
        {
            if (writeFailed)
                throw new IOException("write");
            files[day] = bytes.ToArray();
        });
        Check(Rejected(() => archive.Add(ArchivePacket(date, 10))), "Preserve the delta if yesterday cannot load");
        Check(Rejected(() => archive.Add(ArchivePacket(date, 20))), "Keep multiple deltas until recovery");
        Check(Rejected(() => archive.Add(ArchivePacket(date.AddDays(1), 5))) && files.Count == 2,
            "An unreadable day does not prevent saving other days");
        Check(SettingsCodec.Read<TrafficDay>(files[key]).Rows.Single().Total == 100, "Never replace unreadable history");
        readFailed = false;
        writeFailed = true;
        Check(archive.Prepare([limit], date).Single().Unavailable, "A failed retry closes protected outputs");
        Check(Rejected(() => archive.Add(ArchivePacket(date, 3))), "New bytes during a write failure");
        writeFailed = false;
        var recovered = archive.Prepare([limit], date).Single();
        Check(!recovered.Unavailable && recovered.Used == 133 && recovered.Warned, "Restore before preparing a new session");
        archive.Flush();
        var reopened = new TrafficArchive(day => files[day].ToArray(), (_, _) => throw new Exception());
        Check(reopened.Seed([limit], date).Single().Used == 133, "Retries must not add traffic twice");
    }

    /// <summary>
    /// Проверить перевод размера пакета в байты без скрытого округления и границы полей формы.
    /// </summary>
    static void CheckLimitInput()
    {
        foreach (var text in new[] { "2,4", "2.4" })
        {
            var limit = TrafficLimit.FromInput("paid", text, "31", "100", false);
            Check(limit.Bytes == 2_400_000_000L && limit.Day == 31 && limit.Warn == 100 && !limit.Stop,
                "Preserve the exact decimal budget and warning action");
        }
        Check(TrafficLimit.FromInput("paid", "0.000000001", "1", "1", true).Bytes == 1, "Single byte");
        Check(TrafficLimit.FromInput("paid", "1000000", "1", "1", true).Bytes == 1_000_000_000_000_000L,
            "Largest supported budget");
        foreach (var text in new[] { "0", "1.0000000001", "1000000.000000001", "1e3", "1.2.3", "999999999999999999", "-1", " " })
            Check(Rejected(() => TrafficLimit.FromInput("paid", text, "1", "80", true)), "No rounding or invalid amounts");
        Check(Rejected(() => TrafficLimit.FromInput("paid", "2", "32", "80", true)), "Invalid billing day");
        Check(Rejected(() => TrafficLimit.FromInput("paid", "2", "1", "0", true)), "Invalid warning percent");
    }

    /// <summary>
    /// Проверить расчёт периода, итог двух серверов, предупреждения и восстановление счётчиков.
    /// </summary>
    static void CheckTraffic()
    {
        CheckLimitInput();
        CheckOverview();
        CheckGroupHistory();
        CheckPeriodSelection();
        CheckTemporaryLogin();
        var date = new DateTime(2028, 2, 29);
        CheckTrafficDates(date);
        var data = BusinessPlan();
        var limit = new TrafficLimit { Profile = "paid", Bytes = 10000000000, Day = 31, Warn = 80, Stop = true };
        data.Limits.Add(limit);
        var plan = new SessionPlan(data);
        var paid = SampleFlow("paid", "work", "chatgpt.com");
        var video = SampleFlow("a", "video", "delivery.googlevideo.com");
        CheckTrafficStorage(plan, date, paid, video);
        CheckSlowArchive(date, limit);
        CheckArchiveRetry(date, limit);
        CheckConcurrentTraffic(paid, video, date);
        MeasureTrafficAllocations(paid, video, date);
    }

    /// <summary>
    /// Переименование, повторное имя и два выхода не должны объединять разные назначения или дробить одно.
    /// </summary>
    static void CheckGroupHistory()
    {
        var groups = new[] { new RouteGroup { Id = "video", Name = "Медиа" }, new RouteGroup { Id = "new", Name = "Видео" } };
        var rows = new[]
        {
            new TrafficRow { Group = "video", Label = "Видео", Profile = "a", Down = 1_000_000_000 },
            new TrafficRow { Group = "video", Label = "Медиа", Profile = "b", Down = 2_000_000_000 },
            new TrafficRow { Group = "new", Label = "Видео", Profile = "a", Down = 500_000_000 },
            new TrafficRow { Group = "old1", Label = "Видео", Profile = "b", Down = 10 },
            new TrafficRow { Group = "old2", Label = "Видео", Profile = "a", Down = 20 }
        };
        var totals = TrafficGroups.Split(rows, groups)
            .ToDictionary(item => item.Label, item => item.Rows.Sum(row => row.Total));
        Check(totals["Медиа"] == 3_000_000_000 && totals["Видео"] == 500_000_000, "Use current names and stable IDs");
        Check(totals.Count == 4 && totals.Values.Sum() == rows.Sum(row => row.Total), "Keep removed groups distinct");
        groups[1].Name = "Медиа";
        var sameName = TrafficGroups.Split(rows, groups).ToArray();
        Check(sameName.Select(item => item.Label).Distinct().Count() == 4, "Distinguish equal active and retired labels");
    }

    /// <summary>
    /// Границы выбранного пакета остаются прежними до применения нового тарифа.
    /// </summary>
    static void CheckPeriodSelection()
    {
        var today = new DateTime(2026, 12, 20);
        var archive = new TrafficArchive(day => null, (day, bytes) => { });
        var limits = new[]
        {
            new TrafficLimit { Profile = "other", Day = 12, Bytes = 10_000_000_000 },
            new TrafficLimit { Profile = "paid", Day = 5, Bytes = 10_000_000_000 }
        };
        foreach (int day in new[] { 10, 18 })
            archive.Add(new TrafficDay
            {
                Day = 20261200 + day,
                Rows =
                {
                    new TrafficRow { Direction = "proxy", Profile = "paid", Group = "work", Down = day == 10 ? 1_000_000_000 : 2_000_000_000 },
                    new TrafficRow { Direction = "proxy", Profile = "other", Group = "mail", Down = 5 }
                }
            });
        var opened = new TrafficPeriod(limits[1], today);
        Check(archive.Seed(limits, today)[1].Used == 3_000_000_000, "Card uses the applied period");
        limits[1].Day = 15;
        var rows = archive.Read(opened.Start, opened.End).SelectMany(day => day.Rows);
        Check(rows.Where(row => row.Profile == opened.Profile).Sum(row => row.Total) == 3_000_000_000, "Keep clicked period and proxy");
        Check(archive.Seed(limits, today)[1].Used == 2_000_000_000, "New billing cycle after reconnect");
        Check(TrafficDates.NextPeriod(new DateTime(2028, 2, 29), 31) == new DateTime(2028, 3, 31), "Day 31 after leap February");
        Check(TrafficDates.NextPeriod(today, 5) == new DateTime(2027, 1, 5), "New year");
    }

    /// <summary>
    /// Проверить границы дневных срезов, пропуски и объединение нескольких выходов одной группы.
    /// </summary>
    static void CheckOverview()
    {
        var today = new DateTime(2026, 12, 4);
        var limits = new[]
        {
            new TrafficLimit { Profile = "one", Day = 1, Bytes = 1000 },
            new TrafficLimit { Profile = "two", Day = 3, Bytes = 1000 }
        };
        var archive = new TrafficArchive(day => null, (day, bytes) => { });
        Check(archive.Seed(limits, today).All(seed => !seed.Recorded), "No observations before the first transfer");
        archive.Add(new TrafficDay
        {
            Day = 20261201,
            Rows =
            {
                new TrafficRow { Direction = "proxy", Profile = "one", Group = "calls", Up = 10 },
                new TrafficRow { Direction = "proxy", Profile = "two", Group = "calls", Up = 20 }
            }
        });
        archive.Add(new TrafficDay
        {
            Day = 20261204,
            Rows =
            {
                new TrafficRow { Direction = "proxy", Profile = "one", Group = "calls", Down = 24 },
                new TrafficRow { Direction = "proxy", Profile = "two", Group = "calls", Up = 16 },
                new TrafficRow { Direction = "proxy", Profile = "two", Group = "work", Down = 32 },
                new TrafficRow { Direction = "direct", Profile = "direct", Group = "bank", Up = 40 }
            }
        });
        var overview = new TrafficOverview(today);
        var seeds = archive.Seed(limits, today, overview);
        Check(seeds.All(seed => seed.Recorded), "Both packages have recorded measurements");
        Check(seeds[0].Used == 34 && seeds[1].Used == 48, "Each budget has its own billing day");
        Check(overview.Days("one").SequenceEqual(new long?[] { 10, null, null, 24 }), "Do not draw missing days as zero");
        Check(overview.Days("two").SequenceEqual(new long?[] { null, 48 }), "Exclude earlier charges from the second package");
        Check(overview.Total("calls") == 40 && overview.Total("work") == 32, "Group includes both exits today");
        Check(overview.Total("bank") == 40 && overview.Total("unknown") == null, "Direct usage and missing group");
        var plain = new TrafficOverview(today);
        archive.Seed(Array.Empty<TrafficLimit>(), today, plain);
        Check(plain.Total("calls") == 40 && plain.Days("one").Count == 0, "Group totals work without budgets");
    }

    /// <summary>
    /// Проверить учёт временного входа и сохранение старой политики неизвестных приложений.
    /// </summary>
    static void CheckTemporaryLogin()
    {
        var original = new ClientSettings();
        original.SetLegacyRules(new TrafficPlan(false, new[] { new RouteEntry(true, true, "demo.exe") }));
        var login = original.WithLogin(Sample(), null, false);
        var once = new SessionPlan(login);
        Check(original.Connections.Count == 0 && !login.Active.Manual && once.Servers.ContainsKey(login.ActiveId),
            "Temporary login counted without adding a credential");
        var remembered = original.WithLogin(Sample(), null, true);
        var slot = new ProfileSlot(remembered.Active.Slot, remembered.Active.Name);
        remembered.Limits.Add(new TrafficLimit { Profile = remembered.ActiveId, Bytes = 100, Stop = true });
        var edited = remembered.WithLogin(Sample(host: "alternate.example"), slot, false);
        Check(edited.ActiveId == remembered.ActiveId && edited.Limits.Single().Profile == edited.ActiveId &&
            remembered.Active.Server.Host != edited.Active.Server.Host && edited.Revision == remembered.Revision,
            "An unsaved replacement keeps the limit and original credential");
        Check(once.Routes.Single(route => route.LegacyFallback).Id == "v1-proxy", "Unknown process keeps v1 protection");
        var legacyConfig = Encoding.UTF8.GetString(TunnelConfig.Managed(once.Servers, once.Routes, new EnginePorts()));
        Check(legacyConfig.Contains("\"invert\":true,\"action\":\"route\",\"outbound\":\"via-v1-proxy\""),
            "Unknown process uses the metered group");
        edited.Groups[0].Target = "profile";
        edited.Groups[0].Reference = edited.ActiveId;
        Check(new SessionPlan(edited).Routes.All(route => !route.LegacyFallback), "No implicit paid fallback in edited groups");
    }

    /// <summary>
    /// Проверить короткие месяцы и отличие нулевого расхода от отсутствующих показаний.
    /// </summary>
    /// <param name="date">Тестовая дата, начало расчётного месяца.</param>
    static void CheckTrafficDates(DateTime date)
    {
        Check(TrafficDates.Period(date, 31) == date, "Clamp leap February");
        Check(TrafficDates.Period(new DateTime(2028, 3, 29), 31) == date, "Previous month end");
        Check(TrafficDates.Period(new DateTime(2027, 2, 28), 31) == new DateTime(2027, 2, 28), "Non leap year");
        Check(TrafficDates.Period(new DateTime(2027, 1, 1), 15) == new DateTime(2026, 12, 15), "Year boundary");
        Check(TrafficDates.Format(null) == "Нет данных" && TrafficDates.Format(0) == "0 Б", "No reading versus zero");
    }

    /// <summary>
    /// Создать событие реального формата ядра с вымышленными метками.
    /// </summary>
    /// <param name="profile">Ключ профиля либо прямой выход.</param>
    /// <param name="group">Маршрут тестового потока.</param>
    /// <param name="domain">Вымышленный домен проверки.</param>
    /// <param name="probe">Служебное измерение без разбивки по приложениям.</param>
    /// <returns>Поток для проверки атрибуции байтов.</returns>
    static TrafficFlow SampleFlow(string profile, string group, string domain, bool probe = false)
    {
        return ConnectionTracker.Flow(new Connection
        {
            Inbound = probe ? "probe" : "tun-in",
            Domain = domain,
            Outbound = profile == "direct" ? "direct" : "out-" + profile,
            ChainList = { "via-" + group },
            ProcessInfo = new ProcessInfo { ProcessPath = @"C:\Demo\browser.exe" }
        });
    }

    /// <summary>
    /// Проверить запуск с недоступной записью, повторную выгрузку и поведение после повреждения архива.
    /// </summary>
    /// <param name="plan">Маршруты с активным ограничением.</param>
    /// <param name="date">Тестовая дата, начало расчётного месяца.</param>
    /// <param name="paid">Поток через рабочий прокси.</param>
    /// <param name="video">Первый сервер для маршрута видео.</param>
    static void CheckTrafficStorage(SessionPlan plan, DateTime date, TrafficFlow paid, TrafficFlow video)
    {
        var data = plan.Settings;
        var files = new Dictionary<int, byte[]>();
        bool writeFailed = false;
        TrafficArchive Load() => new TrafficArchive(key => files.GetValueOrDefault(key)?.ToArray(),
            (key, bytes) =>
            {
                if (writeFailed)
                    throw new IOException("Test write failure");
                files[key] = bytes.ToArray();
            });

        var damaged = new TrafficArchive(day => day == TrafficDates.Key(date) ? [0] : null, (_, _) => { });
        var overview = new TrafficOverview(date);
        damaged.Seed([], date, overview);
        Check(overview.Unavailable, "A day without limits also reports a failed read");
        Check(damaged.Prepare(data.Limits, date).Single().Unavailable &&
            !damaged.Prepare(data.Limits, new DateTime(2028, 3, 31)).Single().Unavailable,
            "A failed empty probe must not block an unrelated new period");

        var checkStorage = Load();
        writeFailed = true;
        var unavailable = checkStorage.Prepare(data.Limits, date);
        var failures = new HashSet<string>();
        var fresh = new TrafficMeter(plan, new[] { new TrafficSeed { Profile = "paid", Period = 20280229 } }, date);
        Check(fresh.Blocked(date, true, failures).Contains("paid") && failures.SetEquals(new[] { "paid" }),
            "Storage failure below limit must keep the actual stop reason");
        Check(unavailable.Single().Unavailable && new TrafficMeter(plan, unavailable, date).Blocked(date).Contains("paid"),
            "A read-only archive cannot open a protected budget");
        writeFailed = false;
        Check(!checkStorage.Prepare(data.Limits, date).Single().Unavailable,
            "The next launch checks whether persistence was restored");

        var store = Load();
        var meter = new TrafficMeter(plan, store.Seed(data.Limits, date), date);
        var first = CheckTrafficAttribution(meter, date, paid, video);
        store.Add(first);
        var stored = Encoding.UTF8.GetString(files.Single().Value);
        Check(!stored.Contains("googlevideo.com") && !stored.Contains("chatgpt.com") &&
            !stored.Contains("Demo") && !stored.Contains("password"), "No hostnames or credentials in aggregate");
        Check(meter.Drain().Length == 0, "No repeated delta");
        var restored = Load();
        var second = CheckTrafficRestart(plan, date, paid, restored);
        writeFailed = true;
        Check(Rejected(() => restored.Add(second)), "Simulated storage error");
        writeFailed = false;
        restored.Flush();
        var persisted = Load();
        CheckNextBillingCycle(plan, date, paid, persisted);

        files[TrafficDates.Key(date)] = Encoding.UTF8.GetBytes("{}");
        var invalid = Load().Seed(data.Limits, date);
        Check(invalid.Single().Unavailable && new TrafficMeter(plan, invalid, date).Blocked(date).Contains("paid"),
            "Missing trust in counters never grants free paid traffic");
        Check(new TrafficMeter(plan, Array.Empty<TrafficSeed>(), date).Blocked(date).Contains("paid"), "Lost initial state");
    }

    /// <summary>
    /// Проверить атрибуцию трафика при смене VPN и однократное предупреждение с учётом проб.
    /// </summary>
    /// <param name="meter">Счётчик нового сеанса.</param>
    /// <param name="date">Тестовая дата, начало расчётного месяца.</param>
    /// <param name="paid">Поток через рабочий прокси.</param>
    /// <param name="video">Первый сервер для маршрута видео.</param>
    /// <returns>Первые приращения для записи и перезапуска.</returns>
    static TrafficDay CheckTrafficAttribution(TrafficMeter meter, DateTime date, TrafficFlow paid, TrafficFlow video)
    {
        var alternative = SampleFlow("b", "video", "i.ytimg.com");
        var probe = SampleFlow("paid", "work", "one.one.one.one", true);
        meter.Add(video, 100, 8000000000, date);
        meter.Add(alternative, 200, 2000000000, date);
        meter.Add(SampleFlow("direct", "bank", "bank.example"), 3, 17, date);
        Check(!meter.Add(paid, 100, 7999999899, date), "No alert before 80%");
        Check(meter.Add(probe, 0, 1, date), "Service bytes included in threshold");
        Check(!meter.Add(paid, 0, 100, date), "One warning only");
        var first = meter.Drain().Single();
        Check(first.Alerts.Single() == "paid/20280229", "Alert key");
        Check(first.Rows.Where(row => row.Group == "video").Sum(row => row.Total) == 10000000300L, "Sum of switched servers");
        Check(first.Rows.Where(row => row.Service == "YouTube").Sum(row => row.Total) == 10000000300L, "Unambiguous service");
        Check(first.Rows.Single(row => row.Group == "work").Service == null, "Shared service cannot be counted twice");
        Check(first.Rows.Single(row => row.Group == "internal").Total == 1, "Service traffic separated");
        return first;
    }

    /// <summary>
    /// Убедиться, что перезапуск не сбрасывает предупреждение и не отменяет остановку на границе лимита.
    /// </summary>
    /// <param name="plan">Маршруты с активным ограничением.</param>
    /// <param name="date">Тестовая дата, начало расчётного месяца.</param>
    /// <param name="paid">Поток через рабочий прокси.</param>
    /// <param name="restored">Заново открытый архив.</param>
    /// <returns>Второй пакет приращений для проверки отказа записи.</returns>
    static TrafficDay CheckTrafficRestart(SessionPlan plan, DateTime date, TrafficFlow paid, TrafficArchive restored)
    {
        var data = plan.Settings;
        var seed = restored.Seed(data.Limits, date);
        Check(seed.Single().Warned && seed.Single().Used == 8000000100, "Budget persisted after restart");
        var continued = new TrafficMeter(plan, seed, date);
        Check(continued.Add(paid, 0, 1999999900, date), "Notify controller at 100%");
        Check(continued.Blocked(date).SetEquals(new[] { "paid" }), "Only paid closed");
        var second = continued.Drain().Single();
        Check(second.Alerts.Count == 0, "No repeated warning on restart");
        return second;
    }

    /// <summary>
    /// Проверить снятие блокировки в новом периоде и сохранность старой статистики при смене назначения.
    /// </summary>
    /// <param name="plan">Маршруты с активным ограничением.</param>
    /// <param name="date">Тестовая дата, начало расчётного месяца.</param>
    /// <param name="paid">Поток через рабочий прокси.</param>
    /// <param name="persisted">Архив после повторного сохранения предыдущего дня.</param>
    static void CheckNextBillingCycle(SessionPlan plan, DateTime date, TrafficFlow paid, TrafficArchive persisted)
    {
        var data = plan.Settings;
        var limit = data.Limits.Single();
        var refreshed = persisted.Seed(data.Limits, date);
        Check(refreshed.Single().Used == limit.Bytes, "Retry without duplicate charge");
        var restart = new TrafficMeter(plan, refreshed, date);
        Check(restart.Blocked(date).Contains("paid"), "Remains locked on restart");
        Check(restart.Blocked(new DateTime(2028, 3, 31)).Count == 0, "New billing cycle unlocks");
        Check(restart.Add(paid, 0, 8000000000, new DateTime(2028, 3, 31)), "New cycle may notify once");
        data.Groups[0].Target = "direct";
        data.Groups[0].Reference = null;
        var history = persisted.Read(date.AddDays(-6), date);
        Check(history.Length == 7 && history.SelectMany(day => day.Rows).Where(row => row.Direction == "vpn")
            .Sum(row => row.Total) == 10000000300L, "History independent of rule edits");
        limit.Stop = false;
        Check(new TrafficMeter(plan, persisted.Seed(data.Limits, date), date).Blocked(date).Count == 0, "Warning only");
        limit.Stop = true;
    }

    /// <summary>
    /// Согласовать несколько одновременных передач и выгрузок на границе ограничения.
    /// </summary>
    /// <param name="paid">Соединение с рабочим прокси.</param>
    /// <param name="video">Медиапоток через отдельный VPN.</param>
    /// <param name="date">Проверяемый день в местном времени.</param>
    static void CheckConcurrentTraffic(TrafficFlow paid, TrafficFlow video, DateTime date)
    {
        const int workers = 8;
        const int packets = 4096;
        var settings = BusinessPlan();
        var limit = new TrafficLimit { Profile = "paid", Bytes = workers * packets * 10, Day = date.Day };
        settings.Limits.Add(limit);
        var meter = new TrafficMeter(new SessionPlan(settings),
            new[] { new TrafficSeed { Profile = "paid", Period = TrafficDates.Key(date) } }, date);
        var batches = new ConcurrentBag<TrafficDay>();

        void Collect()
        {
            foreach (var day in meter.Drain())
                batches.Add(day);
        }
        Parallel.For(0, workers, worker =>
        {
            for (int packet = 0; packet < packets; packet++)
            {
                meter.Add(paid, 2, 8, date);
                meter.Add(video, 10, 90, date);
                if ((worker + packet) % 512 == 0)
                    Collect();
            }
        });
        Collect();
        var totals = batches.SelectMany(day => day.Rows).ToArray();
        Check(totals.Where(row => row.Profile == "paid").Sum(row => row.Total) == limit.Bytes,
            "Parallel paid batches add up to the exact threshold");
        Check(totals.Where(row => row.Direction == "vpn").Sum(row => row.Total) == workers * packets * 100,
            "Parallel media remains independent from the proxy");
        Check(batches.Sum(batch => batch.Alerts.Count) == 1 && meter.Blocked(date).SetEquals(new[] { "paid" }),
            "Concurrent threshold is reported once");
    }

    /// <summary>
    /// Измерить выделения памяти при частых обновлениях двух длинных потоков без учёта сборки плана.
    /// </summary>
    /// <param name="paid">Соединение через прокси.</param>
    /// <param name="video">Соединение через VPN.</param>
    /// <param name="date">Местная дата.</param>
    static void MeasureTrafficAllocations(TrafficFlow paid, TrafficFlow video, DateTime date)
    {
        var meter = new TrafficMeter(new SessionPlan(BusinessPlan()), Array.Empty<TrafficSeed>(), date);
        var started = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 50000; index++)
        {
            meter.Add(paid, 1, 2, date);
            meter.Add(video, 1, 2, date);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - started;
        Check(meter.Drain().Single().Rows.Sum(row => row.Total) == 300000, "100000 traffic updates");
        if (Environment.GetEnvironmentVariable("RP_PROFILE_ALLOCATIONS") == "1")
            Console.Error.WriteLine("100000 traffic updates allocated {0} bytes", bytes);
    }
}
