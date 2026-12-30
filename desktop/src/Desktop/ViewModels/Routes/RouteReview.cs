// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Единая проверка назначения перед записью профиля, маршрута или версии каталога.
    /// </summary>
    internal static class RouteReview
    {
        /// <summary>
        /// Запросить однозначное решение для пересекающихся условий.
        /// </summary>
        /// <param name="host">Владелец панелей.</param>
        /// <param name="conflict">Пересечение.</param>
        /// <param name="preferred">Редактируемая группа.</param>
        /// <returns>Выбранный идентификатор или отмена.</returns>
        static async Task<string> Resolve(SheetHost host, RuleConflict conflict, string preferred)
        {
            var sheet = new SheetViewModel("Пересечение правил", "Перенести");
            sheet.Note(conflict.Message, "Gold");
            sheet.Note(conflict.First.Services.Count == 0 ?
                "Запись останется только в выбранной группе. Если другая группа опустеет, она будет удалена." :
                "Для общего адреса или приложения добавится ручное правило. Остальной состав наборов сохранится.");
            var choices = new[] { conflict.First.Group, conflict.Second.Group };
            var selected = sheet.Add(new ChoiceField("Оставить в группе", choices.Select(group => group.Name).ToArray(),
                Array.FindIndex(choices, group => group.Id == preferred)));
            sheet.CanApply = selected.Index >= 0;
            selected.Changed = () => sheet.CanApply = selected.Index >= 0;
            return await host.Open(sheet) ? choices[selected.Index].Id : null;
        }

        /// <summary>
        /// Сравнить новую конфигурацию с действующими настройками и запросить подтверждение.
        /// </summary>
        /// <param name="client">Активный клиент.</param>
        /// <param name="before">Предыдущая ревизия.</param>
        /// <param name="next">Изменяемый черновик.</param>
        /// <param name="preferred">Группа в фокусе.</param>
        /// <param name="editedProfile">Профиль, для которого надо показать все назначения.</param>
        /// <returns>Можно продолжать применение.</returns>
        public static async Task<bool> Confirm(MainViewModel client, ClientSettings before, ClientSettings next,
            string preferred, string editedProfile = null)
        {
            var host = client.Sheets;
            if (!await RuleIndex.ResolveAsync(next, conflict => Resolve(host, conflict, preferred))) return false;
            var conflictGroup = next.AllGroups.FirstOrDefault(group => !group.Paused && ConnectionActions.OverlapsBackup(next, group));
            if (conflictGroup != null)
                throw new DisplayError("В группе «" + conflictGroup.Name + "» резерв совпадает с основным выходом. Выберите другой сервер.");
            var plan = new SessionPlan(next);
            var catalog = ServiceCatalog.Read(next.Catalog);
            bool running = client.Running != null;
            var body = new SheetViewModel("Перед применением", running ? "Сохранить на следующий запуск" : "Применить", true);
            if (next.Single)
            {
                body.Heading("Одно подключение · " + RouteText.Profile(next, next.Active));
                body.Note("Применяются только безусловные прямые исключения. Другие группы остаются в настройках." +
                    (next.Active?.Server.IsProxy == true ? " Прокси может расходовать платный пакет." : ""), "Gold");
            }
            if (before.Single && !next.Single)
                body.Note("Режим одного подключения сменится работой по правилам.", "Gold");
            var impact = CatalogImpact.Compare(before, next);
            if (impact.Details.Count > 0)
            {
                body.Heading("Каталог · +" + impact.Added + "  −" + impact.Removed);
                if (impact.Risks > 0) body.Note("Проверьте смену выхода · " + impact.Risks, "Gold");
                foreach (var example in impact.Summary) body.Note(example, "Text");
                body.Add(host.Action("Все изменения", "List", () => CatalogEditor.Details(host,
                    string.Join("\n", impact.Details), "Изменения каталога")));
            }
            foreach (var group in ChangedGroups(before, next, preferred, editedProfile))
                DescribeGroup(body, group, plan, catalog);
            var remaining = next.Groups.Select(group => group.Id).ToHashSet();
            foreach (var old in before.Groups.Where(group => !remaining.Contains(group.Id)))
                body.Note("Удаляется «" + old.Name + "». Для её записей будут действовать оставшиеся правила.", "Gold");
            body.Note(running ?
                "Сейчас работают прежние назначения. Изменения вступят в силу при следующем подключении. " +
                "Отключение всего туннеля вернёт обычные сетевые маршруты." :
                "Применится при подключении. Смена сервера может прервать уже открытую передачу.");
            return await host.Open(body);
        }

        /// <summary>
        /// Найти назначения, на которые повлияет сохранение, включая общие наборы и активный профиль.
        /// </summary>
        /// <param name="before">Сохранённые назначения.</param>
        /// <param name="next">Проверяемый черновик.</param>
        /// <param name="preferred">Редактируемая группа при наличии.</param>
        /// <param name="editedProfile">Ключ изменённого подключения.</param>
        /// <returns>Группы предпросмотра в порядке редактора.</returns>
        internal static IEnumerable<RouteGroup> ChangedGroups(ClientSettings before, ClientSettings next,
            string preferred, string editedProfile)
        {
            var prior = before.AllGroups.ToDictionary(group => group.Id);
            var oldPools = before.Pools.ToDictionary(pool => pool.Id);
            var changedPools = new HashSet<string>(next.Pools.Where(pool =>
                !oldPools.TryGetValue(pool.Id, out var previous) || !Same(previous, pool)).Select(pool => pool.Id));
            var affected = new HashSet<string>();
            if (editedProfile != null)
                affected.UnionWith(ConnectionActions.Affected(next, new[] { editedProfile }).Select(group => group.Id));

            bool catalogChanged = before.Catalog != next.Catalog;
            bool showAll = catalogChanged || before.Single != next.Single;
            foreach (var group in next.AllGroups)
            {
                if (next.Single && !group.AlwaysDirect)
                    continue;

                bool profileChanged = affected.Contains(group.Id) || group.Target == "active" && before.ActiveId != next.ActiveId;
                bool poolChanged = group.Target == "pool" && changedPools.Contains(group.Reference);
                if (showAll || group.Id == preferred || profileChanged || poolChanged ||
                    !prior.TryGetValue(group.Id, out var old) || !Same(group, old))
                    yield return group;
            }
        }

        /// <summary>
        /// Показать назначение, разрешённые резервы, риск расхода и отсутствие выхода.
        /// </summary>
        /// <param name="body">Область предпросмотра.</param>
        /// <param name="group">Затронутая группа.</param>
        /// <param name="plan">Маршруты после применения изменений.</param>
        /// <param name="catalog">Состав сервисов нового снимка.</param>
        static void DescribeGroup(SheetViewModel body, RouteGroup group, SessionPlan plan, ServiceCatalog catalog)
        {
            string items = group.Items.Count > 0 ? RouteText.Items(catalog, group) + "\n" : "";
            body.Heading(group.Name + " → " + RouteText.Target(plan.Settings, group));
            body.Note(items + RouteText.Failure(plan.Settings, group), "Sky");

            var route = plan.Routes.FirstOrDefault(item => item.Id == group.Id);
            if (route == null)
                return;
            if (group.Target == "pool" && route.Servers.Length > 0)
                body.Note("Разрешены · " + string.Join(", ", route.Servers.Select(plan.Describe)));
            if (route.Servers.Any(id => plan.Servers[id].IsProxy))
                body.Note("В этом назначении разрешён прокси. Его трафик может расходовать платный пакет.", "Gold");
            if (route.Servers.Length == 0 && !route.AllowDirect)
                body.Note("Нет разрешённого выхода. Соединения остановятся.", "Rose");
        }

        /// <summary>
        /// Сравнить пользовательские данные без проверки равенства ссылок на объекты черновика.
        /// </summary>
        /// <param name="before">Данные до изменения.</param>
        /// <param name="after">Данные после изменения.</param>
        /// <returns>Истина при эквивалентности снимков.</returns>
        internal static bool Same<T>(T before, T after) => SettingsCodec.Write(before).SequenceEqual(SettingsCodec.Write(after));
    }
}
