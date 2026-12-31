// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Фильтрация списка не сбрасывает скрытые отметки, порядок определяется исходным набором.
/// </summary>
internal sealed partial class SelectionField : EditorField
{
    /// <summary>
    /// Раскрывать список результатов только во время работы с полем поиска.
    /// </summary>
    public bool ExpandOnFocus { get; init; }

    /// <summary>
    /// Полный список вариантов.
    /// </summary>
    private readonly SelectionOption[] all;

    /// <summary>
    /// Критерий поиска по имени, стране или служебному ключу.
    /// </summary>
    [ObservableProperty] private string query = "";

    /// <summary>
    /// Только совпавшие варианты для виртуализированного списка.
    /// </summary>
    [ObservableProperty] private SelectionOption[] matches;

    /// <summary>
    /// Пояснение к отмеченным значениям.
    /// </summary>
    [ObservableProperty] private string summary;

    /// <summary>
    /// Уведомление о смене отметок.
    /// </summary>
    public Action Changed { get; set; }

    /// <summary>
    /// Отмеченные ключи, в том числе за пределами результатов поиска.
    /// </summary>
    public string[] Values => all.Where(x => x.Selected).Select(x => x.Id).ToArray();

    /// <summary>
    /// Показать варианты с отметками из текущей конфигурации.
    /// </summary>
    /// <param name="label">Название списка.</param>
    /// <param name="options">Ключи и подписи.</param>
    /// <param name="initial">Идентификаторы исходных отметок.</param>
    /// <param name="inspect">Просмотр подробностей конкретного элемента.</param>
    public SelectionField(string label, IEnumerable<KeyValuePair<string, string>> options,
        IEnumerable<string> initial, Func<string, ICommand> inspect = null) : base(label)
    {
        var selected = initial.ToHashSet();
        all = options.Select(p => new SelectionOption(p.Key, p.Value, selected.Contains(p.Key), Describe, inspect?.Invoke(p.Key))).ToArray();
        Matches = all;
        Describe();
    }

    /// <summary>
    /// Обновить краткую сводку без пересоздания элементов.
    /// </summary>
    private void Describe()
    {
        var selected = all.Where(item => item.Selected).ToArray();
        Summary = selected.Length == 0 ? "Ничего не выбрано" : "Выбрано " + selected.Length + " · " +
            string.Join(", ", selected.Take(3).Select(item => item.Label)) + (selected.Length > 3 ? "…" : "");
        Changed?.Invoke();
    }

    /// <summary>
    /// Перестроить выдачу с сохранением выбора.
    /// </summary>
    /// <param name="value">Текст поиска.</param>
    partial void OnQueryChanged(string value)
    {
        var needle = value.Trim();
        Matches = all.Where(item => item.Label.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            item.Id.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}

/// <summary>
/// Один элемент списка с независимой командой просмотра состава.
/// </summary>
internal sealed partial class SelectionOption(string key, string caption, bool initial, Action changed, ICommand inspect) : ObservableObject
{
    /// <summary>
    /// Устойчивый ключ модели.
    /// </summary>
    public string Id { get; } = key;

    /// <summary>
    /// Видимая подпись.
    /// </summary>
    public string Label { get; } = caption;

    /// <summary>
    /// Дополнительная команда.
    /// </summary>
    public ICommand Inspect { get; } = inspect;

    /// <summary>
    /// Состояние отметки в черновике.
    /// </summary>
    [ObservableProperty] private bool selected = initial;

    /// <summary>
    /// Пересчитать состав.
    /// </summary>
    /// <param name="value">Новая отметка.</param>
    partial void OnSelectedChanged(bool value) => changed();
}
