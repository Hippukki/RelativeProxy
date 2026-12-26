// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace RelativeProxy
{
    /// <summary>
    /// Счётчик сеанса. История и пороги привязаны к выходам, а не к текущим группам.
    /// </summary>
    internal sealed class TrafficMeter
    {
        /// <summary>
        /// Один замок для событий ядра и чтения ограничений из контроллера.
        /// </summary>
        readonly object sync = new object();

        /// <summary>
        /// Снимок для определения категории реальных соединений.
        /// </summary>
        readonly SessionPlan plan;

        /// <summary>
        /// Признаки активных соединений. Слабые ключи не продлевают хранение адресов после закрытия.
        /// </summary>
        readonly ConditionalWeakTable<TrafficFlow, TrafficCategory> categories =
            new ConditionalWeakTable<TrafficFlow, TrafficCategory>();

        /// <summary>
        /// Действующие настройки предупреждений и приостановки.
        /// </summary>
        readonly Dictionary<string, TrafficLimit> limits;

        /// <summary>
        /// Суммы текущих периодов по каждому ограниченному профилю.
        /// </summary>
        readonly Dictionary<string, TrafficSeed> budgets;

        /// <summary>
        /// Новые дневные значения до передачи пользовательскому процессу.
        /// </summary>
        readonly Dictionary<int, Dictionary<string, TrafficRow>> pending = new Dictionary<int, Dictionary<string, TrafficRow>>();

        /// <summary>
        /// Метки, подлежащие сохранению перед уведомлением.
        /// </summary>
        readonly Dictionary<int, List<string>> alerts = new Dictionary<int, List<string>>();

        /// <summary>
        /// Восстановить начальное состояние лимитов перед разрешением хотя бы одного профиля.
        /// </summary>
        /// <param name="plan">Состав активного сеанса.</param>
        /// <param name="initial">Состояние периодов до открытия выходов.</param>
        /// <param name="today">Текущая дата в часовом поясе устройства.</param>
        public TrafficMeter(SessionPlan plan, IEnumerable<TrafficSeed> initial, DateTime today)
        {
            this.plan = plan;
            limits = plan.Settings.Limits.Where(limit => plan.Servers.ContainsKey(limit.Profile)).ToDictionary(limit => limit.Profile);
            budgets = initial.Where(seed => limits.ContainsKey(seed.Profile)).ToDictionary(seed => seed.Profile);
            foreach (var limit in limits.Values)
            {
                if (!budgets.TryGetValue(limit.Profile, out var budget))
                    budgets.Add(limit.Profile, budget = new TrafficSeed
                    {
                        Profile = limit.Profile,
                        Period = TrafficDates.Key(TrafficDates.Period(today, limit.Day)),
                        Unavailable = true
                    });
                ClientSettings.Require(budget.Used >= 0);
                TrafficDates.Date(budget.Period);
                Evaluate(budget, limit, today, 0);
            }
        }

        /// <summary>
        /// Обновить период и вернуть признак нового предупреждения или достижения отсечки.
        /// </summary>
        /// <param name="budget">Изменяемые показатели расчётного периода.</param>
        /// <param name="limit">Параметры локального пакета.</param>
        /// <param name="today">Текущая дата в часовом поясе устройства.</param>
        /// <param name="bytes">Объём в байтах.</param>
        /// <returns>Истина при новом предупреждении или необходимости закрыть выход.</returns>
        bool Evaluate(TrafficSeed budget, TrafficLimit limit, DateTime today, long bytes)
        {
            int period = TrafficDates.Key(TrafficDates.Period(today, limit.Day));
            if (period > budget.Period)
            {
                budget.Period = period;
                budget.Used = 0;
                budget.Warned = false;
                budget.Unavailable = false;
            }
            if (budget.Unavailable)
                return false;
            bool open = budget.Used < limit.Bytes;
            budget.Used = checked(budget.Used + bytes);
            if (!budget.Warned && (decimal)budget.Used * 100 >= (decimal)limit.Bytes * limit.Warn)
            {
                budget.Warned = true;
                var day = TrafficDates.Key(today);
                if (!alerts.TryGetValue(day, out var list))
                    alerts.Add(day, list = new List<string>());
                list.Add(budget.Mark);
                return true;
            }
            return open && budget.Used >= limit.Bytes && limit.Stop;
        }

        /// <summary>
        /// Зарегистрировать прирост один раз. Служебные запросы учитываются в общем расходе профиля.
        /// </summary>
        /// <param name="flow">Соединение с подтверждённым направлением передачи.</param>
        /// <param name="up">Прирост отправленного объёма в байтах.</param>
        /// <param name="down">Прирост полученного объёма в байтах.</param>
        /// <param name="date">Местная календарная дата.</param>
        /// <returns>Истина, если контроллер должен немедленно отреагировать.</returns>
        public bool Add(TrafficFlow flow, long up, long down, DateTime date)
        {
            if (flow.Exit == null || up == 0 && down == 0)
                return false;
            int day = TrafficDates.Key(date);
            lock (sync)
            {
                if (!pending.TryGetValue(day, out var entries))
                    pending.Add(day, entries = new Dictionary<string, TrafficRow>());
                if (!categories.TryGetValue(flow, out var category))
                {
                    category = new TrafficCategory(plan, flow);
                    categories.Add(flow, category);
                }
                if (!entries.TryGetValue(category.Key, out var current))
                    entries.Add(category.Key, current = category.StartRow());
                current.Add(up, down);
                return budgets.TryGetValue(current.Profile, out var budget) &&
                    Evaluate(budget, limits[current.Profile], date, checked(up + down));
            }
        }

        /// <summary>
        /// Проверить начало следующего периода также в режиме ожидания без открытых передач.
        /// </summary>
        /// <param name="date">Местная календарная дата.</param>
        /// <returns>Ключи подключений с действующей остановкой.</returns>
        /// <param name="storageFailed">При сбое архива закрыть защищённые профили до переподключения.</param>
        /// <param name="unavailable">Приёмник ключей, закрытых из-за ошибки учёта.</param>
        public HashSet<string> Blocked(DateTime date, bool storageFailed = false, ISet<string> unavailable = null)
        {
            lock (sync)
            {
                var closed = new HashSet<string>();
                foreach (var budget in budgets.Values)
                {
                    var limit = limits[budget.Profile];
                    Evaluate(budget, limit, date, 0);
                    if (!limit.Stop)
                        continue;
                    bool failed = storageFailed || budget.Unavailable;
                    if (failed)
                        unavailable?.Add(budget.Profile);
                    if (failed || budget.Used >= limit.Bytes)
                        closed.Add(budget.Profile);
                }
                return closed;
            }
        }

        /// <summary>
        /// Передать порции отправителю, освобождая память до сериализации и записи.
        /// </summary>
        /// <returns>Новые порции в порядке обработки.</returns>
        public TrafficDay[] Drain()
        {
            lock (sync)
            {
                if (pending.Count == 0 && alerts.Count == 0)
                    return Array.Empty<TrafficDay>();
                var result = new List<TrafficDay>();
                foreach (int key in pending.Keys.Union(alerts.Keys))
                {
                    result.Add(new TrafficDay
                    {
                        Day = key,
                        Rows = pending.TryGetValue(key, out var rows) ? rows.Values.ToList() : new List<TrafficRow>(),
                        Alerts = alerts.TryGetValue(key, out var list) ? list : new List<string>()
                    });
                }
                pending.Clear();
                alerts.Clear();
                return result.ToArray();
            }
        }
    }
}
