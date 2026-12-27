// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Сводка рисков и полный состав изменений после разрешения конфликтов.
    /// </summary>
    internal sealed class CatalogImpact
    {
        /// <summary>
        /// Условия и назначения без сокращений для отдельного просмотра.
        /// </summary>
        public readonly List<string> Details = new List<string>();

        /// <summary>
        /// Примеры с потерей покрытия, переходом на платный, прямой или недоступный выход.
        /// </summary>
        public readonly List<string> Summary = new List<string>();

        /// <summary>
        /// Число изменённых условий, требующих внимания.
        /// </summary>
        public int Risks => warnings.Count;

        /// <summary>
        /// Риски группируются только в сводке. В подробностях остаётся каждое условие.
        /// </summary>
        readonly List<(string Name, string Direction)> warnings = new List<(string, string)>();

        /// <summary>
        /// Сколько условий появится в наборах.
        /// </summary>
        public int Added { get; private set; }

        /// <summary>
        /// Сколько условий будет исключено.
        /// </summary>
        public int Removed { get; private set; }

        /// <summary>
        /// Строит сводку и полный список из одной пары снимков.
        /// </summary>
        /// <param name="before">Настройки перед изменением.</param>
        /// <param name="after">Проверяемый черновик.</param>
        /// <returns>Последствия принятия изменений.</returns>
        public static CatalogImpact Compare(ClientSettings before, ClientSettings after)
        {
            var impact = new CatalogImpact();
            if (before.Catalog == after.Catalog)
                return impact;

            var original = new CatalogDestinations(before);
            var updated = new CatalogDestinations(after);
            var previous = Assignments(before, ServiceCatalog.Read(before.Catalog));
            var next = Assignments(after, ServiceCatalog.Read(after.Catalog));
            foreach (var id in previous.Keys.Union(next.Keys))
            {
                previous.TryGetValue(id, out var first);
                next.TryGetValue(id, out var last);
                var from = Keys(first);
                var to = Keys(last);
                var removed = from.Keys.Except(to.Keys).ToArray();
                var added = to.Keys.Except(from.Keys).ToArray();
                if (removed.Length + added.Length == 0 && first?.Coverage == last?.Coverage && first?.Release == last?.Release)
                    continue;

                impact.Details.Add((last ?? first).Name + " · " + (first?.Release ?? "локально") +
                    " → " + (last == null ? "снято" : last.Release ?? "локально"));
                if (last != null)
                    impact.Details.Add(last.Coverage);
                foreach (var key in removed)
                    impact.Record(from[key], false, original, updated);
                foreach (var key in added)
                    impact.Record(to[key], true, original, updated);
            }
            impact.Summarize(original, updated);
            return impact;
        }

        /// <summary>
        /// Показывает переход для одного условия, сохраняя различие полного хоста и суффикса.
        /// </summary>
        /// <param name="item">Условие набора.</param>
        /// <param name="added">Признак добавления.</param>
        /// <param name="original">Прежние назначения.</param>
        /// <param name="updated">Новые назначения.</param>
        void Record(RouteMember item, bool added, CatalogDestinations original, CatalogDestinations updated)
        {
            if (added)
                Added++;
            else
                Removed++;
            var from = original.Resolve(item);
            var to = updated.Resolve(item);
            bool lost = to.Id == null && from.Id != null;
            bool warning = lost || from.Id != to.Id && to.Risk;
            string direction = from.Text + " → " + to.Text + (lost ? " · потеря покрытия" : "");
            Details.Add((added ? "+ " : "− ") + (warning ? "⚠ " : "") + item.Kind + ":" + item.Name + "   " + direction);
            if (warning)
                warnings.Add((item.Name, direction));
        }

        /// <summary>
        /// Объединяет совпадающие направления и показывает возможные выходы приложений один раз.
        /// </summary>
        /// <param name="original">Прежние назначения.</param>
        /// <param name="updated">Новые назначения.</param>
        void Summarize(CatalogDestinations original, CatalogDestinations updated)
        {
            if (Details.Count == 0)
                return;
            foreach (var group in warnings.GroupBy(item => item.Direction).Take(2))
            {
                string hosts = string.Join(", ", group.Take(2).Select(item => item.Name));
                if (group.Count() > 2)
                    hosts += " и ещё " + (group.Count() - 2);
                Summary.Add(hosts + "\n" + group.Key);
            }
            if (updated.DependsOnApp)
            {
                const string title = "После изменения · по правилу приложения";
                Summary.Add(title + "\n" + string.Join("\n", updated.Programs(true)));
                Details.Add(title);
                Details.AddRange(updated.Programs(false));
            }
            if (original.DependsOnApp)
            {
                Details.Add("До изменения · по правилу приложения");
                Details.AddRange(original.Programs(false));
            }
            if (original.HasDirectOverride || updated.HasDirectOverride)
                Details.Add("«Всегда напрямую» для программы важнее доменных условий.");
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
    }
}
