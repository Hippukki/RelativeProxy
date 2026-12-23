// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор общего черновика прямых и проксируемых маршрутов.
    /// </summary>
    /// <remarks>До сохранения черновик может временно не содержать обязательного правила.</remarks>
    internal sealed class RouteEditor
    {
        /// <summary>
        /// Правила в порядке отображения.
        /// </summary>
        readonly List<RouteEntry> entries;

        /// <summary>
        /// Страница правил подключения через прокси.
        /// </summary>
        public readonly RoutePage Proxy = new RoutePage();

        /// <summary>
        /// Страница прямых подключений.
        /// </summary>
        public readonly RoutePage Direct = new RoutePage();

        /// <summary>
        /// Признак проксирования трафика без отдельного правила.
        /// </summary>
        public bool DefaultProxy { get; set; }

        /// <summary>
        /// Создать черновик без изменения действующих маршрутов.
        /// </summary>
        /// <param name="original">Исходный план.</param>
        public RouteEditor(TrafficPlan original)
        {
            entries = original.Items.ToList();
            DefaultProxy = original.DefaultProxy;
            RefreshPages();
        }

        /// <summary>
        /// Проверить черновик и зафиксировать правила.
        /// </summary>
        /// <returns>Независимый снимок правил для проверки или сохранения.</returns>
        public TrafficPlan BuildPlan() => new TrafficPlan(DefaultProxy, entries);

        /// <summary>
        /// Добавить правило или запросить подтверждение переноса.
        /// </summary>
        /// <param name="rule">Добавляемое правило.</param>
        /// <param name="confirmMove">Запрос согласия на смену маршрута.</param>
        /// <returns>Истина при изменении черновика.</returns>
        /// <exception cref="DisplayError">Правило уже есть в этом списке или превышен лимит.</exception>
        public bool TryAdd(RouteEntry rule, Func<bool> confirmMove)
        {
            var existing = entries.FirstOrDefault(entry => entry.Key.Equals(rule.Key, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (existing.Proxy == rule.Proxy)
                    throw new DisplayError("Правило уже есть в этом списке.");

                if (!confirmMove())
                    return false;

                entries.Remove(existing);
            }
            else
                TrafficPlan.CheckLimit(entries.Count + 1);

            InsertFirst(rule);
            return true;
        }

        /// <summary>
        /// Перенести правило в противоположный список.
        /// </summary>
        /// <param name="entry">Правило маршрутизации.</param>
        public void Move(RouteEntry entry)
        {
            if (entries.Remove(entry))
                InsertFirst(entry.Move());
        }

        /// <summary>
        /// Удалить правило из черновика.
        /// </summary>
        /// <param name="entry">Правило маршрутизации.</param>
        public void Remove(RouteEntry entry)
        {
            if (entries.Remove(entry))
                RefreshPages();
        }

        /// <summary>
        /// Поместить правило в начало списка и открыть первую страницу.
        /// </summary>
        /// <param name="entry">Правило маршрутизации.</param>
        void InsertFirst(RouteEntry entry)
        {
            entries.Insert(0, entry);
            var destination = entry.Proxy ? Proxy : Direct;
            destination.SelectPage(0);
            RefreshPages();
        }

        /// <summary>
        /// Обновить состав и номера страниц обоих списков.
        /// </summary>
        void RefreshPages()
        {
            Proxy.Update(entries.Where(entry => entry.Proxy));
            Direct.Update(entries.Where(entry => !entry.Proxy));
        }
    }
}
