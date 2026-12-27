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
        /// Снять сведения о соединении, не передавая объект gRPC в расчёты трафика.
        /// </summary>
        /// <param name="entry">Сообщение ядра.</param>
        /// <returns>Данные для счётчиков и проверки маршрута.</returns>
        public static TrafficFlow Flow(Connection entry) => new TrafficFlow(entry.ChainList, entry.Outbound,
            entry.Inbound, entry.Domain, entry.Destination, entry.ProcessInfo?.ProcessPath);

        /// <summary>
        /// Передать только ещё не учтённые байты положительного направления и первое подтверждение ответа.
        /// </summary>
        /// <param name="batch">Начальный снимок или последующие события ядра.</param>
        /// <param name="receive">Обработчик приращений и первого ответа.</param>
        public void Receive(ConnectionEvents batch, Action<TrafficFlow, long, long, bool> receive)
        {
            if (batch.Reset)
            {
                var present = new HashSet<string>(batch.Events.Select(connectionEvent => connectionEvent.Id));
                foreach (var missing in active.Keys.Where(id => !present.Contains(id)).ToArray())
                    active.Remove(missing);
            }
            foreach (var connectionEvent in batch.Events)
            {
                if (connectionEvent.Id.Length == 0 || closed.Contains(connectionEvent.Id))
                    continue;
                if (!active.TryGetValue(connectionEvent.Id, out var flow))
                {
                    if (connectionEvent.Connection == null)
                        continue;
                    active[connectionEvent.Id] = flow = Flow(connectionEvent.Connection);
                }
                bool closing = connectionEvent.Type == ConnectionEventType.Closed || connectionEvent.Connection?.ClosedAt > 0;
                long up = connectionEvent.Connection == null
                    ? connectionEvent.UplinkDelta
                    : connectionEvent.Connection.UplinkTotal - flow.Up;
                long down = connectionEvent.Connection == null
                    ? connectionEvent.DownlinkDelta
                    : connectionEvent.Connection.DownlinkTotal - flow.Down;
                up = Math.Max(0, up);
                down = Math.Max(0, down);
                bool observed = flow.Down == 0 && down > 0;
                flow.Up += up;
                flow.Down += down;
                if (flow.Exit != null && (up > 0 || down > 0))
                    receive(flow, up, down, observed);
                if (closing)
                {
                    active.Remove(connectionEvent.Id);
                    closed.Add(connectionEvent.Id);
                    order.Enqueue(connectionEvent.Id);
                    if (order.Count > 2048)
                        closed.Remove(order.Dequeue());
                }
            }
        }
    }
}
