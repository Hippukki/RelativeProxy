// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;

namespace RelativeProxy;

/// <summary>
/// Сводка и раскрываемый список явных условий группы без внутренних правил каталога.
/// </summary>
internal sealed record GroupMembersItem(string Summary, IReadOnlyList<FactItem> Sections)
{
    /// <summary>
    /// Разделить условия по типам, сохраняя порядок пользователя внутри каждого списка.
    /// </summary>
    /// <param name="catalog">Каталог из того же снимка, что и группа.</param>
    /// <param name="group">Правило с явно указанным составом.</param>
    /// <returns>Строка для свёрнутого состояния и до трёх подписанных списков.</returns>
    public static GroupMembersItem Create(ServiceCatalog catalog, RouteGroup group)
    {
        var services = new List<string>();
        var apps = new List<string>();
        var domains = new List<string>();
        foreach (var item in group.Items)
        {
            switch (item.Kind)
            {
                case "service": services.Add(catalog.Get(item.Name).Name); break;
                case "windows": apps.Add(item.Name); break;
                case "android": apps.Add(item.Name + " (Android)"); break;
                case "full": domains.Add("full:" + item.Name); break;
                default: domains.Add(item.Name); break;
            }
        }

        var rows = new List<FactItem>();
        var counts = new List<string>();
        void Add(List<string> values, string separator, string title, string one, string few, string many)
        {
            int n = values.Count;
            if (n == 0) return;
            string word = n % 100 is >= 11 and <= 14 ? many : (n % 10) switch
            {
                1 => one,
                2 or 3 or 4 => few,
                _ => many
            };
            counts.Add(n + " " + word);
            rows.Add(new FactItem(title, string.Join(separator, values)));
        }

        Add(services, ", ", "Сервисы", "сервис", "сервиса", "сервисов");
        Add(apps, Environment.NewLine, "Программы", "программа", "программы", "программ");
        Add(domains, Environment.NewLine, "Домены", "домен", "домена", "доменов");
        string summary = counts.Count == 3 ? counts[0] + ", " + counts[1] + " и " + counts[2] : string.Join(" и ", counts);
        return new GroupMembersItem(summary, rows);
    }
}
