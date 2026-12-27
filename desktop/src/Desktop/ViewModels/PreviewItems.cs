// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RelativeProxy;

/// <summary>
/// Публичное представление записи импорта без адресов и реквизитов.
/// </summary>
internal sealed record ImportLine(string Name, string Country, string Detail, bool Available);

/// <summary>
/// Просмотр всех результатов с независимым выделением одной записи.
/// </summary>
internal sealed partial class ImportList(IReadOnlyList<ImportLine> items) : ObservableObject
{
    /// <summary>
    /// Список в исходном порядке поставщика.
    /// </summary>
    public IReadOnlyList<ImportLine> Entries { get; } = items;

    /// <summary>
    /// Полные сведения о выбранном сервере.
    /// </summary>
    [ObservableProperty] private ImportLine selected;
}

/// <summary>
/// Подписи для прогноза и текущего выхода.
/// </summary>
internal sealed record Destination(string Label, string Title, string Detail, string Tone, string Country = null);

/// <summary>
/// Смена маршрута одной привязкой предотвращает смешивание флага и данных разных серверов.
/// </summary>
internal sealed partial class DestinationCard : ObservableObject
{
    /// <summary>
    /// Отсутствие результата скрывает карточку.
    /// </summary>
    [ObservableProperty] private Destination value;
}
