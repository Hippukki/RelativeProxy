// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy;

/// <summary>
/// Один тип условий. Полный текст предназначен для окна сведений, первые названия — для строки.
/// </summary>
internal sealed record MemberSection(string Label, string Icon, int Count, string Value, string Tip, string Preview, string More);

/// <summary>
/// Сводка явных условий Windows без раскрытия внутренних правил сервисов и пакетов Android.
/// </summary>
internal sealed record GroupMembersItem(string Summary, IReadOnlyList<MemberSection> Sections)
{
    /// <summary>
    /// Есть ли на компьютере условия для просмотра.
    /// </summary>
    public bool HasSections => Sections.Count > 0;

    /// <summary>
    /// Подписанные списки для экранного диктора и проверки изменений.
    /// </summary>
    public string Description { get; } = Sections.Count == 0 ? Summary :
        string.Join(Environment.NewLine, Sections.Select(row => row.Label + " · " + row.Value));

    /// <summary>
    /// Собрать подписи из того же снимка, что и назначение строки.
    /// </summary>
    /// <param name="catalog">Закреплённая версия каталога.</param>
    /// <param name="group">Правило или общий маршрут.</param>
    /// <param name="empty">Подпись общего маршрута на текущем экране.</param>
    /// <returns>Сводка и до трёх подписанных списков.</returns>
    public static GroupMembersItem Create(ServiceCatalog catalog, RouteGroup group, string empty = "Без отдельных правил") =>
        Create(group, id => catalog.Get(id).Name, empty);

    /// <summary>
    /// Разделить условия по типам, сохраняя порядок пользователя внутри каждого списка.
    /// </summary>
    /// <param name="group">Правило из снимка или редактируемый черновик.</param>
    /// <param name="serviceName">Название сервиса в соответствующей версии каталога.</param>
    /// <param name="empty">Подпись при отсутствии условий.</param>
    /// <returns>Только отображаемые условия. Состав правила для переноса не меняется.</returns>
    public static GroupMembersItem Create(RouteGroup group, Func<string, string> serviceName, string empty)
    {
        var services = new List<string>();
        var apps = new List<string>();
        var domains = new List<string>();
        foreach (var item in group.Items)
        {
            switch (item.Kind)
            {
                case "service": services.Add(serviceName(item.Name)); break;
                case "windows": apps.Add(item.Name); break;
                case "domain": domains.Add(item.Name); break;
                case "full":
                case "tld": domains.Add(item.Kind + ":" + item.Name); break;
            }
        }

        var rows = new List<MemberSection>(3);
        var counts = new List<string>(3);
        void Add(List<string> values, string icon, string title, string one, string few, string many)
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
            string separator = values == services ? ", " : Environment.NewLine;
            int shown = values == services && (apps.Count > 0 || domains.Count > 0) ? 1 : 3;
            string value = string.Join(separator, values);
            string tip = n <= 3 ? value : string.Join(separator, values.Take(3)) + "  +" + (n - 3);
            rows.Add(new MemberSection(title, icon, n, value, tip, string.Join(", ", values.Take(shown)),
                n > shown ? "+" + (n - shown) : ""));
        }

        Add(services, "LayoutGrid", "Сервисы", "сервис", "сервиса", "сервисов");
        Add(domains, "Globe", "Домены", "домен", "домена", "доменов");
        Add(apps, "Monitor", "Программы", "программа", "программы", "программ");
        if (counts.Count == 0)
            return new GroupMembersItem(group.Items.Count == 0 ? empty : "Только для Android", rows);
        string summary = counts.Count == 3 ? counts[0] + ", " + counts[1] + " и " + counts[2] : string.Join(" и ", counts);
        return new GroupMembersItem(summary, rows);
    }
}
