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
    /// Редактор условий и назначения маршрута. Единственная точка записи передаётся вызывающей страницей.
    /// </summary>
    internal sealed class GroupEditor
    {
        /// <summary>
        /// Первая позиция ранее сохранённого набора после прямого выхода, активного профиля и нового набора.
        /// </summary>
        const int SavedPoolsStart = 3;

        /// <summary>
        /// Первая позиция резервного профиля после вариантов без резерва.
        /// </summary>
        const int BackupsStart = 3;

        /// <summary>
        /// Исходная ревизия, которую отмена оставляет без изменений.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Исходное правило с постоянным ключом либо новая группа.
        /// </summary>
        readonly RouteGroup original;

        /// <summary>
        /// Независимый черновик оформления группы.
        /// </summary>
        readonly GroupAppearance appearance;

        /// <summary>
        /// Просмотр изменений, проверка ядра и сохранение на странице маршрутов.
        /// </summary>
        readonly Func<ClientSettings, string, Task<bool>> save;

        /// <summary>
        /// Доступные серверы без истёкших подписок.
        /// </summary>
        readonly ConnectionRecord[] eligible;

        /// <summary>
        /// Каталог текущей версии данных для просмотра состава набора.
        /// </summary>
        readonly ServiceCatalog catalog;

        /// <summary>
        /// Индекс при открытии редактора. Фоновая загрузка не меняет сделанный выбор.
        /// </summary>
        readonly CatalogDirectory directory;

        /// <summary>
        /// Введённое название группы.
        /// </summary>
        TextField groupName;

        /// <summary>
        /// Ручные домены по одному на строку.
        /// </summary>
        TextField domains;

        /// <summary>
        /// Имена исполняемых файлов Windows.
        /// </summary>
        TextField applications;

        /// <summary>
        /// Выбранные сервисы каталога.
        /// </summary>
        SelectionField services;

        /// <summary>
        /// Безусловный приоритет прямого выхода приложения.
        /// </summary>
        ToggleField alwaysDirect;

        /// <summary>
        /// Прямой выход, профиль или набор серверов.
        /// </summary>
        readonly ChoiceField target;

        /// <summary>
        /// Поведение группы при отказе.
        /// </summary>
        readonly ChoiceField failure;

        /// <summary>
        /// Краткое предупреждение о цене и смене видимого IP.
        /// </summary>
        readonly NoteItem impact;

        /// <summary>
        /// Блокировка без передачи совпавших соединений общему правилу.
        /// </summary>
        readonly ToggleField pause;

        /// <summary>
        /// Часть формы для редактирования общей группы серверов.
        /// </summary>
        ServerPoolEditor poolEditor;

        /// <summary>
        /// Индекс первого конкретного профиля в списке назначений.
        /// </summary>
        int ProfilesStart => SavedPoolsStart + settings.Pools.Count;

        /// <summary>
        /// Поля сохраняются при переходе к просмотру изменений.
        /// </summary>
        public SheetViewModel Sheet { get; }

        /// <summary>
        /// Создать редактор на копии выбранной ревизии.
        /// </summary>
        /// <param name="client">Сеанс приложения.</param>
        /// <param name="group">Исходная группа, null для новой.</param>
        /// <param name="apply">Проверка и запись настроек.</param>
        public GroupEditor(MainViewModel client, RouteGroup group, Func<ClientSettings, string, Task<bool>> apply)
        {
            Sheet = new SheetViewModel(TitleFor(group), "Проверить изменения", true);
            settings = client.Settings;
            original = group ?? new RouteGroup();
            save = apply;
            catalog = ServiceCatalog.Read(settings.Catalog);
            directory = client.Catalog.Directory;
            eligible = ServerPoolEditor.Eligible(settings);
            appearance = new GroupAppearance(client.Sheets, original);
            if (original.Id != ExitRoute.Default)
                AddConditions(client.Sheets);
            else
                Sheet.Add(appearance);
            target = Sheet.Add(new ChoiceField("Через что подключаться", Targets(), InitialTarget()));
            failure = Sheet.Add(new ChoiceField("Если основной выход недоступен", Policies(), InitialPolicy()));
            impact = Sheet.Note("", "Gold");
            pause = Sheet.Add(new ToggleField("Приостановить передачу, сохранив совпадение правила", original.Paused));
            target.Changed = ChangeTarget;
            failure.Changed = Describe;
            if (alwaysDirect != null) alwaysDirect.Changed = ChangeTarget;
            ChangeTarget();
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
                return "Новый маршрут";
            return group.Id == ExitRoute.Default ? "Остальной трафик" : "Изменить маршрут";
        }

        /// <summary>
        /// Прочитать исходные условия одного типа.
        /// </summary>
        /// <param name="kind">Тип условия.</param>
        /// <returns>Значения в исходном порядке.</returns>
        string[] Names(string kind) => original.Items.Where(member => member.Kind == kind).Select(member => member.Name).ToArray();

        /// <summary>
        /// Заполнить сервисы, домены и исполняемые файлы. У общего маршрута этого блока нет.
        /// </summary>
        /// <param name="host">Владелец панелей.</param>
        void AddConditions(SheetHost host)
        {
            groupName = Sheet.Add(new TextField("Название группы", original.Name) { MaxLength = 80 });
            Sheet.Add(appearance);
            services = Sheet.Add(new SelectionField("Поиск сервиса", directory.Choices(catalog), Names("service"),
                id => host.Command(() => CatalogEditor.Details(host, directory.Describe(id, catalog), "Состав набора"))));
            var sites = Names("domain").Concat(Names("full").Select(host => "full:" + host))
                .Concat(Names("tld").Select(host => "tld:" + host));
            domains = Sheet.Add(new TextField("Свои домены · full: для точного хоста",
                string.Join(Environment.NewLine, sites), lines: 3) { MaxLength = TrafficPlan.MaxBytes });
            applications = Sheet.Add(new TextField("Программы Windows · по одному имени .exe в строке",
                string.Join(Environment.NewLine, Names("windows")), lines: 3) { MaxLength = TrafficPlan.MaxBytes });
            // Поиск по каталогу не затрагивает оформление. Список выбранных ключей меняют только отметки.
            var chosen = Names("service");
            void Preview() => appearance.Suggest(GroupStyle.Automatic(groupName.Value,
                chosen.Concat(domains.Value.Split('\n')).Concat(applications.Value.Split('\n')).Concat(Names("android")), false));
            services.Changed = () => { chosen = services.Values; Preview(); };
            groupName.Changed = domains.Changed = applications.Changed = Preview;
            Sheet.Add(host.Action("Выбрать программы…", "FolderOpen", Browse));
            alwaysDirect = Sheet.Add(new ToggleField("Всегда напрямую · для программ, важнее доменов", original.AlwaysDirect));
        }

        /// <summary>
        /// Добавить несколько имён из системного диалога, без путей к файлам.
        /// </summary>
        /// <returns>Завершение выбора.</returns>
        private Task Browse()
        {
            var pick = new OpenFileDialog { Filter = "Программы Windows|*.exe", Multiselect = true };
            if (pick.ShowDialog() == true)
                applications.Value = string.Join(Environment.NewLine,
                    applications.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Concat(pick.FileNames.Select(Path.GetFileName)).Distinct(StringComparer.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        /// <summary>
        /// Собрать варианты назначения в том же порядке, что при чтении выбора.
        /// </summary>
        /// <returns>Подписи, включая источник конкретного профиля.</returns>
        string[] Targets()
        {
            var choices = new List<string> { "Напрямую", "Активный профиль", "Новая группа серверов" };
            choices.AddRange(settings.Pools.Select(pool => "Группа серверов · " + pool.Name));
            choices.AddRange(eligible.Select(server => RouteText.Profile(settings, server)));
            return choices.ToArray();
        }

        /// <summary>
        /// Определить начальную позицию по ключу, не подставляя первый доступный сервер.
        /// </summary>
        /// <returns>Позиция в списке или −1, если назначение пропало.</returns>
        int InitialTarget()
        {
            switch (original.Target)
            {
                case "direct":
                    return 0;
                case "active":
                    return 1;
                case "profile":
                    int serverIndex = Array.FindIndex(eligible, server => server.Id == original.Reference);
                    return serverIndex < 0 ? -1 : ProfilesStart + serverIndex;
                case "pool":
                    int poolIndex = settings.Pools.FindIndex(pool => pool.Id == original.Reference);
                    return poolIndex < 0 ? -1 : SavedPoolsStart + poolIndex;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// Предложить только допустимые варианты отказа и резервные профили.
        /// </summary>
        /// <returns>Упорядоченные подписи условий отказа.</returns>
        string[] Policies() => new[]
        {
            "Только выбранные серверы, затем остановка",
            "Остановить сразу при обрыве",
            "Перейти напрямую · видимый IP изменится"
        }.Concat(eligible.Select(server => "Резерв · " + RouteText.Profile(settings, server))).ToArray();

        /// <summary>
        /// Найти исходное действие, сохраняя отсутствие утраченного резерва.
        /// </summary>
        /// <returns>Позиция политики или −1 при недоступном резерве.</returns>
        int InitialPolicy()
        {
            switch (original.Failure)
            {
                case "direct":
                    return 2;
                case "immediate":
                    return 1;
                case "backup":
                    int index = Array.FindIndex(eligible, server => server.Id == original.Backup);
                    return index < 0 ? -1 : BackupsStart + index;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// При безусловном исключении разрешать только прямое назначение без паузы и резерва.
        /// </summary>
        void ChangeTarget()
        {
            bool direct = alwaysDirect?.Value == true;
            target.Enabled = pause.Enabled = !direct;
            if (direct)
            {
                pause.Value = false;
                if (target.Index != 0)
                {
                    target.Index = 0;
                    return;
                }
            }

            int selected = target.Index;
            bool usePool = selected >= 2 && selected < ProfilesStart;
            if (poolEditor != null)
                foreach (var item in poolEditor.Fields) Sheet.Items.Remove(item);
            failure.Enabled = selected != 0;
            if (usePool)
            {
                var pool = selected == 2 ? new ServerPool() : settings.Pools[selected - SavedPoolsStart];
                poolEditor = new ServerPoolEditor(settings, eligible, pool, groupName?.Value ?? "");
                int position = Sheet.Items.IndexOf(failure);
                foreach (var item in poolEditor.Fields) Sheet.Items.Insert(position++, item);
            }
            Describe();
        }

        /// <summary>
        /// Пояснить последствия текущего выбора до перехода к итоговому просмотру.
        /// </summary>
        void Describe()
        {
            int choice = target.Index;
            if (choice == 0)
            {
                impact.Text = "Будет виден IP обычной сети.";
                return;
            }
            var server = choice == 1 ? settings.Active : null;
            if (choice >= ProfilesStart)
                server = eligible[choice - ProfilesStart];
            var warning = server?.Server.IsProxy == true ? "Основной выход расходует трафик прокси. " : "";
            int backup = failure.Index - BackupsStart;
            if (backup >= 0 && eligible[backup].Server.IsProxy)
                warning += "Резерв расходует трафик платного прокси. ";
            impact.Text = warning + (failure.Index == 2 ? "При отказе изменится видимый IP." :
                "После применения уже открытая передача может прерваться.");
        }

        /// <summary>
        /// Проверить и объединить условия, сохраняя записи другой платформы.
        /// </summary>
        /// <param name="group">Редактируемая копия правила.</param>
        void ReadConditions(RouteGroup group)
        {
            group.Name = groupName.Value.Trim();
            if (group.Name.Length == 0 || settings.Groups.Any(other => other.Id != group.Id &&
                group.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Укажите уникальное название маршрута.");

            var selected = services.Values.Select(id => new RouteMember("service", id));
            var sites = domains.Value.Split('\n', StringSplitOptions.TrimEntries).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.StartsWith("full:", StringComparison.Ordinal) ?
                    new RouteMember("full", RouteEntry.Domain(line.Substring(5))) :
                    line.StartsWith("tld:", StringComparison.Ordinal) && Names("tld").Contains(line.Substring(4)) ?
                        new RouteMember("tld", line.Substring(4)) : new RouteMember("domain", RouteEntry.Domain(line)));
            var programs = applications.Value.Split('\n', StringSplitOptions.TrimEntries).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => new RouteMember("windows", RouteEntry.AppName(line)));
            var retained = original.Items.Where(member => member.Kind == "android");
            group.Items = selected.Concat(sites).Concat(programs).Concat(retained)
                .GroupBy(member => member.Key).Select(matches => matches.First()).ToList();
            if (group.Items.Count == 0)
                throw new DisplayError("Добавьте сервис, домен или программу.");
            group.AlwaysDirect = alwaysDirect.Value;
            if (group.AlwaysDirect && group.Items.Any(member => member.Kind != "windows" && member.Kind != "android"))
                throw new DisplayError("Исключение «Всегда напрямую» действует только для программ.");
        }

        /// <summary>
        /// Перенести выбранное назначение и порядок отказа в черновик.
        /// </summary>
        /// <param name="draft">Копия настроек.</param>
        /// <param name="group">Редактируемая копия правила.</param>
        void ReadTarget(ClientSettings draft, RouteGroup group)
        {
            int choice = target.Index;
            int policy = choice == 0 ? 0 : failure.Index;
            if (choice < 0 || policy < 0)
                throw new DisplayError("Укажите действующее подключение и поведение при отказе.");

            group.Paused = pause.Value;
            group.Reference = null;
            if (choice >= ProfilesStart)
            {
                group.Target = "profile";
                group.Reference = eligible[choice - ProfilesStart].Id;
            }
            else if (choice >= 2)
            {
                group.Target = "pool";
                group.Reference = poolEditor.ApplyTo(draft);
            }
            else
                group.Target = choice == 0 ? "direct" : "active";

            group.Failure = policy >= BackupsStart ? "backup" : new[] { "stop", "immediate", "direct" }[policy];
            group.Backup = policy >= BackupsStart ? eligible[policy - BackupsStart].Id : null;
            if (ConnectionActions.OverlapsBackup(draft, group))
                throw new DisplayError("Резерв должен отличаться от основного выхода.");
        }

        /// <summary>
        /// Форма меняет порядок условий и наборов. При смене только оформления оставляем исходный
        /// порядок, режим подключения и закреплённый выпуск каталога.
        /// </summary>
        /// <param name="draft">Настройки после правок общего набора.</param>
        /// <param name="group">Черновик без новых параметров оформления.</param>
        /// <returns>Назначения, условия и группы серверов сохранились.</returns>
        bool SameRoute(ClientSettings draft, RouteGroup group)
        {
            if (!group.Items.Select(item => item.Key).ToHashSet().SetEquals(original.Items.Select(item => item.Key)))
                return false;
            var ordered = SettingsCodec.Clone(group);
            ordered.Items = original.Items;
            return RouteReview.Same(original, ordered) &&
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
                ReadConditions(group);
            ReadTarget(next, group);
            bool styling = original.GroupIcon != appearance.Icon || original.GroupColor != appearance.Color;
            if (styling && SameRoute(next, group))
            {
                var styled = settings.Copy();
                var saved = styled.AllGroups.Single(item => item.Id == group.Id);
                saved.GroupIcon = appearance.Icon;
                saved.GroupColor = appearance.Color;
                return save(styled, group.Id);
            }
            group.GroupIcon = appearance.Icon;
            group.GroupColor = appearance.Color;
            if (group.Id == ExitRoute.Default)
                next.Rest = group;
            else
            {
                int position = next.Groups.FindIndex(previous => previous.Id == group.Id);
                if (position < 0)
                    next.Groups.Add(group);
                else
                    next.Groups[position] = group;
            }
            next.Catalog = directory.Pin(next);
            next.Single = false;
            return save(next, group.Id);
        }

    }
}
