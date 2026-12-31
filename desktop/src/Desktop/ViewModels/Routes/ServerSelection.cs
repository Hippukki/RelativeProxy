// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy;

/// <summary>
/// Два связанных списка для основного или резервного сервера. Подписки различаются по ключу,
/// а добавленные вручную серверы находятся в разделе «Свои подключения».
/// </summary>
internal sealed class ServerSelection
{
    /// <summary>
    /// Серверы каждого подключения в порядке отображения.
    /// </summary>
    private readonly ConnectionRecord[][] sources;

    /// <summary>
    /// Подключение из списка подписок и ручных профилей.
    /// </summary>
    public ChoiceField Connection { get; }

    /// <summary>
    /// Серверы только выбранного подключения.
    /// </summary>
    public ChoiceField Server { get; }

    /// <summary>
    /// Выбранный сервер или отсутствие выбора, в том числе при утрате профиля.
    /// </summary>
    public ConnectionRecord Selected => Current.ElementAtOrDefault(Server.Index);

    /// <summary>
    /// Кандидаты, которые можно выбрать сейчас.
    /// </summary>
    private ConnectionRecord[] Current => sources.ElementAtOrDefault(Connection.Index) ?? [];

    /// <summary>
    /// Восстановить сохранённое назначение, не заменяя его первым доступным сервером.
    /// </summary>
    /// <param name="data">Снимок источников подписок.</param>
    /// <param name="allowed">Доступные серверы без запрещённых сочетаний.</param>
    /// <param name="selected">Идентификатор ранее указанного сервера.</param>
    /// <param name="backup">Признак резервного назначения.</param>
    /// <param name="changed">Обновление зависимых полей формы.</param>
    public ServerSelection(ClientSettings data, IEnumerable<ConnectionRecord> allowed, string selected,
        bool backup, Action changed)
    {
        sources = allowed.GroupBy(item => item.Source).OrderBy(group => group.Key != null)
            .Select(group => group.ToArray()).ToArray();
        var names = data.Subscriptions.ToDictionary(source => source.Id, source => source.Name);
        var labels = sources.Select(group => group[0].Source is string id ? names[id] : "Свои подключения").ToArray();
        int sourceIndex = Array.FindIndex(sources, group => group.Any(item => item.Id == selected));
        if (sourceIndex < 0 && sources.Length == 1) sourceIndex = 0;
        Connection = new ChoiceField(backup ? "Подключение для резерва" : "Подключение", labels, sourceIndex);
        Server = new ChoiceField(backup ? "Резервный сервер" : "Сервер", [], -1);
        UpdateServers(selected);
        Server.Changed = changed;
        Connection.Changed = () =>
        {
            UpdateServers(null);
            changed();
        };
    }

    /// <summary>
    /// Сбросить выбор при смене подключения. Совпадающие имена и позиции не означают один сервер.
    /// </summary>
    /// <param name="selected">Ключ для начального заполнения либо null при смене подключения.</param>
    private void UpdateServers(string selected)
    {
        var servers = Current;
        Server.Index = -1;
        Server.Enabled = servers.Length > 0;
        Server.Options = servers.Select(server => (server.Server.IsProxy ? "Прокси · " : "VPN · ") + server.Name).ToArray();
        Server.Index = Array.FindIndex(servers, server => server.Id == selected);
    }
}
