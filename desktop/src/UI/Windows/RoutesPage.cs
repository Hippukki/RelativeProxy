// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Список групп, общий маршрут и каталог с предварительным просмотром решений.
    /// </summary>
    internal sealed class RoutesPage : PageColumn
    {
        /// <summary>
        /// Последний подтверждённый снимок редактора.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// Снимок для отмены последней подтверждённой правки.
        /// </summary>
        ClientSettings undo;

        /// <summary>
        /// Строки для обновления текущего выхода при переключении в фоне.
        /// </summary>
        readonly Dictionary<string, OverviewCard> cards = new Dictionary<string, OverviewCard>();

        /// <summary>
        /// Получатель сохранённой ревизии для обновления других разделов.
        /// </summary>
        readonly Action<ClientSettings> saved;

        /// <summary>
        /// Измерения текущего сеанса.
        /// </summary>
        readonly IReadOnlyDictionary<string, ExitReading> checks;

        /// <summary>
        /// Текущий выбор ядра по группам.
        /// </summary>
        readonly IReadOnlyDictionary<string, string> exits;

        /// <summary>
        /// Список реальных ответов, доступный только до отключения.
        /// </summary>
        readonly IReadOnlyList<RouteObservation> observed;

        /// <summary>
        /// Признак работающего туннеля.
        /// </summary>
        readonly bool running;

        /// <summary>
        /// Создать раздел управления маршрутами.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="settings">Согласованный снимок настроек.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="checks">Последние результаты проверок выходов.</param>
        /// <param name="exits">Назначения, уже подтверждённые ядром.</param>
        /// <param name="observed">События с ответами за текущий сеанс.</param>
        /// <param name="saved">Действие после сохранения новой версии.</param>
        public RoutesPage(float scale, ClientSettings settings, bool running,
            IReadOnlyDictionary<string, ExitReading> checks, IReadOnlyDictionary<string, string> exits,
            IReadOnlyList<RouteObservation> observed, Action<ClientSettings> saved) : base(scale)
        {
            AddItem = () => Edit(null);
            data = settings;
            this.checks = checks;
            this.exits = exits;
            this.observed = observed;
            this.running = running;
            this.saved = saved;
            Render();
        }

        /// <summary>
        /// Сгруппировать назначения по приоритету, оставив дополнительные действия в меню строки.
        /// </summary>
        void Render()
        {
            SuspendLayout();
            try
            {
                ClearPage();
                cards.Clear();
                var catalog = ServiceCatalog.Read(data.Catalog);
                if (data.Single)
                {
                    Note("Включён один профиль. Обычные группы сохранены, прямые исключения действуют.", Theme.Amber);
                    Row(Button("Вернуться к правилам", ResumeGroups, Surface.Secondary, Glyph.Routes));
                }
                if (running)
                    Note("Изменения вступят в силу после переподключения.", Theme.Amber);

                AddRule(data.Rest, catalog, true, true);
                Section("Группы сервисов", Button("Каталог", () => Catalog(catalog), Surface.Link, Glyph.Apps));
                var groups = data.Groups.Where(group => !group.AlwaysDirect).ToArray();
                if (groups.Length == 0)
                    Note("Нажмите «Добавить», чтобы выбрать сервисы, приложения или свои домены.");
                ShowGroups(groups, catalog);

                var exceptions = data.Groups.Where(group => group.AlwaysDirect).ToArray();
                if (exceptions.Length > 0)
                {
                    Section("Особые правила");
                    ShowGroups(exceptions, catalog);
                }
                if (undo != null)
                    Row(Button("Отменить последнее изменение", Undo, Surface.Secondary, Glyph.Undo));
                Info("", "«Всегда напрямую» имеет приоритет. Затем учитывается самый точный домен, правило программы и общий маршрут. " +
                    "Если программа не распознана, защищённый трафик может быть остановлен.", Theme.Sky);
            }
            finally { ResumeLayout(true); }
        }

        /// <summary>
        /// Показать список правил с общим контуром.
        /// </summary>
        /// <param name="groups">Группы одного раздела.</param>
        /// <param name="catalog">Названия сервисов.</param>
        void ShowGroups(RouteGroup[] groups, ServiceCatalog catalog)
        {
            for (int index = 0; index < groups.Length; index++)
                AddRule(groups[index], catalog, index == 0, index == groups.Length - 1);
        }

        /// <summary>
        /// Подготовить строку правила и привязать команды к выбранной группе.
        /// </summary>
        /// <param name="group">Сохранённое назначение.</param>
        /// <param name="catalog">Состав сервисов.</param>
        /// <param name="first">Начало списка.</param>
        /// <param name="last">Конец списка.</param>
        void AddRule(RouteGroup group, ServiceCatalog catalog, bool first, bool last)
        {
            bool fallback = group.Id == ExitRoute.Default;
            var card = Append(new OverviewCard(ScaleFactor, () => Edit(group), first, last, true), 73, last ? 13 : 0);
            string items = fallback ? "При отсутствии правила" : RouteText.Items(catalog, group);
            var connection = group.Target == "active" ? data.Active :
                data.Connections.Find(profile => profile.Id == group.Reference && group.Target == "profile");
            bool direct = group.Target == "direct";
            bool proxy = connection?.Server.IsProxy == true;
            bool missing = (group.Target == "profile" || group.Target == "active") && connection == null;
            bool paused = group.Paused || missing;
            string title = paused ? "Приостановлено" : TargetTitle(group, connection);
            string detail = connection == null || paused ? RouteText.Target(data, group) :
                (group.Target == "active" ? "Активный · " : "") + connection.Name;
            if (direct && !group.AlwaysDirect && !paused)
                detail = "Обычная сеть";
            var target = paused
                ? RouteLabel.Problem(title, detail)
                : new RouteLabel(title, detail, RouteText.Symbol(group, direct, proxy),
                    RouteText.Accent(direct, proxy), connection?.Country);
            string summary = fallback ? "" : "Правил · " + group.Items.Count;
            card.Set(group.Name, items, target, summary);
            cards.Add(group.Id, card);
            UpdateOutput(group.Id);
            if (!fallback)
                card.AttachMenu(RuleMenu(card, group));
        }

        /// <summary>
        /// Отделить смешанные наборы от полностью прокси- или VPN-групп.
        /// </summary>
        /// <param name="group">Сохранённое назначение.</param>
        /// <param name="connection">Конкретный сервер, если он задан.</param>
        /// <returns>Вид подключения без обещания конкретного выхода.</returns>
        string TargetTitle(RouteGroup group, ConnectionRecord connection)
        {
            if (group.Target == "direct")
                return "Напрямую";
            if (connection != null)
                return connection.Server.IsProxy ? "Прокси" : "VPN";
            var pool = data.Pools.Find(item => item.Id == group.Reference);
            if (pool == null)
                return "Нет назначения";
            var members = new HashSet<string>(pool.Members);
            var types = data.Connections.Where(item => members.Contains(item.Id))
                .Select(item => item.Server.IsProxy).Distinct().Take(2).ToArray();
            if (types.Length != 1)
                return "Группа серверов";
            return types[0] ? "Прокси" : "VPN";
        }

        /// <summary>
        /// Обновить одну группу, даже если пользователь продолжает просматривать правила.
        /// </summary>
        /// <param name="id">Ключ группы.</param>
        public void UpdateOutput(string id)
        {
            if (running && cards.TryGetValue(id, out var card))
                card.SetCurrent(exits.TryGetValue(id, out string output) ? Current(output) : "Проверка…");
        }

        /// <summary>
        /// Подписать выход отдельно от сохранённой настройки.
        /// </summary>
        /// <param name="output">Назначение, полученное от ядра.</param>
        /// <returns>Краткое имя работающего направления.</returns>
        string Current(string output)
        {
            if (output == ExitRoute.Direct)
                return "Напрямую";
            if (output == ExitRoute.Block)
                return "Остановлено";
            return data.Connections.Find(server => server.Id == output)?.Name ?? "Сервер изменился";
        }

        /// <summary>
        /// Предложить изменение, проверку или удаление с подтверждением.
        /// </summary>
        /// <param name="owner">Строка маршрута.</param>
        /// <param name="group">Пользовательская группа.</param>
        /// <returns>Доступное с клавиатуры меню.</returns>
        ActionMenu RuleMenu(Control owner, RouteGroup group)
        {
            var menu = new ActionMenu(owner, ScaleFactor);
            menu.Command("Изменить", () => Edit(group));
            menu.Command("Проверить маршрут", () => Verify(group));
            menu.Items.Add(new ToolStripSeparator());
            menu.Command("Удалить", () =>
            {
                var next = data.Copy();
                next.Groups.RemoveAll(item => item.Id == group.Id);
                Apply(next, null);
            }, true);
            return menu;
        }

        /// <summary>
        /// Согласовать выход из режима одного подключения.
        /// </summary>
        void ResumeGroups()
        {
            var next = data.Copy();
            next.Single = false;
            Apply(next, null);
        }

        /// <summary>
        /// Предложить прежнее состояние поверх текущей ревизии без потери проверки конфликтов.
        /// </summary>
        void Undo()
        {
            var earlier = undo.Copy();
            earlier.Revision = data.Revision;
            Apply(earlier, null);
        }

        /// <summary>
        /// Перейти с обзора к актуальной версии конкретного назначения.
        /// </summary>
        /// <param name="id">Ключ открываемой группы.</param>
        public void Open(string id)
        {
            var group = data.AllGroups.FirstOrDefault(candidate => candidate.Id == id);
            if (group == null)
                Prompt.Tell(FindForm(), "Маршрут изменился", "Группа была удалена. Текущий сеанс использует прежние правила до отключения.");
            else
                Edit(group);
        }

        /// <summary>
        /// Открыть единый редактор условий и назначения.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        void Edit(RouteGroup group) => GroupWindow.Show(FindForm(), data, group, Apply);

        /// <summary>
        /// Показать безопасный прогноз, не отправляя запрос на введённый адрес.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        public void Verify(RouteGroup group = null)
        {
            var match = RouteInspector.Show(FindForm(), data, group, running, checks, exits, observed);
            if (match != null)
                Edit(match);
        }

        /// <summary>
        /// Проверить итоговую конфигурацию ядром до сохранения. Ошибка не меняет действующие правила.
        /// </summary>
        /// <param name="next">Проверяемый черновик.</param>
        /// <param name="focus">Ключ редактируемой группы при наличии.</param>
        /// <returns>Истина после подтверждения и сохранения.</returns>
        bool Apply(ClientSettings next, string focus)
        {
            if (!RouteReview.Confirm(FindForm(), data, next, focus, running))
                return false;
            var plan = new SessionPlan(next);
            using (var engine = new Engine())
                engine.Start(TunnelConfig.Managed(plan.Servers, plan.Routes, new EnginePorts()), true);
            UserSettings.Save(next);
            undo = data;
            data = next;
            saved(next);
            Render();
            return true;
        }

        /// <summary>
        /// Показать наборы, встроенное обновление и возможность загрузки новой версии из файла.
        /// </summary>
        /// <param name="catalog">Принятая версия каталога.</param>
        void Catalog(ServiceCatalog catalog)
        {
            using (var form = new EditorWindow("Каталог сервисов · " + catalog.Version, "Закрыть", 672, 668))
            {
                var body = form.Body;
                body.Row(body.Button("Обновить из файла", () =>
                {
                    using (var picker = new OpenFileDialog { Filter = "Каталог JSON|*.json", CheckFileExists = true })
                    {
                        if (picker.ShowDialog(form) != DialogResult.OK)
                            return;
                        if (new FileInfo(picker.FileName).Length > ServiceCatalog.MaxBytes)
                            throw new DisplayError("Файл каталога превышает 1 МиБ.");
                        var text = File.ReadAllText(picker.FileName, new UTF8Encoding(false, true));
                        if (UpdateCatalog(form, catalog, text))
                            form.Close();
                    }
                }, Surface.Main, Glyph.Folder));
                if (ServiceCatalog.Read(null).Version > catalog.Version)
                    body.Row(body.Button("Проверить новую встроенную версию", () =>
                    {
                        if (UpdateCatalog(form, catalog, ServiceCatalog.BuiltIn))
                            form.Close();
                    }));
                foreach (var service in catalog.Services)
                    body.Info(service.Name, service.Description(), Theme.Sky, Glyph.Apps);
                form.ShowDialog(FindForm());
            }
        }

        /// <summary>
        /// Перечислить добавленные и исключённые условия, затем разрешить конфликты обычным редактором.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="catalog">Принятая версия каталога.</param>
        /// <param name="text">Текст JSON без сетевого запроса.</param>
        /// <returns>Истина при успешном обновлении каталога.</returns>
        bool UpdateCatalog(Form owner, ServiceCatalog catalog, string text)
        {
            var proposed = ServiceCatalog.Read(text);
            var changes = catalog.DescribeUpdate(data, proposed);
            using (var review = new EditorWindow("Изменения каталога", "Далее"))
            {
                review.Body.Note(changes);
                review.Body.Note("Ручные правила сохранятся. Пересечения потребуют явного выбора.", Theme.Mint);
                if (review.ShowDialog(owner) != DialogResult.OK)
                    return false;
            }
            var next = data.Copy();
            next.Catalog = text;
            return Apply(next, null);
        }
    }
}
