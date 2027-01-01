// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор условий и назначения маршрута. Изменения попадают в настройки после общей проверки.
    /// </summary>
    internal sealed class GroupEditor
    {
        /// <summary>
        /// Исходная ревизия для проверки и отмены.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Группа с исходным ключом и локальными изменениями состава.
        /// </summary>
        readonly RouteGroup original;

        /// <summary>
        /// Независимый черновик оформления группы.
        /// </summary>
        readonly GroupAppearance appearance;

        /// <summary>
        /// Сравнение, проверка ядра и сохранение на странице маршрутов.
        /// </summary>
        readonly Func<ClientSettings, string, Task<bool>> save;

        /// <summary>
        /// Закреплённые условия сервисов.
        /// </summary>
        readonly ServiceCatalog catalog;

        /// <summary>
        /// Индекс сервисов на момент открытия редактора.
        /// </summary>
        readonly CatalogDirectory directory;

        /// <summary>
        /// Название группы сервисов, отсутствует у общего маршрута.
        /// </summary>
        TextField groupName;

        /// <summary>
        /// Способ подключения и резерв. У существующего прямого исключения назначение фиксировано.
        /// </summary>
        readonly RouteDestinationEditor destination;

        /// <summary>
        /// Родительская панель сохраняет черновик при переходе к составу и просмотру изменений.
        /// </summary>
        public SheetViewModel Sheet { get; }

        /// <summary>
        /// Создать редактор на копии выбранной ревизии.
        /// </summary>
        /// <param name="client">Сеанс приложения.</param>
        /// <param name="group">Исходная группа, null для новой.</param>
        /// <param name="apply">Проверка и запись настроек.</param>
        /// <param name="suggestedServer">Предложенный сервер до подтверждения назначения.</param>
        /// <param name="additions">Условия из проверки доменов, добавляемые только в черновик.</param>
        public GroupEditor(MainViewModel client, RouteGroup group, Func<ClientSettings, string, Task<bool>> apply,
            string suggestedServer = null, IEnumerable<RouteMember> additions = null)
        {
            Sheet = new SheetViewModel(TitleFor(group), "Проверить изменения", true);
            settings = client.Settings;
            original = group == null ? new RouteGroup() : SettingsCodec.Clone(group);
            if (additions != null)
                original.Items = original.Items.Concat(additions).DistinctBy(item => item.Key).ToList();
            save = apply;
            catalog = ServiceCatalog.Read(settings.Catalog);
            directory = client.Catalog.Directory;
            appearance = new GroupAppearance(client.Sheets, original);
            if (original.Id != ExitRoute.Default)
                AddConditions(client.Sheets);
            else
                Sheet.Add(appearance);
            if (original.Disabled)
                Sheet.Note("Группа отключена. Включить её можно в меню группы.", "Gold");
            else if (original.Paused)
                Sheet.Note(original.Id == ExitRoute.Default
                    ? "После подтверждения выбранное подключение заменит блокировку остального трафика."
                    : "Трафик заблокирован. Снять блокировку можно в меню группы.", "Gold");
            if (original.AlwaysDirect)
                Sheet.Note("Для этих программ сохранён приоритет прямого подключения.");
            else
                destination = new RouteDestinationEditor(client, Sheet, group, suggestedServer);
            Sheet.Submit = Review;
        }

        /// <summary>
        /// Подобрать заголовок по типу редактируемого правила.
        /// </summary>
        /// <param name="group">Правило или отсутствие при создании.</param>
        /// <returns>Название окна.</returns>
        static string TitleFor(RouteGroup group)
        {
            if (group == null)
                return "Новая группа";
            return group.Id == ExitRoute.Default ? "Остальной трафик" : "Изменить группу";
        }

        /// <summary>
        /// Прочитать исходные условия одного типа.
        /// </summary>
        /// <param name="kind">Тип условия.</param>
        /// <returns>Значения в исходном порядке.</returns>
        string[] Names(string kind) => original.Items.Where(member => member.Kind == kind).Select(member => member.Name).ToArray();

        /// <summary>
        /// Собрать название и краткое содержание правила над выбором подключения.
        /// </summary>
        /// <param name="host">Владелец панелей.</param>
        void AddConditions(SheetHost host)
        {
            groupName = Sheet.Add(new TextField("Название группы", original.Name) { MaxLength = 80 });
            Sheet.Add(appearance);
            groupName.Changed = Preview;
            int index = Sheet.Items.Count;
            string label = original.AlwaysDirect ? "Программы" : "Сервисы, домены и программы";
            Sheet.Add(host.Action(label, "List", async () =>
            {
                if (await EditMembers(host))
                {
                    Sheet.Items[index] = ((ActionItem)Sheet.Items[index]) with { Detail = Summary() };
                    Preview();
                }
            }, Summary()));
        }

        /// <summary>
        /// Пересчитать рекомендацию по текущему подтверждённому составу и названию.
        /// </summary>
        void Preview() => appearance.Suggest(GroupStyle.Automatic(groupName.Value,
            original.Items.Select(item => item.Name), false));

        /// <summary>
        /// Описать выбранные условия, включая ещё не закреплённые сервисы.
        /// </summary>
        /// <returns>Отдельная строка для каждого типа условий в черновике.</returns>
        string Summary()
        {
            var services = Names("service").ToHashSet();
            var labels = services.Count == 0 ? new Dictionary<string, string>() :
                directory.Choices(catalog).Where(pair => services.Contains(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => pair.Value);
            var members = GroupMembersItem.Create(original, id => labels.GetValueOrDefault(id, id), "Добавить условия");
            if (members.Sections.Count == 0) return members.Summary;
            return string.Join(Environment.NewLine, members.Sections.Select(row =>
                row.Label + " · " + row.Preview + (row.More.Length > 0 ? " " + row.More : "")));
        }

        /// <summary>
        /// Открыть поиск по полному каталогу, редактор доменов и выбор исполняемых файлов.
        /// </summary>
        /// <param name="host">Стек панелей с родительским черновиком.</param>
        /// <returns>Истина после принятия нового состава.</returns>
        Task<bool> EditMembers(SheetHost host)
        {
            var panel = new SheetViewModel("Состав группы", "Готово", true);
            SelectionField services = null;
            TextField domains = null;
            if (!original.AlwaysDirect)
            {
                services = panel.Add(new SelectionField("Поиск сервиса", directory.Choices(catalog), Names("service"),
                    id => host.Command(() => CatalogEditor.Details(host, directory.Describe(id, catalog), "Состав набора")))
                    { ExpandOnFocus = true });
                var sites = Names("domain").Concat(Names("full").Select(site => "full:" + site))
                    .Concat(Names("tld").Select(site => "tld:" + site));
                domains = panel.Add(new TextField("Свои домены · full: для точного хоста",
                    string.Join(Environment.NewLine, sites), lines: 3) { MaxLength = TrafficPlan.MaxBytes });
            }
            var applications = panel.Add(new TextField("Программы Windows · по одному имени .exe в строке",
                string.Join(Environment.NewLine, Names("windows")), lines: 3) { MaxLength = TrafficPlan.MaxBytes });
            panel.Add(host.Action("Выбрать программы…", "FolderOpen", () => Browse(applications)));
            panel.Submit = () =>
            {
                var items = ReadMembers(services?.Values ?? [], domains?.Value ?? "", applications.Value);
                if (items.Count == 0) throw new DisplayError("Добавьте сервис, домен или программу.");
                original.Items = items;
                return Task.FromResult(true);
            };
            return host.Open(panel);
        }

        /// <summary>
        /// Добавить имена выбранных программ без путей и повторов.
        /// </summary>
        /// <param name="applications">Список программ во вложенной панели.</param>
        /// <returns>Завершение выбора.</returns>
        static Task Browse(TextField applications)
        {
            var pick = new OpenFileDialog { Filter = "Программы Windows|*.exe", Multiselect = true };
            if (pick.ShowDialog() == true)
                applications.Value = string.Join(Environment.NewLine,
                    applications.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Concat(pick.FileNames.Select(file => Path.GetFileName(file))).Distinct(StringComparer.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        /// <summary>
        /// Объединить введённые условия, сохраняя записи другой платформы.
        /// </summary>
        /// <param name="services">Отмеченные сервисы.</param>
        /// <param name="domains">Доменные правила по одному в строке.</param>
        /// <param name="applications">Имена исполняемых файлов.</param>
        /// <returns>Проверенные условия без повторов.</returns>
        List<RouteMember> ReadMembers(string[] services, string domains, string applications)
        {
            var selected = services.Select(id => new RouteMember("service", id));
            var sites = domains.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.StartsWith("full:", StringComparison.Ordinal) ?
                    new RouteMember("full", RouteEntry.Domain(line.Substring(5))) :
                    line.StartsWith("tld:", StringComparison.Ordinal) && Names("tld").Contains(line.Substring(4)) ?
                        new RouteMember("tld", line.Substring(4)) : new RouteMember("domain", RouteEntry.Domain(line)));
            var programs = applications.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => new RouteMember("windows", RouteEntry.AppName(line)));
            var retained = original.Items.Where(member => member.Kind == "android");
            return selected.Concat(sites).Concat(programs).Concat(retained)
                .GroupBy(member => member.Key).Select(matches => matches.First()).ToList();
        }

        /// <summary>
        /// Форма меняет порядок условий и наборов. При смене только оформления оставляем исходный
        /// порядок, режим подключения и закреплённый выпуск каталога.
        /// </summary>
        /// <param name="draft">Настройки после правок общего набора.</param>
        /// <param name="group">Черновик без новых параметров оформления.</param>
        /// <param name="saved">Исходная запись до редактирования состава.</param>
        /// <returns>Назначения, условия и группы серверов сохранились.</returns>
        bool SameRoute(ClientSettings draft, RouteGroup group, RouteGroup saved)
        {
            if (!group.Items.Select(item => item.Key).ToHashSet().SetEquals(saved.Items.Select(item => item.Key)))
                return false;
            var ordered = SettingsCodec.Clone(group);
            ordered.Items = saved.Items;
            return RouteReview.Same(saved, ordered) &&
                RouteReview.Same(settings.Pools.OrderBy(pool => pool.Id).ToArray(),
                    draft.Pools.OrderBy(pool => pool.Id).ToArray());
        }

        /// <summary>
        /// Подготовить полное изменение без перезаписи исходной конфигурации.
        /// </summary>
        /// <returns>Истина после подтверждения пользователем и успешной записи.</returns>
        Task<bool> Review()
        {
            var next = settings.Copy();
            var group = SettingsCodec.Clone(original);
            if (group.Id != ExitRoute.Default)
            {
                group.Name = groupName.Value.Trim();
                if (group.Name.Length == 0 || settings.Groups.Any(other => other.Id != group.Id &&
                    group.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new DisplayError("Укажите уникальное название группы.");
                if (group.Items.Count == 0)
                    throw new DisplayError("Добавьте сервис, домен или программу.");
            }
            destination?.ApplyTo(next, group);
            var saved = settings.AllGroups.FirstOrDefault(item => item.Id == group.Id);
            bool styling = saved != null && (saved.GroupIcon != appearance.Icon || saved.GroupColor != appearance.Color);
            if (styling && SameRoute(next, group, saved))
            {
                var styled = settings.Copy();
                var stored = styled.AllGroups.Single(item => item.Id == group.Id);
                stored.GroupIcon = appearance.Icon;
                stored.GroupColor = appearance.Color;
                return save(styled, group.Id);
            }
            group.GroupIcon = appearance.Icon;
            group.GroupColor = appearance.Color;
            if (group.Id == ExitRoute.Default)
            {
                group.Paused = false;
                next.Rest = group;
            }
            else
            {
                int position = next.Groups.FindIndex(previous => previous.Id == group.Id);
                if (position < 0)
                    next.Groups.Add(group);
                else
                    next.Groups[position] = group;
            }
            next.Catalog = directory.Pin(next);
            return save(next, group.Id);
        }
    }
}
