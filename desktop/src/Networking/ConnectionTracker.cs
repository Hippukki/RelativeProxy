// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using RelativeProxy.EngineApi;

namespace RelativeProxy
{
    /// <summary>
    /// Соединить события открытия, прироста и закрытия одного потока, не складывая итог с уже учтёнными байтами.
    /// </summary>
    internal sealed class ConnectionTracker
    {
        /// <summary>
        /// Активные соединения по ключу экземпляра ядра.
        /// </summary>
        readonly Dictionary<string, TrafficFlow> active = new Dictionary<string, TrafficFlow>();

        /// <summary>
        /// Порядок вытеснения недавних закрытых ключей при повторе начального снимка.
        /// </summary>
        readonly Queue<string> order = new Queue<string>();

        /// <summary>
        /// Защита от двойной обработки закрытых потоков. История ядра ограничена тысячей записей.
        /// </summary>
        readonly HashSet<string> closed = new HashSet<string>();

        /// <summary>
        /// Передать только ещё не учтённые байты положительного направления и первое подтверждение ответа.
        /// </summary>
        /// <param name="batch">Начальный снимок или последующие события ядра.</param>
        /// <param name="receive">Обработчик приращений и первого ответа.</param>
        public void Receive(ConnectionEvents batch, Action<TrafficFlow, long, long, bool> receive)
        {
            if (batch.Reset)
            {
                var present = new HashSet<string>(batch.Events.Select(e => e.Id));
                foreach (var missing in active.Keys.Where(id => !present.Contains(id)).ToArray())
                    active.Remove(missing);
            }
            foreach (var e in batch.Events)
            {
                if (e.Id.Length == 0 || closed.Contains(e.Id))
                    continue;
                if (!active.TryGetValue(e.Id, out var flow))
                {
                    if (e.Connection == null)
                        continue;
                    active[e.Id] = flow = new TrafficFlow(e.Connection);
                }
                bool closing = e.Type == ConnectionEventType.Closed || e.Connection?.ClosedAt > 0;
                long up = e.Connection == null ? e.UplinkDelta : e.Connection.UplinkTotal - flow.Up;
                long down = e.Connection == null ? e.DownlinkDelta : e.Connection.DownlinkTotal - flow.Down;
                up = Math.Max(0, up);
                down = Math.Max(0, down);
                bool observed = flow.Down == 0 && down > 0;
                flow.Up += up;
                flow.Down += down;
                if (flow.Exit != null && (up > 0 || down > 0))
                    receive(flow, up, down, observed);
                if (closing)
                {
                    active.Remove(e.Id);
                    closed.Add(e.Id);
                    order.Enqueue(e.Id);
                    if (order.Count > 2048)
                        closed.Remove(order.Dequeue());
                }
            }
        }
    }
}
