// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор условий и назначения маршрута. Единственная точка записи передаётся вызывающей страницей.
    /// </summary>
    internal sealed class GroupWindow : EditorWindow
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
        /// Просмотр изменений, проверка ядра и сохранение на странице маршрутов.
        /// </summary>
        readonly Func<ClientSettings, string, bool> save;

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
        TextBox groupName;

        /// <summary>
        /// Ручные домены по одному на строку.
        /// </summary>
        TextBox domains;

        /// <summary>
        /// Имена исполняемых файлов Windows.
        /// </summary>
        TextBox applications;

        /// <summary>
        /// Выбранные сервисы каталога.
        /// </summary>
        CheckPicker services;

        /// <summary>
        /// Безусловный приоритет прямого выхода приложения.
        /// </summary>
        CheckBox alwaysDirect;

        /// <summary>
        /// Прямой выход, профиль или набор серверов.
        /// </summary>
        readonly ComboBox target;

        /// <summary>
        /// Поведение группы при отказе.
        /// </summary>
        readonly ComboBox failure;

        /// <summary>
        /// Краткое предупреждение о цене и смене видимого IP.
        /// </summary>
        readonly Label impact;

        /// <summary>
        /// Блокировка без передачи совпавших соединений общему правилу.
        /// </summary>
        readonly CheckBox pause;

        /// <summary>
        /// Часть формы для редактирования общей группы серверов.
        /// </summary>
        readonly ServerPoolEditor poolEditor;

        /// <summary>
        /// Индекс первого конкретного профиля в списке назначений.
        /// </summary>
        int ProfilesStart => SavedPoolsStart + settings.Pools.Count;

        /// <summary>
        /// Создать форму для заданного правила или нового маршрута.
        /// </summary>
        /// <param name="data">Исходные настройки.</param>
        /// <param name="group">Изменяемая группа или отсутствие для новой.</param>
        /// <param name="save">Действие после успешной проверки черновика.</param>
        internal GroupWindow(ClientSettings data, RouteGroup group, Func<ClientSettings, string, bool> save)
            : base(TitleFor(group), "Проверить изменения", group?.Id == ExitRoute.Default ? 588 : 748, 640)
        {
            settings = data;
            original = group ?? new RouteGroup();
            this.save = save;
            catalog = ServiceCatalog.Read(data.Catalog);
            directory = CatalogStore.Local.Directory;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var expired = new HashSet<string>(data.Subscriptions.Where(source => source.Expired(now)).Select(source => source.Id));
            eligible = data.Connections.Where(server => !expired.Contains(server.Source)).ToArray();

            Body.SuspendLayout();
            if (original.Id != ExitRoute.Default)
                AddConditions();
            target = Body.Choice("Через что подключаться", Targets(), InitialTarget());
            poolEditor = Body.Append(new ServerPoolEditor(Body.ScaleFactor, settings, eligible), 394);
            failure = Body.Choice("Если основной выход недоступен", Policies(), InitialPolicy());
            impact = Body.Note("", Theme.Amber);
            pause = Body.Check("Приостановить передачу, сохранив совпадение правила", original.Paused);

            target.SelectedIndexChanged += (sender, args) => ChangeTarget();
            failure.SelectedIndexChanged += (sender, args) => Describe();
            if (alwaysDirect != null)
                alwaysDirect.CheckedChanged += (sender, args) => ChangeTarget();
            ChangeTarget();
            Body.ResumeLayout(true);
            Submit = Review;
        }

        /// <summary>
        /// Открыть редактор на срок одного изменения.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="data">Ревизия настроек.</param>
        /// <param name="original">Правило или отсутствие для новой группы.</param>
        /// <param name="apply">Обработчик подтверждения записи.</param>
        public static void Show(Form owner, ClientSettings data, RouteGroup original, Func<ClientSettings, string, bool> apply)
        {
            using (var dialog = new GroupWindow(data, original, apply))
                dialog.ShowDialog(owner);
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
        /// Добавить выбор сервисов, сайтов и программ для явного правила.
        /// </summary>
        void AddConditions()
        {
            groupName = Body.Input("Название группы", original.Name ?? "", 80);
            var choices = directory.Choices(catalog);
            var inspect = Body.Button("Состав набора", ShowService, Surface.Link, Glyph.Info);
            services = new CheckPicker(Body, "Поиск сервиса", choices, Names("service"), 132, inspect);
            var domainFields = Names("domain").Concat(Names("full").Select(host => "full:" + host))
                .Concat(Names("tld").Select(host => "tld:" + host)).ToArray();
            var programFields = Names("windows");
            var custom = new AppButton(Body.ScaleFactor, "Свои домены", Surface.Secondary, Glyph.Plus, 13);
            var programs = new AppButton(Body.ScaleFactor, "Программы", Surface.Secondary, Glyph.Apps, 13);
            Body.Row(custom, programs);
            domains = Lines(Body, "Домены · full: для точного хоста", domainFields, custom);
            applications = Lines(Body, "Программы Windows · по одному имени .exe в строке", programFields, programs);
            var browse = Body.Row(Body.Button("Выбрать программы…", () => Browse(this, applications), Surface.Link, Glyph.Folder));
            alwaysDirect = Body.Check("Всегда напрямую · для программ, важнее доменов", original.AlwaysDirect);
            browse.Visible = alwaysDirect.Visible = programFields.Length > 0;
            programs.Click += (sender, args) => browse.Visible = alwaysDirect.Visible = true;
        }

        /// <summary>
        /// Показать точный состав и ограничения выбранного набора.
        /// </summary>
        void ShowService()
        {
            var id = services.Current ?? services.Values.FirstOrDefault();
            if (id == null)
                throw new DisplayError("Выделите сервис в списке.");
            CatalogWindow.Details(this, directory.Describe(id, catalog));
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
            bool direct = alwaysDirect?.Checked == true;
            target.Enabled = pause.Enabled = !direct;
            if (direct)
            {
                pause.Checked = false;
                if (target.SelectedIndex != 0)
                {
                    target.SelectedIndex = 0;
                    return;
                }
            }

            int selected = target.SelectedIndex;
            bool usePool = selected >= 2 && selected < ProfilesStart;
            poolEditor.Visible = usePool;
            failure.Enabled = selected != 0;
            if (usePool)
            {
                var pool = selected == 2 ? new ServerPool() : settings.Pools[selected - SavedPoolsStart];
                poolEditor.Edit(pool, groupName?.Text ?? "");
            }
            Describe();
        }

        /// <summary>
        /// Пояснить последствия текущего выбора до перехода к итоговому просмотру.
        /// </summary>
        void Describe()
        {
            int choice = target.SelectedIndex;
            if (choice == 0)
            {
                impact.Text = "Будет виден IP обычной сети.";
                return;
            }
            var server = choice == 1 ? settings.Active : null;
            if (choice >= ProfilesStart)
                server = eligible[choice - ProfilesStart];
            var warning = server?.Server.IsProxy == true ? "Основной выход расходует трафик прокси. " : "";
            int backup = failure.SelectedIndex - BackupsStart;
            if (backup >= 0 && eligible[backup].Server.IsProxy)
                warning += "Резерв расходует трафик платного прокси. ";
            impact.Text = warning + (failure.SelectedIndex == 2 ? "При отказе изменится видимый IP." :
                "После применения уже открытая передача может прерваться.");
        }

        /// <summary>
        /// Проверить и объединить условия, сохраняя записи другой платформы.
        /// </summary>
        /// <param name="group">Редактируемая копия правила.</param>
        void ReadConditions(RouteGroup group)
        {
            group.Name = groupName.Text.Trim();
            if (group.Name.Length == 0 || settings.Groups.Any(other => other.Id != group.Id &&
                group.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Укажите уникальное название маршрута.");

            var selected = services.Values.Select(id => new RouteMember("service", id));
            var sites = domains.Lines.Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.StartsWith("full:", StringComparison.Ordinal) ?
                    new RouteMember("full", RouteEntry.Domain(line.Substring(5))) :
                    line.StartsWith("tld:", StringComparison.Ordinal) && Names("tld").Contains(line.Substring(4)) ?
                        new RouteMember("tld", line.Substring(4)) : new RouteMember("domain", RouteEntry.Domain(line)));
            var programs = applications.Lines.Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => new RouteMember("windows", RouteEntry.AppName(line)));
            var retained = original.Items.Where(member => member.Kind == "android");
            group.Items = selected.Concat(sites).Concat(programs).Concat(retained)
                .GroupBy(member => member.Key).Select(matches => matches.First()).ToList();
            if (group.Items.Count == 0)
                throw new DisplayError("Добавьте сервис, домен или программу.");
            group.AlwaysDirect = alwaysDirect.Checked;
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
            int choice = target.SelectedIndex;
            int policy = choice == 0 ? 0 : failure.SelectedIndex;
            if (choice < 0 || policy < 0)
                throw new DisplayError("Укажите действующее подключение и поведение при отказе.");

            group.Paused = pause.Checked;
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
        /// Подготовить полное изменение без перезаписи исходной конфигурации.
        /// </summary>
        /// <returns>Истина после подтверждения пользователем и успешной записи.</returns>
        bool Review()
        {
            var next = settings.Copy();
            var group = SettingsCodec.Clone(original);
            if (group.Id != ExitRoute.Default)
                ReadConditions(group);
            ReadTarget(next, group);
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

        /// <summary>
        /// Создать многострочное поле ручных правил.
        /// </summary>
        /// <param name="body">Прокручиваемая часть редактора.</param>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="values">Исходные значения по одному на строку.</param>
        /// <returns>Многострочный редактор.</returns>
        /// <param name="reveal">Команда раскрытия пустого поля.</param>
        static TextBox Lines(PageColumn body, string title, string[] values, AppButton reveal)
        {
            var label = body.Note(title, Theme.Soft, 13, true);
            var input = new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                Lines = values,
                WordWrap = false,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.Box,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                AccessibleName = title,
                Font = Theme.Font(body.Px(15)),
                MaxLength = TrafficPlan.MaxBytes
            };
            var box = body.Append(new InputPanel(input, body.ScaleFactor), 78);
            label.Visible = box.Visible = values.Length > 0;
            reveal.AccessibleName = reveal.Text;
            reveal.Click += (sender, args) =>
            {
                label.Visible = box.Visible = true;
                input.Focus();
            };
            return input;
        }

        /// <summary>
        /// Добавить несколько имён программ без сохранения путей к файлам.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="apps">Поле имён программ.</param>
        static void Browse(Form owner, TextBox apps)
        {
            using (var pick = new OpenFileDialog { Filter = "Программы Windows|*.exe", Multiselect = true })
                if (pick.ShowDialog(owner) == DialogResult.OK)
                    apps.Lines = apps.Lines.Concat(pick.FileNames.Select(Path.GetFileName)).Distinct().ToArray();
        }
    }
}
