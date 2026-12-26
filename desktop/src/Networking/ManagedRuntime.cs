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
        /// Уже показанные причины остановки. Причина может измениться без переключения селектора.
        /// </summary>
        readonly Dictionary<string, RouteDecision> stops = new Dictionary<string, RouteDecision>();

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
        /// Очередь первичных и повторных измерений сеанса.
        /// </summary>
        readonly ProbeSchedule schedule;

        /// <summary>
        /// Проверки, уже занявшие места в очереди. Результаты поступают независимо.
        /// </summary>
        readonly Dictionary<string, Task<ExitReading>> running = new Dictionary<string, Task<ExitReading>>();

        /// <summary>
        /// Разовая проверка страны не попадает в задержки, прогноз, журнал и выбор сервера.
        /// </summary>
        Task<string> origin;

        /// <summary>
        /// Последний опубликованный код состояния сеанса.
        /// </summary>
        string lastState;

        /// <summary>
        /// Последнее пояснение, в том числе список недоступных групп.
        /// </summary>
        string lastMessage;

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
            schedule = new ProbeSchedule(plan);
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
            var rest = plan.Routes.Single(route => route.Id == ExitRoute.Default);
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
                    if (cancel.IsCancellationRequested && !observer.IsCompleted)
                        await StopRoutes().ConfigureAwait(false);
                    events.Cancel();
                    try
                    { await observer.ConfigureAwait(false); }
                    catch (Exception) when (events.IsCancellationRequested) { }
                    FlushTraffic();
                    threshold.Dispose();
                }
            }
        }

        /// <summary>
        /// Остановить активные соединения перед отпиской от событий при ручном отключении.
        /// </summary>
        /// <returns>Задача ожидания последних приращений трафика с ограничением времени.</returns>
        async Task StopRoutes()
        {
            using (var deadline = new CancellationTokenSource(1400))
            {
                try
                {
                    var commands = plan.Routes.Select(route => control.Select(route.Tag, ExitRoute.Block, deadline.Token));
                    await Task.WhenAll(commands).ConfigureAwait(false);
                    await Task.Delay(300).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // После остановки ядра счётчики уже недоступны. Выгрузим ранее полученные данные.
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
            bool? lastReady = null;
            var blocked = new HashSet<string>();
            var unavailable = new HashSet<string>();
            long? lastFlush = null;
            while (!cancel.IsCancellationRequested)
            {
                if (observer.IsCompleted)
                {
                    await observer.ConfigureAwait(false);
                    if (!cancel.IsCancellationRequested)
                        throw new System.IO.IOException("Connection observer lost");
                    return;
                }

                long now = clock();
                var failures = new HashSet<string>();
                var capped = meter.Blocked(TrafficDates.Local(now), signals?.StorageFailed == true, failures);
                bool Permitted(string id) => id == ExitRoute.Direct || !plan.Expired(id, now) && !capped.Contains(id);

                // Закрыть общий выход до отправки событий, ожидания проб и выбора отдельных маршрутов.
                bool revoked = await CloseDenied(Permitted, cancel).ConfigureAwait(false);
                bool ready = signals?.RoutesReady ?? true;
                bool limitsChanged = !capped.SetEquals(blocked) || !failures.SetEquals(unavailable);
                bool changed = revoked || ready != lastReady || limitsChanged;
                lastReady = ready;
                if (changed || lastFlush != now)
                {
                    FlushTraffic();
                    lastFlush = now;
                }
                if (limitsChanged)
                {
                    blocked = capped;
                    unavailable = failures;
                    report("CAPS", string.Join(",", blocked));
                }
                FlushObservations();

                if (await CollectReadings(now).ConfigureAwait(false))
                    changed = true;
                if (changed)
                    await UpdateRoutes(now, blocked, unavailable, ready, cancel).ConfigureAwait(false);
                var packet = regions?.Update(changed, now, confirmed, readings);
                if (packet != null)
                    report("BROWSER", packet);

                if (origin != null && origin.IsCompleted)
                {
                    string country = await origin.ConfigureAwait(false);
                    origin = null;
                    if (ready && country != null)
                        report("ORIGIN", country);
                }
                await StartProbes(now, Permitted, ready, cancel).ConfigureAwait(false);
                if (await threshold.WaitAsync(250, cancel).ConfigureAwait(false))
                    lastFlush = null;
            }
        }

        /// <summary>
        /// Закрыть недоступные подписки и исчерпанные профили сразу для всех потребителей.
        /// </summary>
        /// <param name="permitted">Проверка срока действия и доступного лимита.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Истина, когда пришлось отозвать хотя бы одно разрешение.</returns>
        async Task<bool> CloseDenied(Func<string, bool> permitted, CancellationToken cancel)
        {
            var denied = allowed.Where(id => !permitted(id)).ToArray();
            foreach (var id in denied)
            {
                await control.Select(ExitRoute.SelectionTag(id), ExitRoute.Block, cancel).ConfigureAwait(false);
                allowed.Remove(id);
                readings.Remove(id);
                schedule.Forget(id);
            }
            return denied.Length != 0;
        }

        /// <summary>
        /// Передать накопленные примеры маршрутов без удержания блокировки во время записи.
        /// </summary>
        void FlushObservations()
        {
            RouteObservation[] events;
            lock (observed)
            {
                if (observed.Count == 0)
                    return;
                events = observed.ToArray();
                observed.Clear();
            }
            report("OBSERVED", Convert.ToBase64String(SettingsCodec.Write(events)));
        }

        /// <summary>
        /// Принять завершённые проверки, пропуская ответы по уже закрытым профилям.
        /// </summary>
        /// <param name="now">Время проверки в секундах Unix.</param>
        /// <returns>Истина, если обновились сведения хотя бы об одном выходе.</returns>
        async Task<bool> CollectReadings(long now)
        {
            bool changed = false;
            foreach (var probe in running.Where(pair => pair.Value.IsCompleted).ToArray())
            {
                var reading = await probe.Value.ConfigureAwait(false);
                string id = probe.Key;
                running.Remove(id);
                if (!allowed.Contains(id))
                    continue;

                readings[id] = reading;
                schedule.Complete(id, reading.Available, now);
                changed = true;
                report("READING", id + "|" + reading.Milliseconds.ToString(CultureInfo.InvariantCulture) + "|" +
                    (reading.Exit?.Encode() ?? "-"));
            }
            return changed;
        }

        /// <summary>
        /// Получить только код страны через выделенный вход без повтора при ошибке.
        /// </summary>
        /// <param name="cancel">Остановка сеанса.</param>
        /// <returns>Подтверждённая страна сети или отсутствие результата.</returns>
        async Task<string> ReadOrigin(CancellationToken cancel)
        {
            try
            {
                var response = await measure(TunnelConfig.OriginProbe, cancel).ConfigureAwait(false);
                return response.Available ? response.Exit?.Country : null;
            }
            catch (Exception)
            {
                // Отказ иллюстрации не должен прервать подключение.
                return null;
            }
        }

        /// <summary>
        /// Занять свободные места первичными и повторными проверками разрешённых серверов.
        /// </summary>
        /// <param name="now">Время проверки в секундах Unix.</param>
        /// <param name="permitted">Проверка срока действия и доступного лимита.</param>
        /// <param name="ready">Системные маршруты подтверждены.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Задача запуска измерений без ожидания их результатов.</returns>
        async Task StartProbes(long now, Func<string, bool> permitted, bool ready, CancellationToken cancel)
        {
            if (ready && running.Count < Concurrency && schedule.TakeOrigin(confirmed.Values.Any(plan.Servers.ContainsKey)))
                origin = ReadOrigin(cancel);
            int capacity = Concurrency - running.Count - (origin == null ? 0 : 1);
            foreach (var id in schedule.Take(now, capacity, lastWorking.Values, permitted, running.ContainsKey))
            {
                string tag = ExitRoute.SelectionTag(id);
                if (allowed.Add(id) && id != ExitRoute.Direct)
                    await control.Select(tag, ExitRoute.OutboundPrefix + id, cancel).ConfigureAwait(false);
                running[id] = measure(tag, cancel);
            }
        }

        /// <summary>
        /// Применить решения по группам и опубликовать только подтверждённые назначения.
        /// </summary>
        /// <param name="now">Время проверки в секундах Unix.</param>
        /// <param name="blocked">Профили, остановленные ограничениями расхода.</param>
        /// <param name="unavailable">Профили, заблокированные из-за недоступного архива.</param>
        /// <param name="ready">Windows направляет трафик в туннель.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Задача применения изменившихся маршрутов.</returns>
        async Task UpdateRoutes(long now, ISet<string> blocked, ISet<string> unavailable,
            bool ready, CancellationToken cancel)
        {
            var latency = readings.ToDictionary(pair => pair.Key, pair => pair.Value.Milliseconds);
            var countries = readings.ToDictionary(pair => pair.Key, pair => pair.Value.Exit?.Country);
            var failed = new List<string>();
            bool checking = false;
            foreach (var route in plan.Routes)
            {
                lastWorking.TryGetValue(route.Id, out var previous);
                var choice = plan.Choose(route, latency, previous, blocked, now, countries).WithAccounting(unavailable);
                await ApplyRoute(route, choice.Selected, cancel).ConfigureAwait(false);
                PublishRoute(route.Id, choice);

                if (choice.Pending)
                    checking = true;
                else if (choice.Selected == ExitRoute.Block)
                    failed.Add(route.Id);
                else if (choice.Selected == ExitRoute.Direct)
                {
                    if (!readings.TryGetValue(ExitRoute.Direct, out var direct))
                        checking = true;
                    else if (!direct.Available)
                        failed.Add(route.Id);
                }
            }
            PublishState(ready, failed, checking);
            PublishCommonExit();
        }

        /// <summary>
        /// Дождаться подтверждения ядра до изменения состояния группы.
        /// </summary>
        /// <param name="route">Маршрут, для которого принято решение.</param>
        /// <param name="id">Выбранный выход либо явная остановка.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Задача переключения при смене назначения.</returns>
        async Task ApplyRoute(ExitRoute route, string id, CancellationToken cancel)
        {
            if (selected.TryGetValue(route.Id, out var current) && id == current)
                return;
            await control.Select(route.Tag, ExitRoute.SelectionTag(id), cancel).ConfigureAwait(false);
            selected[route.Id] = id;
            if (id != ExitRoute.Block)
                lastWorking[route.Id] = id;
        }

        /// <summary>
        /// Выбрать наиболее важное сообщение о доступности сеанса.
        /// </summary>
        /// <param name="ready">Windows направляет трафик в туннель.</param>
        /// <param name="failed">Группы без работающего выхода.</param>
        /// <param name="checking">Есть незавершённые первичные проверки.</param>
        void PublishState(bool ready, List<string> failed, bool checking)
        {
            if (!ready)
                ReportState("DEGRADED", "Windows пока не выбрала туннель. Проверьте другие VPN и дождитесь восстановления маршрутов.");
            else if (failed.Count > 0)
                ReportState("PARTIAL", string.Join(",", failed));
            else if (checking)
                ReportState("STARTING", "Проверяем выходы…");
            else
                ReportState("ONLINE", "Выбранные подключения проверены.");
        }

        /// <summary>
        /// Передать изменение состояния, включая смену состава недоступных групп.
        /// </summary>
        /// <param name="state">Код события сетевого процесса.</param>
        /// <param name="message">Безопасное пояснение или идентификаторы групп.</param>
        void ReportState(string state, string message)
        {
            if (lastState == state && lastMessage == message)
                return;
            lastState = state;
            lastMessage = message;
            report(state, message);
        }

        /// <summary>
        /// Показать единый IP и задержку только при совпадении выходов всех маршрутов.
        /// </summary>
        void PublishCommonExit()
        {
            var used = selected.Values.Distinct().Take(2).ToArray();
            if (used.Length == 1 && readings.TryGetValue(used[0], out var active))
            {
                report("EXIT_IP", active.Exit?.Encode() ?? "-");
                report("PING", active.Available ? active.Milliseconds.ToString(CultureInfo.InvariantCulture) : "-");
                return;
            }
            report("EXIT_IP", "-");
            report("PING", "-");
        }

        /// <summary>
        /// Не выдавать временное ожидание пробы за отказ направления на экране и в Chrome.
        /// </summary>
        /// <param name="group">Ключ селектора группы.</param>
        /// <param name="choice">Решение, применённое ядром.</param>
        void PublishRoute(string group, RouteDecision choice)
        {
            if (choice.Pending)
            {
                stops.Remove(group);
                if (confirmed.Remove(group))
                    report("PROBING", group);
                return;
            }
            if (choice.Selected == ExitRoute.Block)
            {
                if (stops.TryGetValue(group, out var previous) && previous.Reason == choice.Reason &&
                    previous.LimitedProfile == choice.LimitedProfile && previous.AccountingUnavailable == choice.AccountingUnavailable)
                    return;
                stops[group] = choice;
                lastMessage = null;
            }
            else
            {
                stops.Remove(group);
                if (confirmed.TryGetValue(group, out var shown) && shown == choice.Selected)
                    return;
            }
            confirmed[group] = choice.Selected;
            report("ROUTE", RouteReport.Encode(group, plan.Settings.Revision, choice));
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
