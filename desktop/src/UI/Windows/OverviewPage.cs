// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Обзор действующих правил и измерений. Обновляет только содержимое карточек, сохраняя фокус и прокрутку.
    /// </summary>
    internal sealed class OverviewPage : PageColumn
    {
        /// <summary>
        /// Переход к редактированию конкретной группы.
        /// </summary>
        readonly Action<string> edit;

        /// <summary>
        /// Переход к деталям расхода.
        /// </summary>
        readonly Action<string> traffic;

        /// <summary>
        /// Переход к добавлению подключения.
        /// </summary>
        readonly Action profiles;

        /// <summary>
        /// Переход к списку правил.
        /// </summary>
        readonly Action configure;

        /// <summary>
        /// Расход за текущие сутки по всем выходам групп.
        /// </summary>
        TrafficOverview usage;

        /// <summary>
        /// Строки групп по постоянным ключам.
        /// </summary>
        readonly Dictionary<string, OverviewCard> routes = new Dictionary<string, OverviewCard>();

        /// <summary>
        /// Строки расхода по идентификаторам профилей.
        /// </summary>
        readonly Dictionary<string, BudgetCard> budgets = new Dictionary<string, BudgetCard>();

        /// <summary>
        /// Последняя показанная конфигурация.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// Текущие группы, разрешённые для них выходы и индекс условий.
        /// </summary>
        SessionPlan plan;

        /// <summary>
        /// Каталог для названий сервисов из текущей конфигурации.
        /// </summary>
        ServiceCatalog catalog;

        /// <summary>
        /// Измерения выходов от сетевого процесса.
        /// </summary>
        IReadOnlyDictionary<string, ExitReading> checks;

        /// <summary>
        /// Подтверждённое назначение каждой группы.
        /// </summary>
        IReadOnlyDictionary<string, string> exits;

        /// <summary>
        /// Признак активной сессии.
        /// </summary>
        bool running;

        /// <summary>
        /// Есть записи, ожидающие следующего подключения.
        /// </summary>
        bool pending;

        /// <summary>
        /// Предыдущая запись статистики завершилась ошибкой.
        /// </summary>
        bool unreadable;

        /// <summary>
        /// Время следующего обновления по часам устройства в секундах Unix.
        /// </summary>
        long nextRefresh;

        /// <summary>
        /// Подготовить область сводки и действия перехода к подробностям.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="edit">Команда изменения выбранной группы.</param>
        /// <param name="traffic">Открыть расход и лимиты.</param>
        /// <param name="profiles">Открыть подключения.</param>
        /// <param name="configure">Открыть все правила.</param>
        public OverviewPage(float scale, Action<string> edit, Action<string> traffic, Action profiles, Action configure) : base(scale)
        {
            this.edit = edit;
            this.traffic = traffic;
            this.profiles = profiles;
            this.configure = configure;
        }

        /// <summary>
        /// Показать именно работающий снимок, не меняя фокус при поступлении измерений.
        /// </summary>
        /// <param name="snapshot">Действующий снимок подключений и правил.</param>
        /// <param name="readings">Результаты проверок по выходам.</param>
        /// <param name="selected">Назначения, подтверждённые ядром.</param>
        /// <param name="capped">Профили, приостановленные по расходу.</param>
        /// <param name="deferred">Наличие отложенных изменений.</param>
        /// <param name="unavailable">Ошибка записи статистики.</param>
        /// <param name="connected">Признак запущенного сетевого процесса.</param>
        /// <param name="force">Обновить сразу, без ожидания таймера.</param>
        public void UpdateState(ClientSettings snapshot, IReadOnlyDictionary<string, ExitReading> readings,
            IReadOnlyDictionary<string, string> selected, ISet<string> capped, bool deferred, bool unavailable,
            bool connected, bool force)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bool rebuild = data != snapshot || pending != deferred || running != connected || unreadable != unavailable;
            if (!force && !rebuild && now < nextRefresh && nextRefresh <= now + 30)
                return;
            nextRefresh = now + (connected ? 1 : 15);
            checks = readings;
            exits = selected;
            data = snapshot;
            pending = deferred;
            running = connected;
            unreadable = unavailable;
            if (rebuild || Controls.Count == 0)
                Rebuild();
            if (data == null || routes.Count == 0)
                return;
            UpdateBudgets(capped);
            foreach (var route in plan.Routes)
                UpdateGroup(route, capped);
        }

        /// <summary>
        /// Согласовать графики пакетов и дневные суммы маршрутов за одно чтение архива.
        /// </summary>
        /// <param name="capped">Профили, остановленные сетевым процессом.</param>
        void UpdateBudgets(ISet<string> capped)
        {
            var today = DateTime.Today;
            usage = new TrafficOverview(today);
            var limits = data.Limits.Where(limit => budgets.ContainsKey(limit.Profile)).ToArray();
            var seeds = TrafficStorage.Archive.Seed(limits, today, usage);
            for (int index = 0; index < limits.Length; index++)
            {
                var limit = limits[index];
                var seed = seeds[index];
                bool closed = capped.Contains(limit.Profile) ||
                    limit.Stop && (seed.Unavailable || unreadable || seed.Used >= limit.Bytes);
                budgets[limit.Profile].UpdateUsage(limit, seed, usage.Days(limit.Profile), closed, unreadable);
            }
        }

        /// <summary>
        /// Перестроить список при изменении набора групп и лимитов.
        /// </summary>
        void Rebuild()
        {
            SuspendLayout();
            try
            {
                ClearPage();
                routes.Clear();
                budgets.Clear();
                plan = null;
                if (data == null)
                {
                    Note("Настройки недоступны. Проверьте права доступа и повторите загрузку.", Theme.Amber);
                    return;
                }
                plan = new SessionPlan(data);
                catalog = ServiceCatalog.Read(data.Catalog);
                ShowNotices();
                if (data.Connections.Count == 0 && data.Groups.Count == 0 && !running)
                {
                    ShowWelcome();
                    return;
                }
                AddRoutes();
                AddBudgets();
            }
            finally
            {
                FitSummary();
                ResumeLayout(true);
            }
        }

        /// <summary>
        /// Указать различия между текущим сеансом и сохранёнными данными.
        /// </summary>
        void ShowNotices()
        {
            if (pending)
                Note("Здесь показан действующий сеанс. Сохранённые изменения вступят в силу после переподключения.", Theme.Amber);
            if (unreadable)
                Note("Архив не прочитан или не записан. Выходы с остановкой могут быть закрыты. " +
                    "Проверьте диск и переподключитесь.", Theme.Amber);
        }

        /// <summary>
        /// Подсказать первый шаг пользователю без профилей и собственных правил.
        /// </summary>
        void ShowWelcome()
        {
            Section("Первое подключение");
            Entry("Добавить подписку или прокси", "Ссылка HTTPS, ручная настройка или перенос по QR",
                Glyph.Plus, Theme.Mint, profiles);
            Info("", "Для одного профиля создавать группы не нужно. Если хотите использовать разные выходы, " +
                "выберите приложения и сайты в «Маршрутах».", Theme.Sky);
        }

        /// <summary>
        /// Разместить общий маршрут после групп с явными условиями.
        /// </summary>
        void AddRoutes()
        {
            Section(data.Single ? "Подключение и исключения" : "Маршруты",
                Button("Настроить", configure, Surface.Link, Glyph.Right), context: "Расход за сегодня");
            var groups = plan.Groups.Values.OrderBy(item => item.Id == ExitRoute.Default).ToArray();
            for (int index = 0; index < groups.Length; index++)
            {
                var group = groups[index];
                bool last = index == groups.Length - 1;
                var row = new OverviewCard(ScaleFactor, () => Details(group), index == 0, last);
                routes.Add(group.Id, Append(row, 73, last ? 18 : 0));
            }
        }

        /// <summary>
        /// Разместить пакеты с графиками под всеми маршрутами.
        /// </summary>
        void AddBudgets()
        {
            foreach (var limit in data.Limits)
            {
                var profile = plan.FindProfile(limit.Profile);
                if (profile != null)
                    budgets.Add(limit.Profile, Append(new BudgetCard(ScaleFactor, profile.Name, () => traffic(profile.Id)), 108, 12));
            }
        }

        /// <summary>
        /// Адаптировать вертикальные отступы к фактической высоте области, не уменьшая шрифт.
        /// </summary>
        public void FitSummary()
        {
            if (routes.Count == 0)
                return;
            int rowHeight = Height < Px(325) ? 55 : Height < Px(415) ? 58 : Height < Px(480) ? 65 : 73;
            foreach (var row in routes.Values)
                row.FitRow(rowHeight);
            foreach (var budget in budgets.Values)
                budget.FitPanel(Height < Px(480));
        }

        /// <summary>
        /// Показать фактическое назначение и расход группы, сохранив строку при сбое.
        /// </summary>
        /// <param name="route">Подготовленный маршрут.</param>
        /// <param name="capped">Профили, закрытые по лимиту.</param>
        void UpdateGroup(ExitRoute route, ISet<string> capped)
        {
            var group = plan.Groups[route.Id];
            var items = group.Id == ExitRoute.Default ? "Без отдельных правил" : RouteText.Items(catalog, group);
            var total = unreadable ? null : usage.Total(group.Id);
            var target = DescribeOutput(group, route, capped);
            routes[group.Id].Set(group.Name, items, target, total.HasValue ? TrafficDates.Format(total) : "—");
        }

        /// <summary>
        /// Отделить приостановку и отказ от обычной проверки сервера.
        /// </summary>
        /// <param name="group">Действующая группа.</param>
        /// <param name="route">Возможные выходы.</param>
        /// <param name="capped">Профили, закрытые по лимиту.</param>
        /// <returns>Данные одной строки на момент обновления.</returns>
        RouteLabel DescribeOutput(RouteGroup group, ExitRoute route, ISet<string> capped)
        {
            exits.TryGetValue(group.Id, out var output);
            if (group.Paused || running && output == ExitRoute.Block)
            {
                bool limited = route.Servers.Any(capped.Contains);
                string reason = group.Paused ? "Выберите замену" : "Проверьте серверы";
                if (limited)
                    reason = unreadable ? "Архив недоступен" : "Лимит исчерпан";
                return RouteLabel.Problem("Остановлено", reason, limited);
            }

            var profile = running ? plan.FindProfile(output) : PlannedProfile(group);
            ExitReading reading = null;
            if (running && output != null)
                checks.TryGetValue(output, out reading);
            if (reading?.Available == false)
                return RouteLabel.Problem("Нет ответа", profile?.Name ?? "Проверьте сеть");

            bool direct = running && output != null ? output == ExitRoute.Direct : group.Target == "direct";
            bool proxy = profile?.Server.IsProxy == true;
            string country = running ? reading?.Exit?.Country : profile?.Country;
            string title = OutputTitle(group, output, country, direct);
            string detail = OutputDetail(group, profile, direct);
            return new RouteLabel(title, detail, RouteText.Symbol(group, direct, proxy),
                RouteText.Accent(direct, proxy), running && !direct ? country : null, reading?.Milliseconds);
        }

        /// <summary>
        /// Найти заранее выбранный сервер, не предполагая результат автовыбора.
        /// </summary>
        /// <param name="group">Сохранённое правило.</param>
        /// <returns>Конкретный профиль или отсутствие фиксированного назначения.</returns>
        ConnectionRecord PlannedProfile(RouteGroup group)
        {
            if (group.Target == "active")
                return data.Active;
            if (group.Target == "profile")
                return plan.FindProfile(group.Reference);
            var pool = data.Pools.Find(candidate => candidate.Id == group.Reference);
            return plan.FindProfile(pool?.Pin);
        }

        /// <summary>
        /// Отделить страну работающего сервера от неподтверждённого назначения.
        /// </summary>
        /// <param name="group">Показанное правило.</param>
        /// <param name="output">Выбор ядра.</param>
        /// <param name="country">Страна выхода или метка сохранённого сервера.</param>
        /// <param name="direct">Направление без посредников.</param>
        /// <returns>Первая строка назначения.</returns>
        string OutputTitle(RouteGroup group, string output, string country, bool direct)
        {
            if (running && output == null)
                return "Проверка…";
            if (direct)
                return "Напрямую";
            if (country != null)
                return Countries.Name(country) ?? country;
            if (!running)
                return group.Target == "pool" ? "Автовыбор" : "Отключено";
            return checks.ContainsKey(output) ? "Страна неизвестна" : "Проверка…";
        }

        /// <summary>
        /// Подписать профиль или показать действие для восстановления.
        /// </summary>
        /// <param name="group">Действующее правило.</param>
        /// <param name="profile">Выбранный сервер.</param>
        /// <param name="direct">Прямой выход.</param>
        /// <returns>Вторая строка назначения.</returns>
        string OutputDetail(RouteGroup group, ConnectionRecord profile, bool direct)
        {
            if (direct)
                return group.AlwaysDirect ? "Всегда напрямую" :
                    group.Target == "direct" ? "Обычная сеть" : "Прямой резерв";
            if (profile != null)
                return RouteText.ShortProfile(profile);
            return RouteText.Target(data, group);
        }

        /// <summary>
        /// Открыть полные названия, назначение и сведения об измерении выбранной группы.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        void Details(RouteGroup group)
        {
            try
            {
                using (var dialog = new EditorWindow(group.Name, "Открыть настройку", 532, 648))
                {
                    var body = dialog.Body;
                    if (group.Name.Length > 30)
                        body.Note(group.Name, Theme.Text, 16, true);
                    var content = group.Items.Count > 0 ? RouteText.Items(catalog, group) : "Без отдельных правил";
                    body.Info(RouteText.Target(data, group), content, Theme.Sky, Glyph.Routes);
                    body.Note("Сегодня · " + TrafficDates.Format(unreadable ? null : usage.Total(group.Id)), Theme.Soft);
                    if (running && exits.TryGetValue(group.Id, out var exit))
                    {
                        body.Note(plan.Describe(exit), exit == ExitRoute.Block ? Theme.Amber : Theme.Mint, 16, true);
                        if (checks.TryGetValue(exit, out var reading))
                        {
                            var strip = body.Append(new ConnectionStrip(body.ScaleFactor), 88);
                            strip.Reset(true);
                            strip.SetExit(reading.Exit);
                            if (reading.Available)
                                strip.SetLatency(reading.Milliseconds.ToString(CultureInfo.InvariantCulture));
                            body.Note((reading.Available ? "Проверено " : "Выход не ответил ") +
                                DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("G"));
                        }
                        else if (exit == ExitRoute.Block)
                            RecoveryActions(dialog, group);
                    }
                    body.Info("", RouteText.Failure(data, group), Theme.Sky);
                    if (pending)
                        body.Note("Карточка относится к текущему сеансу. Редактор откроет сохранённые настройки.", Theme.Amber);
                    var result = dialog.ShowDialog(FindForm());
                    if (result == DialogResult.OK)
                        edit(group.Id);
                    else if (result == DialogResult.Retry)
                        profiles();
                    else if (result == DialogResult.Yes)
                        traffic(null);
                }
            }
            catch (Exception ex) { Prompt.Tell(FindForm(), "Маршрут", Session.SafeMessage(ex), Notice.Caution); }
        }

        /// <summary>
        /// Предложить проверку соединений и расхода без автоматического изменения правил.
        /// </summary>
        /// <param name="dialog">Окно сведений.</param>
        /// <param name="group">Группа, для которой остановлена передача.</param>
        void RecoveryActions(EditorWindow dialog, RouteGroup group)
        {
            var body = dialog.Body;
            body.Note(group.Paused ? "Выберите замену или снимите приостановку в настройках." :
                "Проверьте серверы, страну и лимиты. После восстановления откройте соединение заново.", Theme.Amber);
            body.Row(body.Button("Подключения", () => dialog.DialogResult = DialogResult.Retry, Surface.Secondary, Glyph.Server),
                body.Button("Расход и лимиты", () => dialog.DialogResult = DialogResult.Yes, Surface.Secondary, Glyph.Chart));
        }
    }
}
