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
internal partial class SelectionField : EditorField
{
    /// <summary>
    /// Раскрывать список результатов только во время работы с полем поиска.
    /// </summary>
    public bool ExpandOnFocus { get; init; }

    /// <summary>
    /// В каталоге можно искать по коду сервиса, у подключений ключ служебный.
    /// </summary>
    protected bool SearchById { get; init; } = true;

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
    /// Ограничить выдачу отмеченными вариантами, не меняя поисковую строку.
    /// </summary>
    [ObservableProperty] private bool selectedOnly;

    /// <summary>
    /// Размер полного списка вне зависимости от фильтра.
    /// </summary>
    public int TotalCount => all.Length;

    /// <summary>
    /// Количество отмеченных вариантов во всём списке.
    /// </summary>
    [ObservableProperty] private int selectedCount;

    /// <summary>
    /// Отмеченные варианты в исходном порядке для проверки перед подтверждением.
    /// </summary>
    internal SelectionOption[] Chosen => all.Where(item => item.Selected).ToArray();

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
        IEnumerable<string> initial, Func<string, ICommand> inspect = null) : this(label, changed =>
        {
            var selected = initial.ToHashSet();
            return options.Select(p => new SelectionOption(p.Key, p.Value, selected.Contains(p.Key), changed, inspect?.Invoke(p.Key))).ToArray();
        })
    {
    }

    /// <summary>
    /// Подготовить строки специализированного списка с единым обработчиком отметок.
    /// </summary>
    /// <param name="label">Название списка.</param>
    /// <param name="create">Фабрика строк, получающая обработчик изменения отметки.</param>
    protected SelectionField(string label, Func<Action, SelectionOption[]> create) : base(label)
    {
        all = create(Describe);
        Matches = all;
        Describe();
    }

    /// <summary>
    /// Обновить краткую сводку без пересоздания элементов.
    /// </summary>
    private void Describe()
    {
        var selected = Chosen;
        SelectedCount = selected.Length;
        if (SelectedOnly) Filter();
        Summary = selected.Length == 0 ? "Ничего не выбрано" : "Выбрано " + selected.Length + " · " +
            string.Join(", ", selected.Take(3).Select(item => item.Label)) + (selected.Length > 3 ? "…" : "");
        Changed?.Invoke();
    }

    /// <summary>
    /// Перестроить выдачу с сохранением выбора.
    /// </summary>
    /// <param name="value">Текст поиска.</param>
    partial void OnQueryChanged(string value) => Filter();

    /// <summary>
    /// Применить новый режим показа к текущему запросу.
    /// </summary>
    /// <param name="value">Показать только отмеченные элементы.</param>
    partial void OnSelectedOnlyChanged(bool value) => Filter();

    /// <summary>
    /// Применить оба ограничения к исходному списку, сохраняя объекты строк.
    /// </summary>
    private void Filter()
    {
        var needle = Query.Trim();
        Matches = !SelectedOnly && needle.Length == 0 ? all : all.Where(item =>
            (!SelectedOnly || item.Selected) &&
            (item.Label.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             SearchById && item.Id.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToArray();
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
    /// Короткое имя для строк с отдельным описанием.
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// Источник и тип подключения без пользовательских реквизитов.
    /// </summary>
    public string Detail { get; init; }

    /// <summary>
    /// Код страны для флага, если страна известна.
    /// </summary>
    public string Country { get; init; }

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
