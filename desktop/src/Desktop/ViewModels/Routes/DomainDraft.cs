// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy;

/// <summary>
/// Передаёт выбранные имена или один набор в штатный редактор. Снимок настроек
/// и выпуск каталога должны оставаться теми же до передачи.
/// </summary>
/// <param name="client">Текущий клиент.</param>
/// <param name="directory">Выпуск, по которому распознан сервис.</param>
/// <param name="data">Редактируемая версия правил.</param>
internal sealed class DomainDraft(MainViewModel client, CatalogDirectory directory, ClientSettings data)
{
    /// <summary>
    /// Подготовить выбор назначения без изменения сохранённой группы.
    /// </summary>
    /// <param name="source">Источник предложенных условий.</param>
    /// <param name="hosts">Точные имена, выбранные пользователем.</param>
    /// <param name="service">Весь набор вместо отдельных адресов при явном выборе.</param>
    /// <param name="suggestion">Группа основного сайта или программы в сохранённых правилах.</param>
    /// <returns>Панель перехода к редактированию.</returns>
    internal SheetViewModel Create(string source, string[] hosts, ServiceDefinition service, string suggestion)
    {
        var sheet = new SheetViewModel("Добавить в группу", "Открыть редактор", true);
        sheet.Note(source);
        sheet.Note("Правило будет действовать для всех сайтов и программ. Изменения нужно подтвердить в редакторе.", "Gold");
        if (client.Pending)
            sheet.Note("Для выбора группы используются сохранённые правила следующего запуска.");
        if (service != null)
        {
            sheet.Add(client.Sheets.Action("Весь сервис · " + service.Name, "List",
                () => client.Sheets.Tell(service.Name, service.Description()),
                "Условий · " + service.Count + " · Посмотреть состав"));
            sheet.Note("Включая адреса вне списка" +
                (service.Windows.Length + service.Android.Length > 0 ? " и приложения из набора." : "."));
        }
        else
        {
            sheet.Heading("Только точные адреса");
            sheet.Note(string.Join(Environment.NewLine, hosts), "Text");
        }
        var groups = data.Groups.Where(item => !item.AlwaysDirect && !item.Disabled && !item.Paused).ToList();
        var labels = groups.Select(item => item.Name + " · " + RouteText.Target(data, item))
            .Prepend("Создать группу").ToArray();
        var target = sheet.Add(new ChoiceField("Группа сервисов", labels,
            groups.FindIndex(item => item.Id == suggestion) + 1));
        sheet.Submit = async () =>
        {
            if (client.Settings != data || client.Catalog.Directory != directory)
                throw new DisplayError("Правила или каталог изменились. Проверьте домены заново.");
            if (target.Index < 0) throw new DisplayError("Выберите группу.");
            var group = target.Index == 0 ? null : groups[target.Index - 1];
            IEnumerable<RouteMember> additions = service == null
                ? hosts.Select(name => new RouteMember("full", name))
                : [new RouteMember("service", service.Id)];
            if (group != null && additions.All(item => group.Items.Any(existing => existing.Key == item.Key)))
                throw new DisplayError("Все выбранные условия уже есть в этой группе.");
            var routes = client.Page as RoutesViewModel ?? new RoutesViewModel(client);
            var editor = new GroupEditor(client, group, routes.Apply, additions: additions);
            return await client.Sheets.Open(editor.Sheet);
        };
        return sheet;
    }
}
