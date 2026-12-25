// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Последовательное применение результатов независимых проверок к работающему экземпляру ядра.
    /// </summary>
    internal sealed class ManagedRuntime
    {
        /// <summary>
        /// Состав выходов и разрешённые пользовательские назначения.
        /// </summary>
        readonly SessionPlan plan;

        /// <summary>
        /// Проверка выхода через локальный вход ядра.
        /// </summary>
        readonly Func<string, CancellationToken, Task<ExitReading>> measure;

        /// <summary>
        /// Время проверок и применения сроков в секундах Unix.
        /// </summary>
        readonly Func<long> clock;

        /// <summary>
        /// Единственный управляющий канал.
        /// </summary>
        readonly EngineControl control;

        /// <summary>
        /// Поток очищенных событий сетевого процесса для интерфейса.
        /// </summary>
        readonly Action<string, string> report;

        /// <summary>
        /// Измерения по постоянным идентификаторам профилей.
        /// </summary>
        readonly Dictionary<string, ExitReading> readings = new Dictionary<string, ExitReading>();

        /// <summary>
        /// Применённые селекторы, уже подтверждённые ядром.
        /// </summary>
        readonly Dictionary<string, string> selected = new Dictionary<string, string>();

        /// <summary>
        /// Решения, для которых проверка завершилась. Временная блокировка до ответа не означает отказа.
        /// </summary>
        readonly Dictionary<string, string> confirmed = new Dictionary<string, string>();

        /// <summary>
        /// Последние успешные назначения для режима немедленной остановки.
        /// </summary>
        readonly Dictionary<string, string> lastWorking = new Dictionary<string, string>();

        /// <summary>
        /// Очередь наблюдений до передачи в интерфейс. Не пишется в файл диагностики.
        /// </summary>
        readonly Queue<RouteObservation> observed = new Queue<RouteObservation>();

        /// <summary>
        /// Профили, допущенные к использованию в текущем сеансе.
        /// </summary>
        readonly HashSet<string> allowed = new HashSet<string>();

        /// <summary>
        /// Единый счётчик всех потоков сеанса, включая проверки выхода.
        /// </summary>
        readonly TrafficMeter meter;

        /// <summary>
        /// Немедленно разбудить контроллер при пересечении порога или лимита.
        /// </summary>
        readonly SemaphoreSlim threshold = new SemaphoreSlim(0, 1);

        /// <summary>
        /// Ограничение количества одновременных запросов проверок.
        /// </summary>
        const int Concurrency = 6;

        /// <summary>
        /// Привязать контроллер к одному сеансу.
        /// </summary>
        /// <param name="plan">Проверенные назначения сеанса.</param>
        /// <param name="ports">Порты и временные ключи текущего запуска.</param>
        /// <param name="control">Канал управления работающим ядром.</param>
        /// <param name="report">Получатель безопасных сообщений о состоянии.</param>
        /// <param name="budgets">Накопленные суммы и отметки предупреждений на момент запуска.</param>
        public ManagedRuntime(SessionPlan plan, EnginePorts ports, EngineControl control, Action<string, string> report,
            TrafficSeed[] budgets)
            : this(plan, control, report, (tag, cancel) => ExitReading.Measure(ports, tag, cancel),
                () => DateTimeOffset.UtcNow.ToUnixTimeSeconds(), budgets)
        {
        }

        /// <summary>
        /// Передать контроллеру проверку и источник времени, сохранив реальное применение команд ядра.
        /// </summary>
        /// <param name="plan">Согласованные назначения.</param>
        /// <param name="control">Управляющий канал.</param>
        /// <param name="report">Получатель событий приложения.</param>
        /// <param name="measure">Измерение заданного выхода.</param>
        /// <param name="clock">Время в секундах Unix.</param>
        /// <param name="budgets">Накопленные суммы и отметки предупреждений на момент запуска.</param>
        internal ManagedRuntime(SessionPlan plan, EngineControl control, Action<string, string> report,
            Func<string, CancellationToken, Task<ExitReading>> measure, Func<long> clock, TrafficSeed[] budgets = null)
        {
            this.plan = plan;
            this.measure = measure;
            this.clock = clock;
            this.control = control;
            this.report = report;
            meter = new TrafficMeter(plan, budgets ?? Array.Empty<TrafficSeed>(), TrafficDates.Local(clock()));
        }

        /// <summary>
        /// Открывать направления независимо. Недоступный сервер не отменяет проверку остальных.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Задача до отмены или отказа канала управления.</returns>
        /// <param name="regions">Необязательный потребитель подтверждённых выходов браузера.</param>
        /// <param name="signals">Сигналы от процесса текущего пользователя.</param>
        public async Task Run(CancellationToken cancel, BrowserRegions regions = null, WorkerSignals signals = null)
        {
            var rest = plan.Routes.Single(r => r.Id == ExitRoute.Default);
            await control.Ready(rest.DirectOnly ? ExitRoute.Direct : ExitRoute.Block, cancel).ConfigureAwait(false);
            var tracker = new ConnectionTracker();
            using (var events = new CancellationTokenSource())
            {
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var observer = control.Observe(batch =>
                {
                    tracker.Receive(batch, Receive);
                    if (batch.Reset)
                        ready.TrySetResult(true);
                }, events.Token);
                try
                {
                    var first = await Task.WhenAny(ready.Task, observer, Task.Delay(10000, cancel)).ConfigureAwait(false);
                    cancel.ThrowIfCancellationRequested();
                    if (first != ready.Task)
                        throw new DisplayError("Счётчики недоступны. Подключения не открыты.");
                    await Monitor(observer, cancel, regions, signals).ConfigureAwait(false);
                }
                finally
                {
                    // При ручной остановке запросить финальные события до разрыва канала наблюдения.
                    if (cancel.IsCancellationRequested && !observer.IsCompleted)
                    {
                        using (var deadline = new CancellationTokenSource(1400))
                            try
                            {
                                await Task.WhenAll(plan.Routes.Select(r =>
                                    control.Select(r.Tag, ExitRoute.Block, deadline.Token))).ConfigureAwait(false);
                                await Task.Delay(300).ConfigureAwait(false);
                            }
                            catch (Exception) { }
                    }
                    events.Cancel();
                    try { await observer.ConfigureAwait(false); }
                    catch (Exception) when (events.IsCancellationRequested) { }
                    FlushTraffic();
                    threshold.Dispose();
                }
            }
        }

        /// <summary>
        /// Передать дневные приращения процессу текущего пользователя для защищённого хранения.
        /// </summary>
        void FlushTraffic()
        {
            foreach (var day in meter.Drain())
                report("USAGE", Convert.ToBase64String(SettingsCodec.Write(day)));
        }

        /// <summary>
        /// Контролировать лимиты и выходы, пока доступны события фактических соединений.
        /// </summary>
        /// <param name="observer">Задача подписки на события соединений.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Задача до отказа ядра или отмены.</returns>
        /// <param name="regions">Получение региона через выходы Chrome при наличии подписки.</param>
        /// <param name="signals">Сигналы от процесса текущего пользователя.</param>
        async Task Monitor(Task observer, CancellationToken cancel, BrowserRegions regions, WorkerSignals signals)
        {
            var schedule = new ProbeSchedule(plan);
            var running = new Dictionary<string, Task<ExitReading>>();
            bool first = true;
            bool routed = false;
            string last = null;
            var closed = new HashSet<string>();
            long lastFlush = 0;
            while (!cancel.IsCancellationRequested)
            {
                long now = clock();
                if (observer.IsCompleted)
                {
                    await observer.ConfigureAwait(false);
                    if (!cancel.IsCancellationRequested)
                        throw new System.IO.IOException("Connection observer lost");
                    return;
                }
                var capped = meter.Blocked(TrafficDates.Local(now), signals?.StorageFailed == true);
                bool ready = signals?.RoutesReady ?? true;
                bool changed = first || ready != routed || !capped.SetEquals(closed);
                routed = ready;
                // Сначала закрыть общий выход. Проверки и публикация в интерфейсе могут занять время.
                bool Permitted(string id) => id == ExitRoute.Direct || !plan.Expired(id, now) && !capped.Contains(id);
                foreach (string profile in allowed.Where(id => !Permitted(id)).ToArray())
                {
                    await control.Select("cap-" + profile, ExitRoute.Block, cancel).ConfigureAwait(false);
                    allowed.Remove(profile);
                    readings.Remove(profile);
                    schedule.Forget(profile);
                    changed = true;
                }
                if (now != lastFlush || changed)
                {
                    FlushTraffic();
                    lastFlush = now;
                }
                if (!capped.SetEquals(closed))
                {
                    closed = capped;
                    report("CAPS", string.Join(",", closed));
                }
                RouteObservation[] events;
                lock (observed)
                {
                    events = observed.ToArray();
                    observed.Clear();
                }
                if (events.Length != 0)
                    report("OBSERVED", Convert.ToBase64String(SettingsCodec.Write(events)));
                foreach (var id in running.Keys.Where(key => running[key].IsCompleted).ToArray())
                {
                    var value = await running[id].ConfigureAwait(false);
                    running.Remove(id);
                    if (!allowed.Contains(id))
                        continue;
                    readings[id] = value;
                    schedule.Complete(id, value.Available, now);
                    changed = true;
                    report("READING", id + "|" + value.Milliseconds.ToString(CultureInfo.InvariantCulture) + "|" +
                        (value.Exit?.Encode() ?? "-"));
                }
                if (changed)
                {
                    var latency = readings.ToDictionary(pair => pair.Key, pair => pair.Value.Milliseconds);
                    var countries = readings.ToDictionary(pair => pair.Key, pair => pair.Value.Exit?.Country);
                    var failed = new List<string>();
                    bool checking = false;
                    foreach (var route in plan.Routes)
                    {
                        lastWorking.TryGetValue(route.Id, out var previous);
                        var choice = plan.Choose(route, latency, previous, closed, now, countries);
                        string id = choice.Selected;
                        if (!selected.TryGetValue(route.Id, out var prior) || id != prior)
                        {
                            var tag = id == ExitRoute.Block || id == ExitRoute.Direct ? id : "cap-" + id;
                            await control.Select(route.Tag, tag, cancel).ConfigureAwait(false);
                            selected[route.Id] = id;
                            if (id != ExitRoute.Block)
                                lastWorking[route.Id] = id;
                        }
                        PublishRoute(route.Id, choice, previous);
                        if (choice.Pending || id == ExitRoute.Direct && !readings.ContainsKey(id))
                            checking = true;
                        else if (id == ExitRoute.Block || id == ExitRoute.Direct && !readings[id].Available)
                            failed.Add(route.Id);
                    }
                    string state = !routed ? "DEGRADED" : failed.Count > 0 ? "PARTIAL" : checking ? "STARTING" : "ONLINE";
                    var message = !routed ? "Windows пока не выбрала туннель. Проверьте другие VPN и дождитесь восстановления маршрутов." :
                        failed.Count > 0 ? string.Join(",", failed) :
                        checking ? "Проверяем выходы…" : "Выбранные подключения проверены.";
                    if (last != state + message)
                    {
                        last = state + message;
                        report(state, message);
                    }
                    var used = selected.Values.Distinct().ToArray();
                    if (used.Length == 1 && readings.TryGetValue(used[0], out var active))
                    {
                        report("EXIT_IP", active.Exit?.Encode() ?? "-");
                        report("PING", active.Available ? active.Milliseconds.ToString(CultureInfo.InvariantCulture) : "-");
                    }
                    else
                    {
                        report("EXIT_IP", "-");
                        report("PING", "-");
                    }
                    first = false;
                }
                var packet = regions?.Update(changed, now, confirmed, readings);
                if (packet != null)
                    report("BROWSER", packet);
                foreach (var id in schedule.Take(now, Concurrency - running.Count, lastWorking.Values,
                    Permitted, running.ContainsKey))
                {
                    if (allowed.Add(id) && id != ExitRoute.Direct)
                        await control.Select("cap-" + id, "out-" + id, cancel).ConfigureAwait(false);
                    running[id] = measure(id == ExitRoute.Direct ? id : "cap-" + id, cancel);
                }
                if (await threshold.WaitAsync(250, cancel).ConfigureAwait(false))
                    lastFlush = long.MinValue;
            }
        }

        /// <summary>
        /// Не выдавать временное ожидание пробы за отказ направления на экране и в Chrome.
        /// </summary>
        /// <param name="group">Ключ селектора группы.</param>
        /// <param name="choice">Решение, применённое ядром.</param>
        /// <param name="previous">Последний работавший выход.</param>
        void PublishRoute(string group, RouteDecision choice, string previous)
        {
            if (choice.Pending)
            {
                if (confirmed.Remove(group))
                    report("PROBING", group);
                return;
            }
            if (confirmed.TryGetValue(group, out var shown) && shown == choice.Selected)
                return;
            confirmed[group] = choice.Selected;
            bool switched = previous != null && choice.Selected != ExitRoute.Block && previous != choice.Selected;
            var reason = switched ? "Выход изменился. Открытая передача может прерваться. " + choice.Reason : choice.Reason;
            report("ROUTE", group + "|" + choice.Selected + "|" + reason);
        }

        /// <summary>
        /// Сохранить только подтверждённые ответы приложений без служебных проверок.
        /// </summary>
        /// <param name="flow">Признаки фактического соединения ядра.</param>
        /// <param name="up">Прирост отправленного объёма в байтах.</param>
        /// <param name="down">Прирост полученного объёма в байтах.</param>
        /// <param name="firstResponse">Первое подтверждение доставки данных в этом потоке.</param>
        void Receive(TrafficFlow flow, long up, long down, bool firstResponse)
        {
            if (meter.Add(flow, up, down, TrafficDates.Local(clock())) && threshold.CurrentCount == 0)
                threshold.Release();
            if (!firstResponse || flow.Service || flow.Group == null ||
                flow.Domain == null && flow.Application == null)
                return;
            lock (observed)
            {
                if (observed.Count == 128)
                    observed.Dequeue();
                observed.Enqueue(new RouteObservation(flow));
            }
        }
    }
}
