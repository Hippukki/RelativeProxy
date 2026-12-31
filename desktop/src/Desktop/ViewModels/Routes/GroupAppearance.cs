// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Предпросмотр в форме группы. До подтверждения вложенной панели выбор не меняется.
/// </summary>
internal sealed partial class GroupAppearance : ObservableObject
{
    /// <summary>
    /// Название и состав черновика определяют рекомендацию.
    /// </summary>
    private GroupStyle automatic;

    /// <summary>
    /// Значок, закреплённый пользователем.
    /// </summary>
    public string Icon { get; private set; }

    /// <summary>
    /// Отдельный выбор цвета.
    /// </summary>
    public string Color { get; private set; }

    /// <summary>
    /// Открыть сетку с копией текущего оформления.
    /// </summary>
    public ICommand Edit { get; }

    /// <summary>
    /// Образец для кнопки в форме.
    /// </summary>
    public GroupStyle Preview => automatic.WithChoice(Icon, Color);

    /// <summary>
    /// Показать закреплённые поля, в том числе при частичном выборе.
    /// </summary>
    public string Description => (Icon, Color) switch
    {
        (null, null) => $"Авто · {Preview.Icon.Name} · {Preview.Color.Name}",
        (null, _) => $"{Preview.Icon.Name} (авто) · {Preview.Color.Name}",
        (_, null) => $"{Preview.Icon.Name} · {Preview.Color.Name} (авто)",
        _ => $"{Preview.Icon.Name} · {Preview.Color.Name}"
    };

    /// <summary>
    /// Подготовить независимый черновик оформления.
    /// </summary>
    /// <param name="host">Стек редакторов.</param>
    /// <param name="original">Исходная группа, в том числе новая без названия.</param>
    public GroupAppearance(SheetHost host, RouteGroup original)
    {
        Icon = original.GroupIcon;
        Color = original.GroupColor;
        automatic = GroupStyle.Automatic(original.Name ?? "", original.Items.Select(item => item.Name),
            original.Id == ExitRoute.Default);
        Edit = host.Command(() => Choose(host));
    }

    /// <summary>
    /// Обновить подсказку после изменения названия или состава.
    /// </summary>
    /// <param name="suggestion">Пара без ручных переопределений.</param>
    public void Suggest(GroupStyle suggestion)
    {
        automatic = suggestion;
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(Description));
    }

    /// <summary>
    /// Подтвердить только изменения внутренней панели. Запись настроек остаётся в редакторе маршрута.
    /// </summary>
    /// <param name="host">Владелец панели.</param>
    /// <returns>Завершение выбора или отмены.</returns>
    private async Task Choose(SheetHost host)
    {
        var sheet = new SheetViewModel("Оформление группы", "Готово", true);
        var picker = sheet.Add(new GroupStylePicker(automatic, Icon, Color));
        if (!await host.Open(sheet)) return;
        Icon = picker.Icon;
        Color = picker.Color;
        Suggest(automatic);
    }
}

/// <summary>
/// Временный выбор с раздельным сбросом полей. Поиск не затрагивает закреплённый значок.
/// </summary>
internal sealed partial class GroupStylePicker : ObservableObject
{
    /// <summary>
    /// Рекомендация на момент открытия.
    /// </summary>
    private readonly GroupStyle automatic;

    /// <summary>
    /// Ключ значка или автоматический режим.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Preview)), NotifyPropertyChangedFor(nameof(IconMode))]
    private string icon;

    /// <summary>
    /// Ключ цвета или автоматический режим.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Preview)), NotifyPropertyChangedFor(nameof(ColorMode))]
    private string color;

    /// <summary>
    /// Условие поиска по русской подписи и имени Lucide.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Icons))]
    private string query = "";

    /// <summary>
    /// Предварительный вид при выборе.
    /// </summary>
    public GroupStyle Preview => automatic.WithChoice(Icon, Color);

    /// <summary>
    /// Подпись текущего значка.
    /// </summary>
    public string IconMode => "Значок · " + (Icon == null ? "Авто" : Preview.Icon.Name);

    /// <summary>
    /// Подпись текущего цвета.
    /// </summary>
    public string ColorMode => "Цвет · " + (Color == null ? "Авто" : Preview.Color.Name);

    /// <summary>
    /// Стабильные элементы сохраняют фокус при выборе и смене оттенка.
    /// </summary>
    private readonly GroupOption[] symbols = GroupStyle.Icons.Values
        .Select(item => new GroupOption(item.Id, item.Name, item.Path)).ToArray();

    /// <summary>
    /// Значки, подходящие под строку поиска.
    /// </summary>
    public IEnumerable<GroupOption> Icons => symbols.Where(item =>
        item.Name.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase) ||
        item.Id.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Палитра в том же порядке, что и на телефоне.
    /// </summary>
    public GroupOption[] Colors { get; } = GroupStyle.Colors.Values
        .Select(item => new GroupOption(item.Id, item.Name, item.Hex)).ToArray();

    /// <summary>
    /// Перенести рамку вслед за выбранным значком.
    /// </summary>
    /// <param name="value">Ключ значка или автоматический режим.</param>
    partial void OnIconChanged(string value)
    {
        var selected = Preview.Icon.Id;
        foreach (var item in symbols) item.IsChosen = item.Id == selected;
    }

    /// <summary>
    /// Отметить итоговый оттенок.
    /// </summary>
    /// <param name="value">Ключ цвета или автоматический режим.</param>
    partial void OnColorChanged(string value)
    {
        var selected = Preview.Color.Id;
        foreach (var item in Colors) item.IsChosen = item.Id == selected;
    }

    /// <summary>
    /// Собрать редактор с отдельной копией выбранных ключей.
    /// </summary>
    /// <param name="suggestion">Подобранное оформление.</param>
    /// <param name="selectedIcon">Закреплённая иконка.</param>
    /// <param name="selectedColor">Закреплённый цвет.</param>
    public GroupStylePicker(GroupStyle suggestion, string selectedIcon, string selectedColor)
    {
        automatic = suggestion;
        Icon = selectedIcon;
        Color = selectedColor;
        if (Icon == null) OnIconChanged(null);
        if (Color == null) OnColorChanged(null);
    }

    /// <summary>
    /// Закрепить значок либо вернуть подбор.
    /// </summary>
    /// <param name="value">Ключ кнопки или пустое значение.</param>
    [RelayCommand]
    private void PickIcon(string value) => Icon = value;

    /// <summary>
    /// Закрепить оттенок либо вернуть подбор.
    /// </summary>
    /// <param name="value">Ключ кнопки или пустое значение.</param>
    [RelayCommand]
    private void PickColor(string value) => Color = value;

    /// <summary>
    /// Вернуть оба автоматических значения.
    /// </summary>
    [RelayCommand]
    private void Reset()
    {
        Icon = Color = null;
        Query = "";
    }
}

/// <summary>
/// Значок или оттенок с локальной отметкой для текущего редактора.
/// </summary>
internal sealed partial class GroupOption(string id, string name, string value) : ObservableObject
{
    /// <summary>
    /// Ключ для закрепления.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// Подпись кнопки для клавиатуры и экранного диктора.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Геометрия или цвет из поставки.
    /// </summary>
    public string Value { get; } = value;

    /// <summary>
    /// Показывать отметку для текущего значения.
    /// </summary>
    [ObservableProperty] private bool isChosen;
}
