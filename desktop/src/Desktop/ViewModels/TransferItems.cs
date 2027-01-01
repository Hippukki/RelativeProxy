// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RelativeProxy;

/// <summary>
/// Список сетевых интерфейсов компьютера в редакторе переноса.
/// </summary>
/// <param name="labels">Название и адрес каждой доступной частной сети.</param>
internal sealed class TransferNetwork(IReadOnlyList<string> labels) : ChoiceField("Частная сеть компьютера", labels) { }

/// <summary>
/// Группа независимых разрешений с необязательным переходом к выбору подписок.
/// </summary>
/// <param name="fields">Набор отметок до фильтрации.</param>
/// <param name="chooseLinks">Дополнительное действие для передачи ссылок.</param>
internal sealed partial class TransferChecks(ToggleField[] fields, ICommand chooseLinks = null) : ObservableObject
{
    /// <summary>
    /// Отметки для показа. Поиск по подпискам не меняет значения скрытых полей.
    /// </summary>
    [ObservableProperty] private ToggleField[] choices = fields;

    /// <summary>
    /// Команда открытия отдельных разрешений. Отсутствует у подписок без ссылок и во вложенном списке.
    /// </summary>
    public ICommand ChooseLinks { get; } = chooseLinks;

    /// <summary>
    /// Согласованные ссылки без раскрытия их адресов.
    /// </summary>
    [ObservableProperty] private string linkStatus = "Не передавать";
}

/// <summary>
/// Сверка подключений и дополнительных данных до запуска одноразового сервера.
/// </summary>
/// <param name="Profiles">Выбранные строки без логинов и паролей, включая скрытые поиском.</param>
/// <param name="Details">Правила, лимиты и источники из проверенного состава передачи.</param>
internal sealed record TransferReview(SelectionOption[] Profiles, FactItem[] Details);
