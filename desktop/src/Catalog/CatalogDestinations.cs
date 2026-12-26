// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Назначения одного снимка для сравнения. Использует итоговые условия и разрешённые выходы ядра.
    /// </summary>
    internal sealed class CatalogDestinations
    {
        /// <summary>
        /// Индекс с учётом ручных исключений.
        /// </summary>
        readonly RuleIndex index;

        /// <summary>
        /// Подписи групп и риски с учётом закрепления и резервов.
        /// </summary>
        readonly Dictionary<string, (string Text, bool Risk, bool Paid)> labels;

        /// <summary>
        /// Программы, чьи обычные правила сработают при отсутствии более точного домена.
        /// </summary>
        readonly ExitRoute[] applications;

        /// <summary>
        /// Требуется ли пояснить выбор по приложению для этого снимка.
        /// </summary>
        public bool DependsOnApp { get; private set; }

        /// <summary>
        /// Приложения с безусловным исключением обходят доменные правила.
        /// </summary>
        public bool HasDirectOverride { get; }

        /// <summary>
        /// Даже при одном подключении сравниваем настройки для будущего режима групп.
        /// </summary>
        /// <param name="settings">Настройки одной ревизии.</param>
        public CatalogDestinations(ClientSettings settings)
        {
            if (settings.Single)
            {
                settings = settings.Copy();
                settings.Single = false;
            }
            var plan = new SessionPlan(settings);
            index = plan.Index;
            labels = Targets(plan);
            HasDirectOverride = plan.Routes.Any(route => route.AlwaysDirect);
            applications = plan.Routes.Where(route => !route.AlwaysDirect && route.Applications.Length > 0)
                .OrderByDescending(route => labels[route.Id].Paid)
                .ThenByDescending(route => labels[route.Id].Risk)
                .ToArray();
        }

        /// <summary>
        /// Прямое исключение остаётся отдельным от условного выхода.
        /// </summary>
        /// <param name="item">Условие до или после изменения.</param>
        /// <returns>Владелец и подпись либо условное назначение для неизвестного процесса.</returns>
        public (string Id, string Text, bool Risk) Resolve(RouteMember item)
        {
            var group = index.ConditionGroup(item);
            if (group == null && applications.Length > 0)
            {
                DependsOnApp = true;
                return (null, "по правилу приложения, иначе " + labels[index.Rest.Id].Text, true);
            }
            string id = (group ?? index.Rest).Id;
            var target = labels[id];
            return (group?.Id, target.Text, target.Risk);
        }

        /// <summary>
        /// Группирует возможные назначения один раз для всех адресов без совпадения.
        /// </summary>
        /// <param name="compact">Ограничить число примеров для сводки.</param>
        /// <returns>Программы и их выходы, начиная с платных.</returns>
        public IEnumerable<string> Programs(bool compact)
        {
            if (!DependsOnApp)
                yield break;
            foreach (var route in compact ? applications.Take(2) : applications)
            {
                string names = compact && route.Applications.Length > 1 ?
                    route.Applications[0] + " и ещё " + (route.Applications.Length - 1) :
                    string.Join(", ", route.Applications);
                yield return names + " → " + labels[route.Id].Text;
            }
            if (compact && applications.Length > 2)
                yield return "Другие назначения — в полном списке.";
        }

        /// <summary>
        /// Вычисляет подписи один раз на группу с учётом закрепления и разрешённого резерва.
        /// </summary>
        /// <param name="plan">План с проверенными выходами.</param>
        /// <returns>Описание и признак риска изменения направления.</returns>
        static Dictionary<string, (string Text, bool Risk, bool Paid)> Targets(SessionPlan plan)
        {
            var labels = new Dictionary<string, (string, bool, bool)>();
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
                labels.Add(group.Id, (title + " · " + direction, route.AllowDirect || paid || route.Servers.Length == 0, paid));
            }
            return labels;
        }
    }
}
