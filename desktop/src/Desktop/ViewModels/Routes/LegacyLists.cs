// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy;

/// <summary>
/// Просмотр и редактирование двух списков прежнего формата без преобразования расширенных групп.
/// </summary>
internal sealed class LegacyLists
{
    /// <summary>
    /// Контекст подтверждений и возврата в форму.
    /// </summary>
    private readonly SheetHost host;

    /// <summary>
    /// Общая реализация переноса, нормализации, ограничения размера и нумерации страниц.
    /// </summary>
    private readonly RouteEditor editor;

    /// <summary>
    /// Активный план разрешено только просматривать.
    /// </summary>
    private readonly bool readOnly;

    /// <summary>
    /// Тип нового условия.
    /// </summary>
    private readonly ChoiceField kind = new("Тип правила", ["Сайт", "Программа"]);

    /// <summary>
    /// Ввод домена или адреса.
    /// </summary>
    private readonly TextField domain = new("Сайт") { MaxLength = 2048 };

    /// <summary>
    /// Ввод исполняемого файла.
    /// </summary>
    private readonly TextField app = new("Программа Windows") { MaxLength = 255, Visible = false };

    /// <summary>
    /// Форма сохраняет состояние полей между страницами.
    /// </summary>
    internal SheetViewModel Sheet { get; }

    /// <summary>
    /// Индекс начала обновляемой части формы.
    /// </summary>
    private readonly int firstRow;

    /// <summary>
    /// Подготовить независимый черновик списков.
    /// </summary>
    /// <param name="owner">Панели приложения.</param>
    /// <param name="plan">Проверенный совместимый план.</param>
    /// <param name="save">Запись подтверждённого плана, null для просмотра.</param>
    public LegacyLists(SheetHost owner, TrafficPlan plan, Func<TrafficPlan, Task<bool>> save)
    {
        host = owner;
        editor = new RouteEditor(plan);
        readOnly = save == null;
        Sheet = new SheetViewModel("Списки маршрутов", readOnly ? "Закрыть" : "Сохранить", true) { ShowCancel = !readOnly };
        var rest = Sheet.Add(new ChoiceField("Остальной трафик", ["Напрямую", "Через прокси"], plan.DefaultProxy ? 1 : 0)
            { Enabled = !readOnly });
        rest.Changed = () => editor.DefaultProxy = rest.Index == 1;
        Sheet.Add(host.Action("Проверить правило", "Search", Preview, "Проверка черновика без подключения к сети"));
        if (!readOnly)
        {
            Sheet.Add(kind);
            Sheet.Add(domain);
            Sheet.Add(app);
            var pick = host.Action("Выбрать программу…", "FolderOpen", Browse);
            kind.Changed = () =>
            {
                app.Visible = kind.Index == 1;
                domain.Visible = !app.Visible;
            };
            Sheet.Add(pick);
            Sheet.Add(host.Action("Через прокси", "Plus", () => Add(true), "Добавить в список прокси"));
            Sheet.Add(host.Action("Напрямую", "Plus", () => Add(false), "Добавить в список прямого выхода", "Sky"));
            Sheet.Submit = async () =>
            {
                if (!string.IsNullOrWhiteSpace(domain.Value) || !string.IsNullOrWhiteSpace(app.Value))
                {
                    kind.Index = string.IsNullOrWhiteSpace(domain.Value) ? 1 : 0;
                    throw new DisplayError("Добавьте введённое правило в список или очистите поле.");
                }
                var next = editor.BuildPlan();
                if (next.Split && !await host.Ask("Разрешить прямой выход?",
                    (next.DefaultProxy ? "Трафик из списка «Напрямую»" : "Весь трафик вне правил прокси") +
                    " будет использовать IP вашей сети. Если домен неизвестен, действует правило приложения или маршрут по умолчанию. " +
                    "Правила общие для всех профилей. Если включена связь с Chrome, расширение получит домены из правил.", "Сохранить правила"))
                    return false;
                return await save(next);
            };
        }
        firstRow = Sheet.Items.Count;
        Refresh();
    }

