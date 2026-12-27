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
                {
                    if (member.Kind == "full" && index.TryGetValue("domain/" + member.Name, out var manual) &&
                        manual.Services.Count == 0)
                        continue;
                    Add(new RuleMatch(pair.Value, member, service));
                }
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
            return Site(name, true) ?? application ?? new RuleMatch(Rest);
        }

        /// <summary>
        /// Проверяет полное имя один раз и переходит к родительским суффиксам по границе точки.
        /// </summary>
        /// <param name="name">Проверяемое имя.</param>
        /// <param name="exact">Учитывать совпадение только самого хоста.</param>
        /// <returns>Первое совпадение или отсутствие доменного условия.</returns>
        RuleMatch Site(string name, bool exact)
        {
            if (exact && index.TryGetValue("full/" + name, out var host))
                return host;
            while (!string.IsNullOrEmpty(name))
            {
                int dot = name.IndexOf('.');
                if (index.TryGetValue((dot < 0 ? "tld/" : "domain/") + name, out var site))
                    return site;
                if (dot < 0)
                    break;
                name = name.Substring(dot + 1);
            }
            return null;
        }

        /// <summary>
        /// Находит владельца условия до выбора программы. Для суффикса проверяется наследуемый маршрут.
        /// </summary>
        /// <param name="item">Типизированное условие.</param>
        /// <returns>Группа или отсутствие доменного совпадения, когда требуется знать программу.</returns>
        public RouteGroup ConditionGroup(RouteMember item)
        {
            if (item.Kind == "full" || item.Kind == "domain" || item.Kind == "tld")
                return Site(item.Name, item.Kind == "full")?.Group;
            return index.TryGetValue(item.Key, out var program) ? program.Group : Rest;
        }

        /// <summary>
        /// Подготовить согласованный черновик. Для пересечения двух наборов создаётся узкое ручное исключение.
        /// </summary>
        /// <param name="draft">Снимок редактора до сохранения.</param>
        /// <param name="choose">Выбор владельца совпадения или отмена.</param>
        /// <returns>Истина после явного устранения всех конфликтов.</returns>
        public static bool Resolve(ClientSettings draft, Func<RuleConflict, string> choose) =>
            ResolveAsync(draft, conflict => System.Threading.Tasks.Task.FromResult(choose(conflict))).GetAwaiter().GetResult();

        /// <summary>
        /// Приостановить проверку черновика до выбора группы пользователем.
        /// </summary>
        /// <param name="draft">Копия настроек для редактирования.</param>
        /// <param name="choose">Получение идентификатора победителя или отмены.</param>
        /// <returns>Все конфликты устранены без отмены выбора.</returns>
        public static async System.Threading.Tasks.Task<bool> ResolveAsync(ClientSettings draft,
            Func<RuleConflict, System.Threading.Tasks.Task<string>> choose)
        {
            var catalog = ServiceCatalog.Read(draft.Catalog);
            for (int attempt = 0; attempt <= ClientSettings.MaxRules; attempt++)
            {
                draft.Validate();
                try
                {
                    new RuleIndex(draft.AllGroups, catalog);
                    return true;
                }
                catch (RuleConflict conflict)
                {
                    var id = await choose(conflict);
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
