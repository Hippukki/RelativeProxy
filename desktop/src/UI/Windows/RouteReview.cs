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
                var selected = page.Choice("Оставить в группе", choices.Select(g => g.Name).ToArray(),
                    Array.FindIndex(choices, g => g.Id == preferred));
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
        /// <returns>Истина при подтверждённом изменении.</returns>
        /// <param name="editedProfile">Ключ явно изменённого подключения для проверки зависимых маршрутов.</param>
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
            var prior = before.AllGroups.ToDictionary(g => g.Id);
            var oldPools = before.Pools.ToDictionary(p => p.Id);
            var changedPools = new HashSet<string>(next.Pools.Where(p =>
                !oldPools.TryGetValue(p.Id, out var previous) || !Same(previous, p)).Select(p => p.Id));
            var affected = new HashSet<string>();
            if (editedProfile != null)
                affected.UnionWith(ConnectionActions.Affected(next, new[] { editedProfile }).Select(g => g.Id));
            using (var form = new EditorWindow("Перед применением", running ? "Сохранить на следующий запуск" : "Применить", 632, 650))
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
                foreach (var group in next.AllGroups)
                {
                    if (prior.TryGetValue(group.Id, out var old) && Same(group, old) &&
                        !changedPools.Contains(group.Reference) && (before.Catalog ?? ServiceCatalog.BuiltIn) == (next.Catalog ?? ServiceCatalog.BuiltIn) && group.Id != preferred &&
                        before.Single == next.Single && !affected.Contains(group.Id) &&
                        (group.Target != "active" || before.ActiveId == next.ActiveId))
                        continue;
                    if (next.Single && !group.AlwaysDirect)
                        continue;
                    body.Note(group.Name + " → " + RouteText.Target(next, group), Theme.Text, 16, true);
                    if (group.Items.Count > 0)
                        body.Note("Состав · " + RouteText.Items(catalog, group));
                    body.Note(RouteText.Failure(next, group));
                    var route = plan.Routes.FirstOrDefault(r => r.Id == group.Id);
                    if (group.Target == "pool" && route != null && route.Servers.Length > 0)
                        body.Note("Разрешены · " + string.Join(", ", route.Servers.Select(plan.Describe)));
                    bool paid = route != null && route.Servers.Any(id => plan.Servers[id].IsProxy);
                    if (paid)
                        body.Note("В этом назначении разрешён прокси. Его трафик может расходовать платный пакет.", Theme.Amber);
                    if (route != null && route.Servers.Length == 0 && !route.AllowDirect)
                        body.Note("Нет разрешённого выхода. Соединения остановятся.", Theme.Rose);
                }
                foreach (var old in before.Groups.Where(g => next.Groups.All(n => n.Id != g.Id)))
                    body.Note("Удаляется «" + old.Name + "». Для её записей будут действовать оставшиеся правила.", Theme.Amber);
                body.Note(running ?
                    "Сейчас работают прежние назначения. Изменения вступят в силу при следующем подключении. Отключение всего туннеля вернёт обычные сетевые маршруты." :
                    "Применится при подключении. Смена сервера может прервать уже открытую передачу.", Theme.Soft);
                return form.ShowDialog(owner) == DialogResult.OK;
            }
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