    /// <summary>
    /// Выбрать только имя программы из системного диалога.
    /// </summary>
    /// <returns>Окончание выбора.</returns>
    private Task Browse()
    {
        var dialog = new OpenFileDialog { Filter = "Программы Windows|*.exe" };
        if (dialog.ShowDialog() == true)
        {
            kind.Index = 1;
            app.Value = Path.GetFileName(dialog.FileName);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// При конфликте попросить подтверждение, сохраняя ввод при отмене.
    /// </summary>
    /// <param name="proxy">Направление.</param>
    /// <returns>Окончание добавления.</returns>
    private async Task Add(bool proxy)
    {
        var field = kind.Index == 1 ? app : domain;
        var rule = new RouteEntry(kind.Index == 1, proxy, field.Value);
        if (!editor.TryAdd(rule, () => false))
        {
            if (!await host.Ask("Перенести правило?", "Сайт или приложение уже есть в другом списке. После переноса маршрут изменится.", "Перенести"))
                return;
            editor.TryAdd(rule, () => true);
        }
        field.Value = "";
        Refresh();
    }

    /// <summary>
    /// Обновить строки отдельно от полей нового условия.
    /// </summary>
    private void Refresh()
    {
        Sheet.Error = null;
        while (Sheet.Items.Count > firstRow) Sheet.Items.RemoveAt(Sheet.Items.Count - 1);
        Page(editor.Proxy, "Через прокси");
        Page(editor.Direct, "Напрямую");
    }

    /// <summary>
    /// Вывести одну страницу с командами переноса, удаления и перелистывания.
    /// </summary>
    /// <param name="page">Выбранный список.</param>
    /// <param name="title">Направление.</param>
    private void Page(RoutePage page, string title)
    {
        Sheet.Heading(title + " · " + page.Count);
        for (int i = 0; i < RoutePage.Size && page.EntryAt(i) is { } entry; i++)
        {
            if (readOnly) Sheet.Note(entry.Name);
            else Sheet.Add(host.Action(entry.Name, entry.App ? "AppWindow" : "Globe", () => Actions(entry)));
        }
        if (page.HasPrevious) Sheet.Add(host.Action("Предыдущая страница", "ChevronLeft", () => Move(-1)));
        if (page.HasNext) Sheet.Add(host.Action("Следующая страница", "ChevronRight", () => Move(1)));
        Task Move(int step)
        {
            page.SelectPage(page.PageIndex + step);
            Refresh();
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Править только выбранную запись.
    /// </summary>
    /// <param name="entry">Условие.</param>
    /// <returns>Закрытие меню.</returns>
    private Task Actions(RouteEntry entry)
    {
        var menu = new SheetViewModel(entry.Name, "Закрыть") { ShowCancel = false };
        Task Apply(Action<RouteEntry> action)
        {
            action(entry);
            host.Close(menu);
            Refresh();
            return Task.CompletedTask;
        }
        menu.Add(host.Action(entry.Proxy ? "Перенести в «Напрямую»" : "Перенести в «Через прокси»",
            "ArrowLeftRight", () => Apply(editor.Move)));
        menu.Add(host.Action("Убрать правило", "Trash2", () => Apply(editor.Remove), tone: "Rose"));
        return host.Open(menu);
    }

    /// <summary>
    /// Получить прогноз для текущих несохранённых списков.
    /// </summary>
    /// <returns>Закрытие проверки.</returns>
    private Task Preview()
    {
        var plan = editor.BuildPlan();
        var preview = new SheetViewModel("Проверить правило", "Готово") { ShowCancel = false };
        var site = preview.Add(new TextField("Сайт") { MaxLength = 2048 });
        var process = preview.Add(new TextField("Программа") { MaxLength = 255 });
        var result = preview.Note("Укажите домен, программу или оба значения.");
        site.Changed = process.Changed = () =>
        {
            try
            {
                var appName = string.IsNullOrWhiteSpace(process.Value) ? null : RouteEntry.AppName(process.Value);
                var hostName = string.IsNullOrWhiteSpace(site.Value) ? null : RouteEntry.Domain(site.Value);
                if (appName == null && hostName == null) throw new DisplayError("Введите домен или имя программы.");
                var match = plan.Match(appName, hostName);
                result.Tone = "Mint";
                result.Text = ((match?.Proxy ?? plan.DefaultProxy) ? "Через прокси" : "Напрямую") + " · " +
                    (match == null ? "Маршрут по умолчанию" : (match.App ? "Программа · " : "Сайт · ") + match.Name);
            }
            catch (DisplayError ex)
            {
                result.Tone = "Gold";
                result.Text = ex.Message;
            }
        };
        return host.Open(preview);
    }
}
