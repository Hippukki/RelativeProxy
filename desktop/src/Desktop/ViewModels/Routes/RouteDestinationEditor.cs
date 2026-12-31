// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Редактор назначения и резерва. Переключение способа подключения сохраняет ввод
/// в остальных полях, а в настройки попадает только подтверждённое назначение.
/// </summary>
internal sealed class RouteDestinationEditor
{
    /// <summary>
    /// Действие при отказе. Ключ сохраняется при переключении между сервером и группой.
    /// </summary>
    private string policy;

    /// <summary>
    /// Исходные подключения и общие группы серверов.
    /// </summary>
    private readonly ClientSettings settings;

    /// <summary>
    /// Стек панелей для вложенной настройки серверов.
    /// </summary>
    private readonly SheetHost host;

    /// <summary>
    /// Родительская панель.
    /// </summary>
    private readonly SheetViewModel sheet;

    /// <summary>
    /// Доступные узлы действующих подключений.
    /// </summary>
    private readonly ConnectionRecord[] eligible;

    /// <summary>
    /// Способ подключения.
    /// </summary>
    private readonly RouteModeField mode;

    /// <summary>
    /// Выбор одного основного сервера.
    /// </summary>
    private readonly ServerSelection primary;

    /// <summary>
    /// Отдельный сервер для политики перехода на резерв.
    /// </summary>
    private ServerSelection backup;

    /// <summary>
    /// Запомненный выбор при переключении политики отказа.
    /// </summary>
    private string backupId;

    /// <summary>
    /// Политика на случай потери связи.
    /// </summary>
    private ChoiceField failure;

    /// <summary>
    /// Наборы серверов с локальными правками, доступные до закрытия редактора.
    /// </summary>
    private readonly List<ServerPool> pools;

    /// <summary>
    /// Выбранный набор серверов либо отсутствие выбора.
    /// </summary>
    private ServerPool pool;

    /// <summary>
    /// Предупреждение о расходе пакета и прямом выходе.
    /// </summary>
    private readonly NoteItem impact = new("", "Gold");

    /// <summary>
    /// Инициализировать форму из сохранённой группы или из карточки сервера.
    /// </summary>
    /// <param name="client">Текущий клиент.</param>
    /// <param name="panel">Панель редактирования группы.</param>
    /// <param name="group">Исходная группа, null для новой.</param>
    /// <param name="suggestion">Необязательный сервер, предложенный при переходе из подключений.</param>
    public RouteDestinationEditor(MainViewModel client, SheetViewModel panel, RouteGroup group, string suggestion)
    {
        host = client.Sheets;
        sheet = panel;
        settings = client.Settings;
        eligible = ServerPoolEditor.Eligible(settings);
        pools = settings.Pools.ToList();
        pool = pools.Find(item => group?.Target == "pool" && item.Id == group.Reference);
        var selected = suggestion ?? (group?.Target == "profile" ? group.Reference : null);
        primary = new ServerSelection(settings, eligible, selected, false, ShowReserve);
        backupId = group?.Backup;
        policy = group?.Failure ?? "stop";
        mode = sheet.Add(new RouteModeField(suggestion == null ? group?.Target : "profile", ShowTarget));
        ShowTarget();
    }

    /// <summary>
    /// Перерисовать только зависимые поля, сохранив фокус на выбранном элементе.
    /// </summary>
    /// <param name="last">Последний элемент неизменяемой части формы.</param>
    private void ClearAfter(object last)
    {
        int position = sheet.Items.IndexOf(last);
        if (position < 0) return;
        while (sheet.Items.Count > position + 1)
            sheet.Items.RemoveAt(sheet.Items.Count - 1);
    }

    /// <summary>
    /// Показать только настройки выбранного способа подключения.
    /// </summary>
    private void ShowTarget()
    {
        ClearAfter(mode);
        switch (mode.Selected?.Key)
        {
            case "profile":
                if (eligible.Length == 0)
                {
                    sheet.Note("Добавьте сервер в «Подключениях».");
                    return;
                }
                sheet.Add(primary);
                break;
            case "pool":
                if (pools.Count == 0)
                    sheet.Note("Групп серверов пока нет. В одну группу можно добавить серверы разных подключений.");
                else
                {
                    var choices = sheet.Add(new ChoiceField("Группа серверов", pools.Select(p => p.Name).ToArray(),
                        pools.IndexOf(pool)));
                    choices.Changed = () =>
                    {
                        pool = pools[choices.Index];
                        ShowTarget();
                    };
                }
                if (pool != null)
                    sheet.Add(host.Action("Изменить группу серверов", "Layers", () => EditPool(pool),
                        pool.Name + " · серверов " + pool.Members.Count));
                sheet.Add(host.Action("Создать группу серверов", "Plus", () => EditPool(new ServerPool())));
                if (pool == null) return;
                break;
            default:
                return;
        }
        ShowPolicy(mode.Selected.Key == "pool");
        ShowReserve();
    }

