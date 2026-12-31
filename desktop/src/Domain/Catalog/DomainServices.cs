// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy;

/// <summary>
/// Предлагает сервисы для выбранных доменов без добавления новых условий в правила.
/// </summary>
internal sealed partial class CatalogDirectory
{
    /// <summary>
    /// Сопоставить домены одним проходом по выпуску. Из нескольких подходящих условий
    /// побеждает точное имя, затем самый длинный суффикс. Неоднозначные имена остаются без подсказки.
    /// </summary>
    /// <param name="hosts">Канонические имена без портов и путей.</param>
    /// <param name="saved">Закреплённые версии наборов, в том числе из прежнего выпуска.</param>
    /// <returns>Сервис или null для каждого имени во входном порядке.</returns>
    public ServiceDefinition[] FindServices(string[] hosts, ServiceCatalog saved)
    {
        var conditions = hosts.Select(host => Conditions(host).ToArray()).ToArray();
        var wanted = conditions.SelectMany(keys => keys).ToHashSet();
        var pinned = saved.Services.ToDictionary(item => item.Id);
        var matches = new Dictionary<string, string>();

        void Add(string rule, string id)
        {
            if (!wanted.Contains(rule)) return;
            if (!matches.TryGetValue(rule, out var previous)) matches.Add(rule, id);
            else if (previous != id) matches[rule] = null;
        }

        foreach (var item in saved.Services)
        {
            if (entries.TryGetValue(item.Id, out var entry) && entry.Broad) continue;
            foreach (var domain in item.Domains) Add("domain:" + domain, item.Id);
            foreach (var host in item.Full) Add("full:" + host, item.Id);
        }

        var sources = saved.Services.Select(item => item.Source ?? item.Id).ToHashSet();
        foreach (var (id, entry) in entries)
        {
            if (entry.Broad || entry.Count > ClientSettings.MaxRules ||
                pinned.ContainsKey(id) || !sources.Add(entry.Name)) continue;
            foreach (var rule in Release.Rules(entry)) Add(rule, id);
        }

        ServiceDefinition Resolve(string[] keys)
        {
            foreach (var key in keys)
            {
                if (!matches.TryGetValue(key, out var id)) continue;
                if (id == null) return null;
                if (!pinned.TryGetValue(id, out var item))
                    pinned.Add(id, item = Expand(id, entries[id]));
                return item;
            }
            return null;
        }
        return conditions.Select(Resolve).ToArray();
    }

    /// <summary>
    /// Условия V2Fly по убыванию точности. Одна доменная зона не определяет сервис.
    /// </summary>
    /// <param name="host">Имя узла.</param>
    /// <returns>Ключи для поиска сервиса без совпадений по части метки.</returns>
    static IEnumerable<string> Conditions(string host)
    {
        yield return "full:" + host;
        while (host.Contains('.'))
        {
            yield return "domain:" + host;
            host = host[(host.IndexOf('.') + 1)..];
        }
    }
}
