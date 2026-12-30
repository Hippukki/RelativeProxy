// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RelativeProxy;

/// <summary>
/// Способ подключения, доступный при создании и изменении группы.
/// </summary>
/// <param name="Key">Значение назначения в настройках.</param>
/// <param name="Title">Название способа.</param>
/// <param name="Description">Подсказка под названием.</param>
/// <param name="Icon">Значок из темы клиента.</param>
internal sealed record RouteMode(string Key, string Title, string Description, string Icon);

/// <summary>
/// Переключатель назначения. Новая группа требует явного выбора пользователя.
/// </summary>
internal sealed partial class RouteModeField : ObservableObject
{
    /// <summary>
    /// Три взаимоисключающих способа подключения.
    /// </summary>
    public IReadOnlyList<RouteMode> Options { get; } =
    [
        new("direct", "Напрямую", "Обычная сеть", "Globe"),
        new("profile", "Один сервер", "Прокси или VPN", "Server"),
        new("pool", "Группа серверов", "Автовыбор", "Layers")
    ];

    /// <summary>
    /// Текущее назначение либо отсутствие выбора.
    /// </summary>
    [ObservableProperty] private RouteMode selected;

    /// <summary>
    /// Обновление полей под переключателем.
    /// </summary>
    private readonly Action changed;

    /// <summary>
    /// Восстановить способ подключения без вызова обработчика формы.
    /// </summary>
    /// <param name="initial">Ключ способа или null для новой группы.</param>
    /// <param name="onChange">Обработчик выбора.</param>
    public RouteModeField(string initial, Action onChange)
    {
        Selected = Options.FirstOrDefault(mode => mode.Key == initial);
        changed = onChange;
    }

    /// <summary>
    /// Перестроить связанные поля при изменении назначения.
    /// </summary>
    /// <param name="value">Выбранный способ подключения.</param>
    partial void OnSelectedChanged(RouteMode value) => changed?.Invoke();
}
