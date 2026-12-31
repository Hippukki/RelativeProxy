// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Показывает последние распознанные ответы одного процесса. Окно живёт внутри
/// проверки маршрута и закрывается вместе с ней при смене сеанса.
/// </summary>
/// <param name="client">Текущий клиент.</param>
/// <param name="plan">План работающего туннеля.</param>
/// <param name="observed">Ограниченный список ответов текущего сеанса.</param>
internal sealed class ProgramDomains(MainViewModel client, SessionPlan plan, IReadOnlyList<RouteObservation> observed)
{
    /// <summary>
    /// Выбрать приложение, если в проверке не задано его имя.
    /// </summary>
    /// <param name="value">Имя исполняемого файла или пустая строка.</param>
    /// <returns>Завершение проверки.</returns>
    public async Task Show(string value)
    {
        if (client.Connection.Active != plan)
        {
            await client.Sheets.Tell("Домены программы", "Подключитесь и откройте нужную программу. Список доступен только в текущем сеансе.");
            return;
        }
        if (!string.IsNullOrWhiteSpace(value))
        {
            await ShowApp(RouteEntry.AppName(value));
            return;
        }
        var apps = observed.Where(item => !string.IsNullOrEmpty(item.App) && !string.IsNullOrEmpty(item.Domain))
            .Select(item => item.App).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
        if (apps.Length == 0)
        {
            await client.Sheets.Tell("Домены программы", "В этом сеансе пока нет ответов с распознанным доменом и программой.");
            return;
        }
        var pick = new SheetViewModel("Домены программы", "Показать домены");
        var selected = pick.Add(new ChoiceField("Программа", apps));
        if (await client.Sheets.Open(pick) && selected.Index >= 0 && client.Connection.Active == plan)
            await ShowApp(apps[selected.Index]);
    }

    /// <summary>
    /// Сгруппировать имена по сервисам, сохраняя для каждого адреса фактический выход.
    /// </summary>
    /// <param name="app">Программа, выбранная в проверке или списке.</param>
    /// <returns>Закрытие списка доменов.</returns>
    async Task ShowApp(string app)
    {
        var recent = RouteObservation.Latest(observed, app);
        if (recent.Length == 0)
        {
            await client.Sheets.Tell(app, "В текущем сеансе нет недавних ответов с распознанным доменом для этой программы.");
            return;
        }
        var origin = client.Sheets.Current;
        var settings = client.Settings;
        var directory = client.Catalog.Directory;
        var hosts = recent.Select(item => item.Domain).ToArray();
        var services = await Task.Run(() => directory.FindServices(hosts, ServiceCatalog.Read(settings.Catalog)));
        if (client.Sheets.Current != origin || client.Connection.Active != plan || client.Settings != settings) return;
        var group = new SessionPlan(settings).Index.Match(app, null).Group;
        var draft = new DomainDraft(client, directory, settings);
        var panel = new SheetViewModel("Домены программы", "Закрыть", true) { ShowCancel = false };
        panel.Note(app + " · Последний ответ для каждого домена. Видны только распознанные соединения текущего сеанса.");
        if (app.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase))
            panel.Note("Здесь собраны все вкладки Chrome. Одну вкладку можно проверить в расширении.");
        foreach (var batch in recent.Zip(services).GroupBy(pair => pair.Second?.Id ?? "." + pair.First.Domain))
        {
            var service = batch.First().Second;
            var rows = batch.Select(pair => pair.First).ToArray();
            var exits = rows.Select(Describe).Distinct().ToArray();
            var detail = exits.Length == 1 ? exits[0] : "Разные выходы · " + exits.Length;
            var label = service == null ? rows[0].Domain : service.Name + " · " + rows.Length;
            panel.Add(client.Sheets.Action(label, "List", async () =>
            {
                if (await Select(draft, app, rows, service, group.Id)) client.Sheets.Dismiss(panel);
            }, detail));
        }
        await client.Sheets.Open(panel);
    }

    /// <summary>
    /// Описать реальную группу и выход по данным этого сеанса.
    /// </summary>
    /// <param name="item">Ответ ядра.</param>
    /// <returns>Группа и использованное подключение.</returns>
    string Describe(RouteObservation item)
    {
        var group = plan.Settings.AllGroups.FirstOrDefault(entry => entry.Id == item.Group);
        return (group?.Name ?? "Прежняя группа") + " → " + plan.Describe(item.Exit);
    }

    /// <summary>
    /// Открыть выбор точных имён. Добавление полного набора доступно отдельным действием.
    /// </summary>
    /// <param name="draft">Переход к редактору на выбранной ревизии.</param>
    /// <param name="app">Проверяемая программа.</param>
    /// <param name="rows">Ответы одного сервиса.</param>
    /// <param name="service">Подсказка локального каталога или null.</param>
    /// <param name="group">Предложенная группа программы.</param>
    /// <returns>Изменения подтверждены в редакторе.</returns>
    Task<bool> Select(DomainDraft draft, string app, RouteObservation[] rows, ServiceDefinition service, string group)
    {
        var sheet = new SheetViewModel(service?.Name ?? rows[0].Domain, "Добавить выбранные", true);
        sheet.Note(app + " · Фактический выход для каждого адреса");
        var options = rows.Select(item => KeyValuePair.Create(item.Domain, item.Domain + " · " + Describe(item)));
        var names = sheet.Add(new SelectionField("Поиск домена", options, rows.Length == 1 ? [rows[0].Domain] : []));
        if (service != null)
            sheet.Add(client.Sheets.Action("Добавить весь сервис", "Plus", async () =>
            {
                if (await client.Sheets.Open(draft.Create(app, [], service, group))) client.Sheets.Close(sheet, true);
            }, "Включая адреса за пределами списка"));
        sheet.Submit = () =>
        {
            if (names.Values.Length == 0) throw new DisplayError("Отметьте хотя бы один домен.");
            return client.Sheets.Open(draft.Create(app, names.Values, null, group));
        };
        return client.Sheets.Open(sheet);
    }
}
