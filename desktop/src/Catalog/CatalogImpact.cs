// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Итог сравнения после разрешения конфликтов. Один индекс определяет прогноз добавлений и потерь.
    /// </summary>
    internal static class CatalogImpact
    {
        /// <summary>
        /// Перечисляет изменения используемых условий и их новые назначения.
        /// </summary>
        /// <param name="before">Настройки перед изменением.</param>
        /// <param name="after">Подтверждаемый черновик.</param>
        /// <returns>Строки для просмотра пользователем.</returns>
        public static IEnumerable<string> Compare(ClientSettings before, ClientSettings after)
        {
            if (before.Catalog == after.Catalog)
                yield break;
            var old = ServiceCatalog.Read(before.Catalog);
            var proposed = ServiceCatalog.Read(after.Catalog);
            var original = ForGroups(before);
            var updated = ForGroups(after);
            var fromLabels = Targets(original);
            var toLabels = Targets(updated);
            string Change(RouteMember item)
            {
                var from = original.Index.Owner(item);
                var to = updated.Index.Owner(item);
                var destination = toLabels[to.Id];
                bool lost = to == updated.Index.Rest && from != original.Index.Rest;
                bool warn = lost || from.Id != to.Id && destination.Risk;
                return (warn ? "⚠ " : "") + item.Kind + ":" + item.Name + "   " +
                    fromLabels[from.Id].Text + " → " + destination.Text + (lost ? " · потеря покрытия" : "");
            }

            var previous = Assignments(before, old);
            var next = Assignments(after, proposed);
            foreach (var id in previous.Keys.Union(next.Keys))
            {
                previous.TryGetValue(id, out var first);
                next.TryGetValue(id, out var last);
                if (first?.Release == last?.Release && first?.Coverage == last?.Coverage &&
                    first != null && last != null && first.Members.Select(item => item.Key).SequenceEqual(last.Members.Select(item => item.Key)))
                    continue;
                var from = Keys(first);
                var to = Keys(last);
                yield return (last ?? first).Name + " · " + (first?.Release ?? "локально") + " → " +
                    (last == null ? "снято" : last.Release ?? "локально");
                if (last != null)
                    yield return last.Coverage;
                foreach (var key in from.Keys.Except(to.Keys))
                    yield return "− " + Change(from[key]);
                foreach (var key in to.Keys.Except(from.Keys))
                    yield return "+ " + Change(to[key]);
            }
        }

        /// <summary>
        /// Выбирает только сервисы с действующими ссылками.
        /// </summary>
        /// <param name="data">Снимок пользователя.</param>
        /// <param name="catalog">Закреплённые условия.</param>
        /// <returns>Назначения по стабильному ключу.</returns>
        static Dictionary<string, ServiceDefinition> Assignments(ClientSettings data, ServiceCatalog catalog) =>
            ServiceCatalog.Used(data).ToDictionary(id => id, catalog.Get);

        /// <summary>
        /// Тип ограничения входит в ключ.
        /// </summary>
        /// <param name="service">Старый или новый состав.</param>
        /// <returns>Условия одного сервиса.</returns>
        static Dictionary<string, RouteMember> Keys(ServiceDefinition service) =>
            service?.Members.ToDictionary(item => item.Key) ?? new Dictionary<string, RouteMember>();

        /// <summary>
        /// Сравнение отложенных групп в режиме одного подключения использует те же ограничения выходов.
        /// </summary>
        /// <param name="data">Снимок настроек.</param>
        /// <returns>План при включённых группах.</returns>
        static SessionPlan ForGroups(ClientSettings data)
        {
            if (!data.Single)
                return new SessionPlan(data);
            var draft = data.Copy();
            draft.Single = false;
            return new SessionPlan(draft);
        }

        /// <summary>
        /// Вычисляет подписи один раз на группу с учётом закрепления и разрешённого резерва.
        /// </summary>
        /// <param name="plan">План с проверенными выходами.</param>
        /// <returns>Описание и признак риска изменения направления.</returns>
        static Dictionary<string, (string Text, bool Risk)> Targets(SessionPlan plan)
        {
            var labels = new Dictionary<string, (string, bool)>();
            foreach (var route in plan.Routes)
            {
                var group = plan.Groups[route.Id];
                string title = route.Id == ExitRoute.Default ? "Остальной трафик" : group.Name;
                bool paid = route.Servers.Any(id => plan.Servers[id].IsProxy);
                string direction;
                if (route.DirectOnly)
                    direction = "напрямую";
                else if (route.Servers.Length == 0)
                    direction = "остановлено";
                else
                {
                    direction = plan.PoolFor(group)?.Name ?? plan.FindProfile(route.Servers[0]).Name;
                    if (paid)
                        direction += " · платный прокси";
                    if (route.AllowDirect)
                        direction += " · при отказе напрямую";
                }
                labels.Add(group.Id, (title + " · " + direction, route.AllowDirect || paid || route.Servers.Length == 0));
            }
            return labels;
        }
    }
}
