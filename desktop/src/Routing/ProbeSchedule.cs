// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Очередь измерений без монополии одной большой группы. Хранится только в пределах сеанса.
    /// </summary>
    internal sealed class ProbeSchedule
    {
        /// <summary>
        /// Разрешённые назначения для определения первого кандидата каждой группы.
        /// </summary>
        readonly ExitRoute[] routes;

        /// <summary>
        /// Срок повторной проверки по фактическому выходу в секундах Unix.
        /// </summary>
        readonly Dictionary<string, long> deadlines = new Dictionary<string, long>();

        /// <summary>
        /// Счётчик последовательных приоритетных проверок, пока есть ожидающие альтернативы.
        /// </summary>
        int priorityRun;

        /// <summary>
        /// Все уникальные выходы. Прямой нужен только при явном разрешении в маршруте.
        /// </summary>
        public readonly string[] Outputs;

        /// <summary>
        /// Построить порядок кандидатов по маршрутам независимо от последовательности ответа подписки.
        /// </summary>
        /// <param name="plan">Разрешённые направления этого сеанса.</param>
        public ProbeSchedule(SessionPlan plan)
        {
            routes = plan.Routes;
            var direct = routes.Any(route => route.AllowDirect) ? new[] { ExitRoute.Direct } : Array.Empty<string>();
            Outputs = direct.Concat(plan.Servers.Keys).Distinct().ToArray();
            originPending = direct.Length == 0 && plan.Servers.Count != 0;
        }

        /// <summary>
        /// При наличии штатного прямого измерения отдельная проверка не нужна.
        /// </summary>
        bool originPending;

        /// <summary>
        /// Отвести одно место после подключения первого сервера. Не повторять даже при неудаче.
        /// </summary>
        /// <param name="connected">Подтверждён хотя бы один рабочий выход.</param>
        /// <returns>Разрешён ли однократный запрос в этом сеансе.</returns>
        public bool TakeOrigin(bool connected)
        {
            if (!originPending || !connected)
                return false;
            originPending = false;
            return true;
        }

        /// <summary>
        /// Доступные узлы проверяются реже недоступных.
        /// </summary>
        /// <param name="id">Ключ проверенного выхода.</param>
        /// <param name="available">Получен ответ на проверку.</param>
        /// <param name="now">Момент получения ответа в секундах Unix.</param>
        public void Complete(string id, bool available, long now) => deadlines[id] = now + (available ? 20 : 8);

        /// <summary>
        /// После возобновления разрешения обязательно перепроверить сервер.
        /// </summary>
        /// <param name="id">Выход с отозванным разрешением.</param>
        public void Forget(string id) => deadlines.Remove(id);

        /// <summary>
        /// Выделить время каждому направлению и оставить место для поиска разрешённых альтернатив.
        /// </summary>
        /// <param name="now">Момент опроса в секундах Unix.</param>
        /// <param name="capacity">Свободные места для измерений.</param>
        /// <param name="active">Серверы, недавно выбранные маршрутами.</param>
        /// <param name="permitted">Проверка лимита и срока подписки.</param>
        /// <param name="running">Проверка наличия уже запущенной пробы.</param>
        /// <returns>Выходы, измерение которых можно начать сейчас.</returns>
        public IEnumerable<string> Take(long now, int capacity, IEnumerable<string> active,
            Func<string, bool> permitted, Func<string, bool> running)
        {
            if (capacity <= 0)
                yield break;
            long Deadline(string id) => deadlines.TryGetValue(id, out long value) ? value : 0;
            var due = Outputs.Where(id => permitted(id) && !running(id)).Where(id =>
            {
                long time = Deadline(id);
                return time <= now || time > now + 20;
            }).OrderBy(Deadline).ToArray();
            if (due.Length == 0)
                yield break;

            var priority = new HashSet<string>(active) { ExitRoute.Direct };
            foreach (var route in routes)
            {
                string first = route.Servers.FirstOrDefault(permitted);
                if (first != null)
                    priority.Add(first);
            }
            var primary = new Queue<string>(due.Where(priority.Contains));
            var secondary = new Queue<string>(due.Where(id => !priority.Contains(id)));
            while (capacity-- > 0 && primary.Count + secondary.Count != 0)
            {
                if (primary.Count == 0 || priorityRun >= 3 && secondary.Count > 0)
                {
                    priorityRun = 0;
                    yield return secondary.Dequeue();
                }
                else
                {
                    priorityRun = secondary.Count == 0 ? 0 : priorityRun + 1;
                    yield return primary.Dequeue();
                }
            }
        }
    }
}
