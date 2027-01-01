// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Выбор нескольких подключений с отдельными колонками имени и источника.
/// Поиск и подсказка используют полную подпись, включая локализованное название страны.
/// </summary>
internal sealed partial class ConnectionSelectionField : SelectionField
{
    /// <summary>
    /// Создать независимый черновик отметок, не меняя переданные серверы.
    /// </summary>
    /// <param name="label">Заголовок поля.</param>
    /// <param name="settings">Снимок с подписками.</param>
    /// <param name="servers">Подключения, доступные в этой форме.</param>
    /// <param name="initial">Уже отмеченные идентификаторы.</param>
    public ConnectionSelectionField(string label, ClientSettings settings, IEnumerable<ConnectionRecord> servers,
        IEnumerable<string> initial) : base(label, changed =>
        {
            var selected = initial.ToHashSet();
            return servers.Select(server => new SelectionOption(server.Id, RouteText.Profile(settings, server),
                selected.Contains(server.Id), changed, null)
            {
                Name = server.Name,
                Country = server.Country,
                Detail = RouteText.ProfileSource(settings, server)
            }).ToArray();
        })
    {
        SearchById = false;
    }

    /// <summary>
    /// Позиция списка в DIP для возврата к этому же черновику из вложенной формы.
    /// </summary>
    internal double ListOffset { get; set; }

    /// <summary>
    /// Показать все подключения, удовлетворяющие поиску.
    /// </summary>
    [RelayCommand]
    private void ShowAll() => SelectedOnly = false;

    /// <summary>
    /// Показать отмеченные подключения, удовлетворяющие поиску.
    /// </summary>
    [RelayCommand]
    private void ShowSelected() => SelectedOnly = true;

    /// <summary>
    /// Очистить поиск, оставив активную вкладку.
    /// </summary>
    [RelayCommand]
    private void ClearSearch() => Query = "";

    /// <summary>
    /// Вернуть полный список из пустой выдачи, не меняя отметок.
    /// </summary>
    [RelayCommand]
    private void ResetFilters()
    {
        SelectedOnly = false;
        Query = "";
    }
}
