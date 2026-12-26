// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Разбор конфликтов и единое подтверждение последствий перед заменой рабочего набора.
    /// </summary>
    internal static class RouteReview
    {
        /// <summary>
        /// Краткий прогноз остаётся на экране подтверждения. Подробности открываются без сохранения.
        /// </summary>
        /// <param name="form">Окно подтверждения.</param>
        /// <param name="impact">Сравнение исходного и предлагаемого планов.</param>
        static void DescribeCatalog(EditorWindow form, CatalogImpact impact)
        {
            if (impact.Details.Count == 0)
                return;
            var body = form.Body;
            var details = body.Button("Все изменения", () =>
                CatalogWindow.Details(form, string.Join("\n", impact.Details), "Изменения каталога"), Surface.Link);
            body.Section("Каталог · +" + impact.Added + "  −" + impact.Removed, details);
            if (impact.Risks > 0)
                body.Note("Проверьте смену выхода · " + impact.Risks, Theme.Amber, 15, true);
            foreach (var example in impact.Summary)
                body.Note(example, Theme.Text);
        }

        /// <summary>
        /// Перенести условие только после явного выбора одной из сторон.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="conflict">Два равноценных назначения.</param>
        /// <param name="preferred">Редактируемая группа при наличии.</param>
        /// <returns>Ключ выбранной группы или отсутствие при отмене.</returns>
        static string Resolve(Form owner, RuleConflict conflict, string preferred)
        {
            using (var dialog = new EditorWindow("Пересечение правил", "Перенести", 430))
            {
                var page = dialog.Body;
                page.Note(conflict.Message, Theme.Amber, 16, true);
                page.Note(conflict.First.Services.Count == 0 ?
                    "Запись останется только в выбранной группе. Если другая группа опустеет, она будет удалена." :
                    "Для общего адреса или приложения добавится ручное правило. Остальной состав наборов сохранится.");
                var choices = new[] { conflict.First.Group, conflict.Second.Group };
                var selected = page.Choice("Оставить в группе", choices.Select(group => group.Name).ToArray(),
                    Array.FindIndex(choices, group => group.Id == preferred));
                dialog.Submit = () => selected.SelectedIndex >= 0;
                return dialog.ShowDialog(owner) == DialogResult.OK ? choices[selected.SelectedIndex].Id : null;
            }
        }

        /// <summary>
        /// Объяснить переходы, затронутые группы, расход и возможный разрыв соединений.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="before">Данные до изменения.</param>
        /// <param name="next">Проверяемый черновик.</param>
        /// <param name="preferred">Редактируемая группа при наличии.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="editedProfile">Ключ явно изменённого подключения для проверки зависимых маршрутов.</param>
        /// <returns>Истина при подтверждённом изменении.</returns>
        public static bool Confirm(Form owner, ClientSettings before, ClientSettings next, string preferred, bool running,
            string editedProfile = null)
        {
            if (!RuleIndex.Resolve(next, conflict => Resolve(owner, conflict, preferred)))
                return false;
            var conflictGroup = next.AllGroups.FirstOrDefault(group => !group.Paused && ConnectionActions.OverlapsBackup(next, group));
            if (conflictGroup != null)
                throw new DisplayError("В группе «" + conflictGroup.Name + "» резерв совпадает с основным выходом. Выберите другой сервер.");
            var plan = new SessionPlan(next);
            var catalog = ServiceCatalog.Read(next.Catalog);
            using (var form = new EditorWindow("Перед применением", running ? "Сохранить на следующий запуск" : "Применить", before.Catalog == next.Catalog ? 504 : 670, before.Catalog == next.Catalog ? 590 : 724))
            {
                var body = form.Body;
                if (next.Single)
                {
                    body.Note("Одно подключение · " + RouteText.Profile(next, next.Active), Theme.Text, 16, true);
                    body.Note("Применяются только безусловные прямые исключения. Другие группы остаются в настройках." +
                        (next.Active?.Server.IsProxy == true ? " Прокси может расходовать платный пакет." : ""), Theme.Amber);
                }
                if (before.Single && !next.Single)
                    body.Note("Режим одного подключения сменится работой по правилам.", Theme.Amber);
                DescribeCatalog(form, CatalogImpact.Compare(before, next));
                foreach (var group in ChangedGroups(before, next, preferred, editedProfile))
                    DescribeGroup(body, group, plan, catalog);
                var remaining = new HashSet<string>(next.Groups.Select(group => group.Id));
                foreach (var old in before.Groups.Where(group => !remaining.Contains(group.Id)))
                    body.Note("Удаляется «" + old.Name + "». Для её записей будут действовать оставшиеся правила.", Theme.Amber);
                body.Note(running ?
                    "Сейчас работают прежние назначения. Изменения вступят в силу при следующем подключении. " +
                        "Отключение всего туннеля вернёт обычные сетевые маршруты." :
                    "Применится при подключении. Смена сервера может прервать уже открытую передачу.", Theme.Soft);
                return form.ShowDialog(owner) == DialogResult.OK;
            }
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
        static void DescribeGroup(PageColumn body, RouteGroup group, SessionPlan plan, ServiceCatalog catalog)
        {
            string items = group.Items.Count > 0 ? RouteText.Items(catalog, group) + "\n" : "";
            body.Info(group.Name + " → " + RouteText.Target(plan.Settings, group),
                items + RouteText.Failure(plan.Settings, group), Theme.Sky, Glyph.Routes);

            var route = plan.Routes.FirstOrDefault(item => item.Id == group.Id);
            if (route == null)
                return;
            if (group.Target == "pool" && route.Servers.Length > 0)
                body.Note("Разрешены · " + string.Join(", ", route.Servers.Select(plan.Describe)));
            if (route.Servers.Any(id => plan.Servers[id].IsProxy))
                body.Note("В этом назначении разрешён прокси. Его трафик может расходовать платный пакет.", Theme.Amber);
            if (route.Servers.Length == 0 && !route.AllowDirect)
                body.Note("Нет разрешённого выхода. Соединения остановятся.", Theme.Rose);
        }

        /// <summary>
        /// Сравнить пользовательские данные без проверки равенства ссылок на объекты черновика.
        /// </summary>
        /// <param name="before">Данные до изменения.</param>
        /// <param name="after">Данные после изменения.</param>
        /// <returns>Истина при эквивалентности снимков.</returns>
        static bool Same<T>(T before, T after) => SettingsCodec.Write(before).SequenceEqual(SettingsCodec.Write(after));
    }
}
