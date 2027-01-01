// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/// <remarks>Жизненный цикл службы без WPF, запуска TUN и изменения системных фильтров.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Канал имитирует одну сессию. Приращения проходят через рабочие декодер и архив.
    /// </summary>
    /// <param name="scenario">Последовательность событий и реакций процесса.</param>
    sealed class TestWorker(Action<Action<string, string>> scenario) : ISessionWorker
    {
        /// <summary>
        /// Полученные при запуске счётчики.
        /// </summary>
        public TrafficSeed[] Initial { get; private set; }

        /// <summary>
        /// Последовательность запросов региона.
        /// </summary>
        public readonly List<bool> Browser = new();

        /// <summary>
        /// Количество команд отключения.
        /// </summary>
        public int Stops { get; private set; }

        /// <summary>
        /// Количество сигналов об отказе учёта.
        /// </summary>
        public int Failures { get; private set; }

        /// <summary>
        /// Передать подготовленные данные службе и сохранить её начальное состояние.
        /// </summary>
        /// <param name="settings">Настройки запуска.</param>
        /// <param name="budgets">Восстановленные начальные счётчики.</param>
        /// <param name="report">Получатель отчётов.</param>
        public void Run(ClientSettings settings, TrafficSeed[] budgets, Action<string, string> report)
        {
            Initial = budgets;
            scenario(report);
        }

        /// <summary>
        /// Зарегистрировать запрос региона.
        /// </summary>
        /// <param name="active">Требуются ли данные расширению.</param>
        public void RequestBrowser(bool active) => Browser.Add(active);

        /// <summary>
        /// Подтвердить получение запроса остановки платных выходов.
        /// </summary>
        public void StopMetered() => Failures++;

        /// <summary>
        /// Зарегистрировать команду отключения.
        /// </summary>
        public void Disconnect() => Stops++;
    }

    /// <summary>
    /// Выполнить сценарии службы в изолированном журнале.
    /// </summary>
    /// <returns>Проверка последовательных запусков и восстановлений.</returns>
    static async Task CheckConnectionService()
    {
        var folder = Directory.CreateTempSubdirectory("rp-session-");
        try
        {
            using var log = new Journal(folder.FullName);
            await CheckExitJournal(log, folder.FullName);
            await CheckServiceTraffic(log);
            await CheckEarlyDisconnect(log);
            await CheckServiceRecovery(log);
        }
        finally { folder.Delete(true); }
    }

    /// <summary>
    /// Пропускать повторы отдельного выхода и хранить его имя только в окне приложения.
    /// </summary>
    /// <param name="log">Журнал тестового сеанса.</param>
    /// <param name="folder">Папка экспорта.</param>
    /// <returns>Проверка смены причин, восстановления и содержимого файла.</returns>
    static async Task CheckExitJournal(Journal log, string folder)
    {
        var data = BusinessPlan();
        data.Connections.Single(item => item.Id == "paid").Name = "Local name";
        var worker = new TestWorker(report =>
        {
            report("READING", "paid|0|timeout");
            report("READING", "a|0|timeout");
            report("READING", "paid|0|timeout");
            report("READING", "paid|0|http,503");
            report("READING", "paid|0|http,503");
            report("READING", "paid|0|http,429");
            report("READING", "paid|25|192.0.2.1,NL");
            report("READING", "paid|26|192.0.2.1,NL");
            report("READING", "direct|0|private");
            report("READING", "direct|0|-");
            report("STOPPED", "Остановлено");
        });
        var service = new ConnectionService(new TrafficArchive(_ => null, (_, _) => { }), log, () => worker, () => Task.FromResult(0));
        await service.RunAsync(new SessionPlan(data));
        var events = log.Entries().Where(row => row.Contains("event=ExitCheck")).ToArray();
        Check(events.Length == 6 && events[0].Contains("WARNING event=ExitCheckFailed route=proxy reason=timeout") &&
            events[0].EndsWith(" | Local name", StringComparison.Ordinal) && events[1].Contains("route=vpn reason=timeout") &&
            events[2].Contains("reason=http code=503") && events[3].Contains("reason=http code=429") &&
            events[4].Contains("INFO event=ExitCheckRestored route=proxy ms=25") && events[5].Contains("route=direct reason=other"),
            "Exit diagnostics track each profile, changed causes and the first recovery");
        string text = File.ReadAllText(await log.ExportAsync(Path.Combine(folder, "exit.log")));
        Check(text.Contains("event=ExitCheckFailed") && text.Contains("event=ExitCheckRestored") &&
            !text.Contains("Local name") && !text.Contains("paid") && !text.Contains("private") && !text.Contains("192.0.2.1"),
            "No profile name, id, response data or exit IP in the exported check events");
    }

    /// <summary>
    /// Удерживать запись во время работы сеанса. Дождаться всех порций перед новым запуском.
    /// </summary>
    /// <param name="log">Временный журнал.</param>
    /// <returns>Сверка команд, предупреждений и восстановленных сумм.</returns>
    static async Task CheckServiceTraffic(Journal log)
    {
        var today = DateTime.Today;
        var data = BusinessPlan();
        data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 100, Stop = true, Warn = 80, Day = today.Day });
        var plan = new SessionPlan(data);
        using var release = new ManualResetEventSlim();
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var online = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var packets = new List<long>();
        var archive = new TrafficArchive(_ => null, (_, bytes) =>
        {
            var day = SettingsCodec.Read<TrafficDay>(bytes);
            if (day.Rows.Count == 0)
                return;
            if (packets.Count == 0)
            {
                writing.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException();
            }
            packets.Add(day.Rows.Single().Total);
        });

        var first = new TestWorker(report =>
        {
            report("USAGE", Convert.ToBase64String(SettingsCodec.Write(ArchivePacket(today, 80))));
            report("READING", "paid|0|");
            report("READING", "paid|25|192.0.2.1,NL");
            report("READING", "paid|26|192.0.2.1,NL");
            report("ROUTE", RouteReport.Encode("work", data.Revision, new RouteDecision("paid", "Проверено")));
            report("ONLINE", "Подключено");
            // Пакеты после запроса отключения нельзя пропускать, в том числе при переполнении очереди.
            for (int i = 0; i < 32; i++)
            {
                var packet = ArchivePacket(today, 1);
                packet.Alerts.Clear();
                report("USAGE", Convert.ToBase64String(SettingsCodec.Write(packet)));
            }
            report("STOPPED", "Остановлено");
        });
        var second = new TestWorker(report => report("STOPPED", "Остановлено"));
        var workers = new Queue<TestWorker>([first, second]);
        var service = new ConnectionService(archive, log, workers.Dequeue, () => Task.FromResult(0));
        int warnings = 0;
        var actions = new List<AfterDisconnect>();
        service.Ended += actions.Add;
        service.UsageWarning += _ => warnings++;
        service.StatusChanged += (code, _, _) =>
        {
            if (code != "ONLINE")
                return;
            service.RequestBrowser(true);
            service.RequestBrowser(true);
            service.RequestBrowser(false);
            online.TrySetResult();
        };
        var running = service.RunAsync(plan);
        try
        {
            await Task.WhenAll(online.Task, writing.Task).WaitAsync(TimeSpan.FromSeconds(5));
            Check(service.Busy && service.HasLiveRoutes && service.Elapsed != null && service.Decisions["work"].Selected == "paid",
                "Route reports pass a delayed disk write");
            Check(warnings == 0, "Warn only after persistence");
            await service.RunAsync(plan);
            service.Disconnect(new SessionPlan(data));
            Check(!service.Disconnecting && workers.Count == 1, "Ignore a repeated start and stale confirmation");
            service.SettingsChanged();
            service.Disconnect(plan, AfterDisconnect.Reconnect);
            service.Disconnect(plan, AfterDisconnect.Exit);
            Check(service.Disconnecting && service.Pending && !running.IsCompleted && actions.Count == 0,
                "Reconnection waits for pending traffic");
        }
        finally { release.Set(); }
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Check(first.Browser.SequenceEqual([true, false]) && first.Stops == 1 && first.Failures == 0,
            "Browser signals stay ordered and disconnect is idempotent");
        Check(actions.SequenceEqual([AfterDisconnect.Reconnect]) && warnings == 1 && packets.Count == 33 &&
            packets.Last() == 112, "All final deltas are persisted before the requested action");
        Check(!service.Busy && !service.Pending && service.Active == null && service.Elapsed == null &&
            service.Decisions.Count == 0 && service.Checks.Count == 0, "Session state cleared");
        await service.RunAsync(new SessionPlan(data));
        var seed = second.Initial.Single();
        Check(seed.Used == 112 && seed.Warned && !seed.Unavailable && warnings == 1 && actions.Last() == AfterDisconnect.Stay,
            "Next session restores totals and the one-time warning");
    }

    /// <summary>
    /// Прервать подключение до появления запроса прав, пока ещё восстанавливаются счётчики.
    /// </summary>
    /// <param name="log">Временный журнал.</param>
    /// <returns>Отмена запуска без обращения к сетевой части.</returns>
    static async Task CheckEarlyDisconnect(Journal log)
    {
        using var release = new ManualResetEventSlim();
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var archive = new TrafficArchive(_ =>
        {
            loading.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            return null;
        }, (_, _) => { });
        var data = BusinessPlan();
        data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 100, Stop = true, Warn = 80, Day = 1 });
        var plan = new SessionPlan(data);
        var worker = new TestWorker(_ => throw new InvalidOperationException("Elevation after cancellation"));
        var service = new ConnectionService(archive, log, () => worker, () => Task.FromResult(0));
        AfterDisconnect? action = null;
        service.Ended += next => action = next;
        var task = service.RunAsync(plan);
        try
        {
            await loading.Task.WaitAsync(TimeSpan.FromSeconds(5));
            service.Disconnect(plan, AfterDisconnect.Exit);
            Check(service.Disconnecting && !task.IsCompleted, "Cancellation is accepted during archive preparation");
        }
        finally { release.Set(); }
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(worker.Initial == null && service.Status.Code == "OFF" && action == AfterDisconnect.Exit,
            "Do not elevate or start a cancelled session");
    }

    /// <summary>
    /// Разделить отказ UAC, сбой учёта и обрыв защищённого сеанса.
    /// </summary>
    /// <param name="log">Временный журнал.</param>
    /// <returns>Проверка блокировки до восстановления и сохранения расхода после сбоя.</returns>
    static async Task CheckServiceRecovery(Journal log)
    {
        var data = BusinessPlan();
        var plan = new SessionPlan(data);
        var today = DateTime.Today;
        long saved = 0;
        bool fail = true;
        var archive = new TrafficArchive(_ => null, (_, bytes) =>
        {
            if (fail)
            {
                fail = false;
                throw new IOException("test");
            }
            saved = SettingsCodec.Read<TrafficDay>(bytes).Rows.Single().Total;
        });
        var meter = new TestWorker(report =>
        {
            report("USAGE", Convert.ToBase64String(SettingsCodec.Write(ArchivePacket(today, 30))));
            report("STOPPED", "Остановлено");
        });
        var cancelled = new TestWorker(_ => throw new Win32Exception(1223));
        var invalid = new TestWorker(_ =>
        {
            var draft = data.Copy();
            draft.Revision = "";
            using var output = new MemoryStream();
            try { SessionProtocol.WriteSettings(output, draft); }
            finally { Check(output.Length == 0, "Invalid settings must fail before any bytes are sent"); }
        });
        var broken = new TestWorker(report =>
        {
            report("GUARD", "Включено");
            report("ONLINE", "Подключено");
            throw new IOException("test");
        });
        var silent = new TestWorker(report => report("ONLINE", "Подключено"));
        var workers = new Queue<TestWorker>([meter, cancelled, invalid, broken, silent]);
        var recovery = new Queue<int>([2, 1, 0]);
        var service = new ConnectionService(archive, log, workers.Dequeue, () => Task.FromResult(recovery.Dequeue()));
        await service.RunAsync(plan);
        Check(service.ArchiveFailed && meter.Failures == 1 && saved == 30, "Report storage failure and retry on shutdown");
        await service.RunAsync(plan);
        Check(!service.ArchiveFailed && service.Status.Code == "OFF" && !service.NeedsRecovery && !service.Busy,
            "Cancelling elevation does not arm recovery");
        await service.RunAsync(plan);
        Check(service.Status.Code == "ERROR" && !service.NeedsRecovery &&
            log.Entries().Last().Contains("event=WorkerSettingsInvalid"), "A local validation failure leaves the network alone");
        await service.RunAsync(plan);
        Check(service.NeedsRecovery && service.Status.Code == "RECOVER" && !service.Busy, "Unexpected channel loss requires recovery");
        await service.RunAsync(plan);
        await service.RestoreAsync();
        Check(service.NeedsRecovery && !service.Busy, "Cancelled recovery preserves protection state");
        await service.RestoreAsync();
        Check(service.NeedsRecovery && !service.Busy, "Failed recovery does not enable a new session");
        await service.RestoreAsync();
        Check(!service.NeedsRecovery && service.Status.Code == "OFF" && !service.Busy, "Only a successful recovery clears the guard");
        await service.RunAsync(plan);
        Check(service.NeedsRecovery && service.Status.Code == "RECOVER" && !service.Status.GuardActive && service.Active == null,
            "A worker returning without a terminal message must not leave the online indicator active");
    }
}
