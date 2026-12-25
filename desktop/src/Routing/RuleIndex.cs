// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Общий источник условий для конфигурации ядра, прогноза и проекции правил браузера.
    /// </summary>
    internal sealed class RuleIndex
    {
        /// <summary>
        /// Одно эффективное назначение на каждое нормализованное условие.
        /// </summary>
        readonly Dictionary<string, RuleMatch> index = new Dictionary<string, RuleMatch>(StringComparer.Ordinal);

        /// <summary>
        /// Назначение без совпавшего правила.
        /// </summary>
        public readonly RouteGroup Rest;

        /// <summary>
        /// Условия без дубликатов с учётом ручных исключений.
        /// </summary>
        public IEnumerable<RuleMatch> Entries => index.Values;

        /// <summary>
        /// Развернуть каталожные условия после безусловных исключений и ручных правил.
        /// </summary>
        /// <param name="groups">Активные маршруты с общим назначением.</param>
        /// <param name="catalog">Принятая версия каталога.</param>
        public RuleIndex(IEnumerable<RouteGroup> groups, ServiceCatalog catalog)
        {
            var all = groups.ToArray();
            Rest = all.Single(group => group.Id == ExitRoute.Default);
            var declared = new Dictionary<string, RouteGroup>();
            foreach (var group in all.OrderByDescending(group => group.AlwaysDirect))
                foreach (var member in group.Items)
                {
                    if (member.Kind == "service")
                    {
                        if (declared.TryGetValue(member.Name, out var previous))
                            throw new RuleConflict(new RuleMatch(previous, member), new RuleMatch(group, member));
                        declared.Add(member.Name, group);
                    }
                    else
                        Add(new RuleMatch(group, member));
                }
            foreach (var pair in declared)
            {
                var service = catalog.Get(pair.Key);
                foreach (var member in service.Members)
                    Add(new RuleMatch(pair.Value, member, service));
            }
        }

        /// <summary>
        /// Не зависеть от порядка добавления, не подменять ручные исключения обновлением каталога.
        /// </summary>
        /// <param name="item">Ручное или каталожное условие.</param>
        void Add(RuleMatch item)
        {
            string key = item.Member.Key;
            if (!index.TryGetValue(key, out var old) || item.Priority > old.Priority)
            {
                index[key] = item;
                return;
            }
            if (item.Priority < old.Priority)
                return;
            if (item.Group.Id != old.Group.Id)
                throw new RuleConflict(old, item);
            old.Services.AddRange(item.Services);
        }

        /// <summary>
        /// Найти правило по нормализованному домену, приложению или обоим без открытия сайта.
        /// </summary>
        /// <param name="app">Имя программы без пути или отсутствие при проверке одного сайта.</param>
        /// <param name="domain">Домен в ASCII либо отсутствие для проверки программы.</param>
        /// <returns>Совпавшее правило либо общее назначение.</returns>
        public RuleMatch Match(string app, string domain)
        {
            index.TryGetValue("windows/" + app?.ToLowerInvariant(), out var application);
            if (application?.Group.AlwaysDirect == true)
                return application;
            string name = domain?.TrimEnd('.').ToLowerInvariant();
            while (!string.IsNullOrEmpty(name))
            {
                if (index.TryGetValue("domain/" + name, out var site))
                    return site;
                int dot = name.IndexOf('.');
                if (dot < 0)
                    break;
                name = name.Substring(dot + 1);
            }
            return application ?? new RuleMatch(Rest);
        }

        /// <summary>
        /// Подготовить согласованный черновик. Для пересечения двух наборов создаётся узкое ручное исключение.
        /// </summary>
        /// <param name="draft">Снимок редактора до сохранения.</param>
        /// <param name="choose">Выбор владельца совпадения или отмена.</param>
        /// <returns>Истина после явного устранения всех конфликтов.</returns>
        public static bool Resolve(ClientSettings draft, Func<RuleConflict, string> choose)
        {
            var catalog = ServiceCatalog.Read(draft.Catalog);
            for (int attempt = 0; attempt <= ClientSettings.MaxRules; attempt++)
            {
                draft.Validate();
                try
                {
                    new RuleIndex(draft.AllGroups, catalog);
                    if (draft.Groups.SelectMany(group => group.Items).Any(member => member.Kind == "service"))
                        draft.Catalog = draft.Catalog ?? ServiceCatalog.BuiltIn;
                    return true;
                }
                catch (RuleConflict conflict)
                {
                    var id = choose(conflict);
                    if (id == null)
                        return false;
                    var winner = id == conflict.First.Group.Id ? conflict.First : conflict.Second;
                    ClientSettings.Require(id == winner.Group.Id);
                    var other = id == conflict.First.Group.Id ? conflict.Second : conflict.First;
                    var member = winner.Member;
                    if (winner.Services.Count > 0)
                        winner.Group.Items.Add(member);
                    else
                    {
                        other.Group.Items.RemoveAll(entry => entry.Key == member.Key);
                        if (other.Group.Items.Count == 0)
                            draft.Groups.Remove(other.Group);
                    }
                }
            }
            throw new DisplayError("Слишком много пересечений правил. Проверьте состав выбранных наборов.");
        }
    }
}
