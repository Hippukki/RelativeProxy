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
        /// Временные порты и ключи этого экземпляра sing-box.
        /// </summary>
        readonly EnginePorts ports;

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
        /// Профили, допущенные к использованию в текущем сеансе.
        /// </summary>
        readonly HashSet<string> allowed = new HashSet<string>();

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
        public ManagedRuntime(SessionPlan plan, EnginePorts ports, EngineControl control, Action<string, string> report)
        {
            this.plan = plan;
            this.ports = ports;
            this.control = control;
            this.report = report;
        }

        /// <summary>
        /// Открывать направления независимо. Недоступный сервер не отменяет проверку остальных.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Задача до отмены или отказа канала управления.</returns>
        public async Task Run(CancellationToken cancel)
        {
            var rest = plan.Routes.Single(r => r.Id == ExitRoute.Default);
            await control.Ready(rest.DirectOnly ? ExitRoute.Direct : ExitRoute.Block, cancel).ConfigureAwait(false);
            var next = new Dictionary<string, long>();
            var running = new Dictionary<string, Task<ExitReading>>();
            var outputs = plan.Servers.Keys.ToList();
            if (plan.Routes.Any(r => r.AllowDirect))
                outputs.Add(ExitRoute.Direct);
            foreach (var id in outputs)
                next[id] = 0;
            bool first = true;
            string last = null;
            while (!cancel.IsCancellationRequested)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                bool changed = first;
                foreach (string id in outputs)
                {
                    bool open = id == ExitRoute.Direct || !plan.Expired(id, now);
                    if (open != allowed.Contains(id))
                    {
                        if (id != ExitRoute.Direct)
                            await control.Select("cap-" + id, open ? "out-" + id : ExitRoute.Block, cancel).ConfigureAwait(false);
                        if (open)
                            allowed.Add(id);
                        else
                            allowed.Remove(id);
                        readings.Remove(id);
                        changed = true;
                    }
                    if (running.TryGetValue(id, out var job) && job.IsCompleted)
                    {
                        running.Remove(id);
                        var value = await job.ConfigureAwait(false);
                        if (open)
                        {
                            readings[id] = value;
                            next[id] = now + (value.Available ? 45 : 10);
                            changed = true;
                            report("READING", id + "|" + value.Milliseconds.ToString(CultureInfo.InvariantCulture) + "|" +
                                (value.Exit?.Encode() ?? "-"));
                        }
                    }
                }
                if (changed)
                {
                    foreach (var route in plan.Routes)
                    {
                        string id = route.DirectOnly ? ExitRoute.Direct :
                            route.Servers.FirstOrDefault(k => readings.TryGetValue(k, out var value) && value.Available);
                        if (!selected.TryGetValue(route.Id, out var previous) || id != previous)
                        {
                            var tag = id == null ? ExitRoute.Block : id == ExitRoute.Direct ? id : "cap-" + id;
                            await control.Select(route.Tag, tag, cancel).ConfigureAwait(false);
                            selected[route.Id] = id;
                            report("ROUTE", route.Id + "|" + (id ?? ExitRoute.Block));
                        }
                    }
                    bool waiting = outputs.Any(id => allowed.Contains(id) && !readings.ContainsKey(id));
                    bool failed = selected.Values.Any(id => id == null || !readings.TryGetValue(id, out var r) || !r.Available);
                    string state = !failed ? "ONLINE" : waiting ? "STARTING" : "DEGRADED";
                    if (last != state)
                    {
                        last = state;
                        report(state, state == "ONLINE" ? "Выбранные подключения проверены." :
                            state == "STARTING" ? "Проверяем выходы…" : "Нет подтверждения связи. Проверки продолжатся.");
                    }
                    if (plan.Settings.ActiveId != null && readings.TryGetValue(plan.Settings.ActiveId, out var active))
                    {
                        report("EXIT_IP", active.Exit?.Encode() ?? "-");
                        report("PING", active.Available ? active.Milliseconds.ToString(CultureInfo.InvariantCulture) : "-");
                    }
                    first = false;
                }
                foreach (var id in outputs.Where(id => allowed.Contains(id) && !running.ContainsKey(id) && next[id] <= now)
                    .OrderBy(id => next[id]).Take(Math.Max(0, Concurrency - running.Count)))
                    running[id] = ExitReading.Measure(ports, id == ExitRoute.Direct ? id : "cap-" + id, cancel);
                await Task.Delay(250, cancel).ConfigureAwait(false);
            }
        }
    }
}