    /// <summary>
    /// Только у группы можно попробовать другие основные серверы перед остановкой.
    /// </summary>
    /// <param name="multiple">Выбрана группа серверов.</param>
    private void ShowPolicy(bool multiple)
    {
        var choices = new List<(string Key, string Label)>();
        if (multiple)
        {
            choices.Add(("stop", "Остановить, если все серверы недоступны"));
            choices.Add(("immediate", "Остановить сразу при обрыве"));
        }
        else
            choices.Add((policy == "immediate" ? "immediate" : "stop", "Остановить передачу"));
        choices.Add(("backup", "Перейти на резервный сервер"));
        choices.Add(("direct", "Перейти напрямую"));
        failure = sheet.Add(new ChoiceField("Если сервер недоступен", choices.Select(item => item.Label).ToArray(),
            choices.FindIndex(item => item.Key == policy)));
        failure.Changed = () =>
        {
            policy = choices[failure.Index].Key;
            ShowReserve();
        };
    }

    /// <summary>
    /// Подготовить набор в дочерней панели, не записывая его до подтверждения всего маршрута.
    /// </summary>
    /// <param name="source">Редактируемый или новый набор.</param>
    /// <returns>Завершение вложенного редактора.</returns>
    private async Task EditPool(ServerPool source)
    {
        var panel = new SheetViewModel("Группа серверов", "Готово", true);
        var editor = new ServerPoolEditor(settings, eligible, source, "");
        foreach (var item in editor.Fields) panel.Items.Add(item);
        ServerPool result = null;
        panel.Submit = () =>
        {
            var copy = settings.Copy();
            copy.Pools = pools.ToList();
            var id = editor.ApplyTo(copy);
            result = copy.Pools.Single(p => p.Id == id);
            return Task.FromResult(true);
        };
        if (!await host.Open(panel) || sheet.Closed) return;
        int position = pools.FindIndex(p => p.Id == result.Id);
        if (position < 0) pools.Add(result);
        else pools[position] = result;
        pool = result;
        ShowTarget();
    }

    /// <summary>
    /// Из кандидатов в резерв исключить весь основной набор, включая незакреплённые серверы.
    /// </summary>
    private void ShowReserve()
    {
        if (!sheet.Items.Contains(failure)) return;
        ClearAfter(failure);
        if (backup != null) backupId = backup.Selected?.Id;
        backup = null;
        if (policy == "backup")
        {
            var selectedPool = mode.Selected?.Key == "pool" ? pool : null;
            var excluded = selectedPool?.Members.ToHashSet() ?? new HashSet<string> { primary.Selected?.Id };
            var allowed = eligible.Where(item => !excluded.Contains(item.Id) &&
                (selectedPool?.Country == null || item.Country == selectedPool.Country)).ToArray();
            if (allowed.Length > 0)
                backup = sheet.Add(new ServerSelection(settings, allowed, backupId, true, Describe));
            else
                sheet.Note(selectedPool?.Country != null
                    ? "Нужен отдельный резервный сервер в закреплённой стране."
                    : "Для резерва нужен сервер, который не входит в основное назначение.", "Gold");
        }
        sheet.Add(impact);
        Describe();
    }

    /// <summary>
    /// Объяснить последствия выбранного резерва до подтверждения маршрута.
    /// </summary>
    private void Describe()
    {
        var notes = new List<string>();
        if (mode.Selected?.Key == "profile" && primary.Selected?.Server.IsProxy == true)
            notes.Add("Основной сервер расходует пакет прокси.");
        if (mode.Selected?.Key == "pool" && policy is "backup" or "direct")
            notes.Add("Сначала проверяются остальные разрешённые серверы группы.");
        if (backup?.Selected?.Server.IsProxy == true)
            notes.Add("При переходе на резерв будет расходоваться пакет прокси.");
        if (policy == "direct")
            notes.Add("При отказе сайты увидят IP обычной сети.");
        impact.Text = string.Join(" ", notes);
    }

    /// <summary>
    /// Записать только выбранное назначение и проверить независимость резерва.
    /// </summary>
    /// <param name="draft">Копия настроек для просмотра изменений.</param>
    /// <param name="group">Обновляемое правило.</param>
    public void ApplyTo(ClientSettings draft, RouteGroup group)
    {
        group.Target = mode.Selected?.Key ?? throw new DisplayError("Выберите, через что подключаться.");
        group.Reference = null;
        if (group.Target == "profile")
            group.Reference = primary.Selected?.Id ?? throw new DisplayError("Выберите подключение и сервер.");
        if (group.Target == "pool")
        {
            if (pool == null) throw new DisplayError("Выберите или создайте группу серверов.");
            group.Reference = pool.Id;
            int index = draft.Pools.FindIndex(item => item.Id == pool.Id);
            if (index < 0) draft.Pools.Add(pool);
            else draft.Pools[index] = pool;
        }
        if (group.Target != "direct" && failure.Index < 0)
            throw new DisplayError("Выберите действие при обрыве.");
        group.Failure = group.Target == "direct" ? "stop" : policy;
        group.Backup = group.Failure == "backup"
            ? backup?.Selected?.Id ?? throw new DisplayError("Выберите отдельный резервный сервер.")
            : null;
        if (ConnectionActions.OverlapsBackup(draft, group))
            throw new DisplayError("Резерв должен отличаться от основного выхода.");
    }
}
