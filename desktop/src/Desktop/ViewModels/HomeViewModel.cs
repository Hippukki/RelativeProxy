// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy
{
    /// <summary>
    /// Строка обзора или маршрутов. Сохраняет фокус при поступлении новых показаний.
    /// </summary>
    internal sealed partial class RouteRow(RouteGroup group, string detail, ICommand open, ICommand more = null) : ObservableObject
    {
        /// <summary>
        /// Исходное правило для обновления назначения.
        /// </summary>
        public RouteGroup Group { get; } = group;

        /// <summary>
        /// Значок вычисляется один раз при создании строки, независимо от обновлений трафика.
        /// </summary>
        public GroupStyle Badge { get; } = GroupStyle.For(group);

        /// <summary>
        /// Имя закреплённой группы.
        /// </summary>
        public string Name => Group.Name;

        /// <summary>
        /// Сервисы, программы или домены.
        /// </summary>
        public string Detail { get; } = detail;

        /// <summary>
        /// Команда открытия редактора или просмотра.
        /// </summary>
        public ICommand Open { get; } = open;

        /// <summary>
        /// Контекстные команды на странице маршрутов.
        /// </summary>
        public ICommand More { get; } = more;

        /// <summary>
        /// В начале секции разделитель уже нарисован границей внешней карточки.
        /// </summary>
        public bool First { get; init; }

        /// <summary>
        /// Назначение, полученное от сетевого процесса.
        /// </summary>
        [ObservableProperty, NotifyPropertyChangedFor(nameof(Description))] private RouteLabel output;

        /// <summary>
        /// Расход по группе за местные сутки.
        /// </summary>
        [ObservableProperty, NotifyPropertyChangedFor(nameof(Description))] private string total;

        /// <summary>
        /// Назначение, последняя задержка и расход доступны программам экранного доступа.
        /// </summary>
        public string Description => string.Join(" · ", new[] { Detail, Output?.Title, Output?.Detail,
            Output?.Milliseconds != null ? Output.Latency : null, Total }.Where(value => !string.IsNullOrEmpty(value)));

        /// <summary>
        /// Менять только действительно отличающиеся значения.
        /// </summary>
        /// <param name="label">Состояние назначения.</param>
        /// <param name="amount">Форматированный объём.</param>
        public void Update(RouteLabel label, string amount = null)
        {
            if (!label.Matches(Output))
                Output = label;
            Total = amount;
        }
    }

    /// <summary>
    /// Накопленный расход одной подписки с дневным рядом за её расчётный период.
    /// </summary>
    internal sealed record BudgetRow(string Name, string Amount, string Message, string Period, double Fraction,
        string Tone, IReadOnlyList<long?> Days, ICommand Open);

    /// <summary>
    /// Обзор использует действующий снимок, даже когда уже сохранены другие настройки.
    /// </summary>
    internal sealed partial class HomeViewModel(MainViewModel client) : ObservableObject
    {
        /// <summary>
        /// Общие команды сеанса.
        /// </summary>
        public MainViewModel Client { get; } = client;

        /// <summary>
        /// Страны и ортографическая проекция загружаются один раз.
        /// </summary>
        private static readonly Globe Atlas = new();

        /// <summary>
        /// Полушарие до подключения не зависит от настроек и разделяется всеми экземплярами обзора.
        /// </summary>
        private static readonly Globe.Frame Idle = Atlas.Project(new Globe.Routes());

        /// <summary>
        /// Последний подтверждённый набор дуг.
        /// </summary>
        private Globe.Routes paths = new();

        /// <summary>
        /// Геометрия проекции до масштабирования окном.
        /// </summary>
        [ObservableProperty] private Globe.Frame frame = Idle;

        /// <summary>
        /// Конфигурация, по которой построен индекс.
        /// </summary>
        private ClientSettings data;

        /// <summary>
        /// Индекс групп и профилей для подписей.
        /// </summary>
        private SessionPlan plan;

        /// <summary>
        /// Итоги за сутки и расчётные периоды.
        /// </summary>
        private TrafficOverview usage;

        /// <summary>
        /// Пакеты и счётчики одной выборки в порядке профилей.
        /// </summary>
        private (TrafficLimit Limit, TrafficSeed Seed)[] packages = [];

        /// <summary>
        /// Параметры последнего запроса для отбрасывания устаревших результатов.
        /// </summary>
        private (SessionPlan Plan, DateTime Date, long Revision) requested;

        /// <summary>
        /// Завершение текущего чтения без ожидания в потоке окна.
        /// </summary>
        internal Task UsageReady { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// Монотонная граница обновления статистики.
        /// </summary>
        private long nextRefresh;

        /// <summary>
        /// Есть ли действующий сетевой снимок.
        /// </summary>
        private bool Running => Client.Running != null;

        /// <summary>
        /// Карточки главной таблицы.
        /// </summary>
        [ObservableProperty] private RouteRow[] rows = [];

        /// <summary>
        /// Остатки пакетов.
        /// </summary>
        [ObservableProperty] private BudgetRow[] budgets = [];

        /// <summary>
        /// Сообщения о проблемах с диском, изменениях и обновлениях каталога.
        /// </summary>
        [ObservableProperty] private ActionItem[] notices = [];

        /// <summary>
        /// Показать приглашение при первом запуске.
        /// </summary>
        [ObservableProperty] private bool welcome;

        /// <summary>
        /// Доступность списка маршрутов.
        /// </summary>
        [ObservableProperty] private bool hasRoutes;

        /// <summary>
        /// Подпись группы при работе в режиме одного сервера.
        /// </summary>
        [ObservableProperty] private string heading;

        /// <summary>
        /// Обновить статические слои только при изменении набора выходов.
        /// </summary>
        /// <param name="force">Изменение состояния вне планового тика.</param>
        /// <param name="active">Туннель готов отображать выходы.</param>
        /// <param name="origin">Подтверждённая страна входа.</param>
        public void Refresh(bool force, bool active, string origin)
        {
            long now = Environment.TickCount64;
            if (!force && now < nextRefresh)
                return;
            nextRefresh = now + (Running ? 1000 : 15000);
            var snapshot = Client.Running ?? Client.Settings;
            var routes = active ? Atlas.Active(snapshot, Client.Decisions.Values, Client.Checks, Client.Capped, origin) : new Globe.Routes();
            if (routes.Origin != paths.Origin || !paths.Exits.SequenceEqual(routes.Exits))
            {
                paths = routes;
                Frame = routes.Exits.Length == 0 ? Idle : Atlas.Project(routes);
            }
            if (snapshot == null)
                return;
            if (data != snapshot)
            {
                data = snapshot;
                plan = Client.Connection.Active ?? new SessionPlan(data);
                var catalog = ServiceCatalog.Read(data.Catalog);
                Welcome = !Running && data.Connections.Count == 0 && data.Groups.Count == 0;
                HasRoutes = !Welcome;
                Heading = data.Single ? "Подключение и исключения" : "Маршруты";
                Rows = plan.Groups.Values.OrderBy(g => g.Id == ExitRoute.Default)
                    .Select(g => new RouteRow(g, g.Id == ExitRoute.Default ? "Без отдельных правил" : RouteText.Items(catalog, g),
                        Client.Sheets.Command(() => Details(g)))).ToArray();
            }
            var notices = new List<ActionItem>();
            if (Client.Pending)
                notices.Add(Client.Sheets.Action("Изменения ещё не действуют", "RefreshCw", Client.Reconnect,
                    "Переподключить с сохранёнными правилами", "Gold"));
            else if (Client.Catalog.Notice(data) is string notice)
                notices.Add(Client.Sheets.Action("Новые правила V2Fly", "Library", Client.ShowCatalog, notice + " Сравнить"));
            if (Client.ArchiveFailed)
                notices.Add(Client.Sheets.Action("Архив недоступен", "TriangleAlert", Client.ShowJournal,
                    "Выходы с остановкой могут быть закрыты. Проверьте диск и переподключитесь.", "Gold"));
            if (!notices.Select(n => (n.Label, n.Detail)).SequenceEqual(Notices.Select(n => (n.Label, n.Detail))))
                Notices = notices.ToArray();
            if (Welcome)
                return;
            DateTime today = DateTime.Today;
            long revision = Client.Archive.Revision;
            bool newPeriod = requested.Plan != plan || requested.Date != today;
            if (newPeriod)
            {
                usage = null;
                packages = [];
                Budgets = [];
            }
            // Изменение маршрута обновляет подписи сразу. Одного чтения на ревизию архива достаточно.
            if (newPeriod || UsageReady.IsCompleted && requested.Revision != revision)
            {
                requested = (plan, today, revision);
                UsageReady = LoadUsage(plan, today);
            }
            UpdateUsage();
        }

        /// <summary>
        /// Получить историю вне диспетчера. Отложенный ответ старой страницы или сеанса отбрасывается.
        /// </summary>
        /// <param name="source">План, по которому рассчитаны действующие лимиты.</param>
        /// <param name="today">Местная дата начала запроса.</param>
        /// <returns>Обновление графиков и подписей доступных выходов.</returns>
        private async Task LoadUsage(SessionPlan source, DateTime today)
        {
            // Первый обзор создаётся до Application.Run, когда контекст WPF ещё не установлен.
            await System.Windows.Threading.Dispatcher.Yield();
            if (Client.Page != this || plan != source || requested.Date != today)
                return;
            var overview = new TrafficOverview(today);
            var limits = source.Settings.Limits.Where(limit => source.FindProfile(limit.Profile) != null).ToArray();
            var totals = await Task.Run(() => Client.Archive.Seed(limits, today, overview));
            if (Client.Page != this || plan != source || requested.Date != today)
                return;
            usage = overview;
            packages = limits.Zip(totals).ToArray();
            if (totals.Any(seed => seed.Unavailable) || overview.Unavailable)
                requested.Revision = -1;
            UpdateUsage();
        }

        /// <summary>
        /// Показать новый сетевой статус сразу, независимо от готовности истории.
        /// </summary>
        private void UpdateUsage()
        {
            if (usage != null)
            {
                var cards = packages.Select(item => Budget(item.Limit, item.Seed, requested.Date)).ToArray();
                if (cards.Length != Budgets.Length || cards.Where((c, i) => c.Amount != Budgets[i].Amount ||
                    c.Message != Budgets[i].Message || c.Period != Budgets[i].Period || c.Name != Budgets[i].Name ||
                    c.Fraction != Budgets[i].Fraction || !c.Days.SequenceEqual(Budgets[i].Days)).Any())
                    Budgets = cards;
            }
            foreach (var row in Rows)
            {
                var total = Client.ArchiveFailed ? null : usage?.Total(row.Group.Id);
                row.Update(DescribeOutput(row.Group), total.HasValue ? TrafficDates.Format(total) : "—");
            }
        }

        /// <summary>
        /// Преобразовать счётчики в карточку, отличая неизвестный расход от нулевого.
        /// </summary>
        /// <param name="limit">Пакет.</param>
        /// <param name="seed">Остаток из архива.</param>
        /// <param name="today">Конец периода.</param>
        /// <returns>Данные мини-графика и действие перехода.</returns>
        private BudgetRow Budget(TrafficLimit limit, TrafficSeed seed, DateTime today)
        {
            var days = usage.Days(limit.Profile);
            bool unknown = seed.Unavailable || Client.ArchiveFailed;
            bool exceeded = !unknown && seed.Used >= limit.Bytes;
            bool closed = Client.Capped.Contains(limit.Profile) || limit.Stop && (unknown || exceeded);
            bool warning = !unknown && seed.Used * 100m >= limit.Bytes * (decimal)limit.Warn;
            bool empty = unknown || days.Count == 0;
            string message = !unknown && !closed && empty ? "Нет данных о расходе" :
                BudgetMessage(limit, seed, closed, unknown, warning);
            string amount = (empty ? "Пакет " : TrafficDates.Format(seed.Used) + " из ") + TrafficDates.Format(limit.Bytes);
            return new BudgetRow(RouteText.ShortProfile(plan.FindProfile(limit.Profile)), amount, message,
                "с " + TrafficDates.Date(seed.Period).ToString("dd.MM"), empty ? 0 : Math.Min(1, (double)seed.Used / limit.Bytes),
                closed || exceeded ? "Rose" : "Gold", unknown ? [] : days, new RelayCommand(() => Traffic(limit, today)));
        }

        /// <summary>
        /// Различить предупреждение, остановку и отсутствие измерений.
        /// </summary>
        /// <param name="limit">Настройки пакета.</param>
        /// <param name="seed">Состояние лимита.</param>
        /// <param name="closed">Профиль приостановлен.</param>
        /// <param name="unknown">Не удалось проверить расход.</param>
        /// <param name="warning">Достигнут порог уведомления.</param>
        /// <returns>Пояснение к шкале.</returns>
        static string BudgetMessage(TrafficLimit limit, TrafficSeed seed, bool closed, bool unknown, bool warning)
        {
            if (unknown)
                return closed ? "Приостановлено · архив недоступен" : "Расход неизвестен";
            if (closed)
                return "Приостановлено · лимит исчерпан";
            if (seed.Used >= limit.Bytes)
                return "Лимит исчерпан · только уведомление";
            string left = "Осталось " + TrafficDates.Format(limit.Bytes - seed.Used);
            return warning ? "Порог " + limit.Warn + "% · " + left : left;
        }

        /// <summary>
        /// Отделить приостановку и отказ от обычной проверки сервера.
        /// </summary>
        /// <param name="group">Действующая группа.</param>
        /// <returns>Данные одной строки на момент обновления.</returns>
        RouteLabel DescribeOutput(RouteGroup group)
        {
            Client.Decisions.TryGetValue(group.Id, out var decision);
            string output = decision?.Selected;
            if (group.Paused)
                return RouteLabel.Problem("Остановлено", "Выберите замену");
            if (Running && output == ExitRoute.Block)
            {
                if (decision.AccountingUnavailable)
                    return RouteLabel.Problem("Остановлено", "Архив недоступен", true);
                if (decision.LimitedProfile != null)
                    return RouteLabel.Problem("Остановлено", "Лимит исчерпан", true);
                return RouteLabel.Problem("Остановлено", decision.Reason);
            }

            var profile = Running ? plan.FindProfile(output) : PlannedProfile(group);
            ExitReading reading = null;
            if (Running && output != null)
                Client.Checks.TryGetValue(output, out reading);
            if (reading?.Available == false)
                return RouteLabel.Problem("Нет ответа", profile?.Name ?? "Проверьте сеть");

            bool direct = Running && output != null ? output == ExitRoute.Direct : group.Target == "direct";
            bool proxy = profile?.Server.IsProxy == true;
            string country = Running ? reading?.Exit?.Country : profile?.Country;
            string title = OutputTitle(group, output, country, direct);
            string detail = OutputDetail(group, profile, direct);
            return new RouteLabel(title, detail,
                RouteText.Accent(direct, proxy), Running && !direct ? country : null, reading?.Milliseconds, proxy);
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
            if (Running && output == null)
                return "Проверка…";
            if (direct)
                return "Напрямую";
            if (country != null)
                return Countries.Name(country) ?? country;
            if (!Running)
                return group.Target == "pool" ? "Автовыбор" : "Отключено";
            return Client.Checks.ContainsKey(output) ? "Страна неизвестна" : "Проверка…";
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
        /// Открыть период того профиля, на который нажали в обзоре.
        /// </summary>
        /// <param name="limit">Ограничение пакета.</param>
        /// <param name="today">Конец периода.</param>
        private void Traffic(TrafficLimit limit, DateTime today)
        {
            Client.Navigate(DesktopPage.Traffic);
            if (Client.Page is TrafficViewModel statistics)
                statistics.ShowPeriod(new TrafficPeriod(limit, today));
        }

        /// <summary>
        /// Открыть диагностику предупреждения либо подробности работающего выхода.
        /// </summary>
        /// <returns>Завершение перехода.</returns>
        [RelayCommand]
        private Task StatusDetails()
        {
            if (Client.StatusWarning)
                Client.ShowIssue();
            else if (Client.HasStatusDetails && Running && plan.Groups.TryGetValue(ExitRoute.Default, out var group))
                return Details(group);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Просмотреть текущий выход и открыть сохранённую версию группы.
        /// </summary>
        /// <param name="group">Группа активного снимка.</param>
        /// <returns>Завершение просмотра.</returns>
        private async Task Details(RouteGroup group)
        {
            var sheet = new SheetViewModel(group.Name, "Открыть настройку");
            sheet.Heading(RouteText.Target(data, group));
            sheet.Note(Rows.First(row => row.Group == group).Detail);
            sheet.Note("Сегодня · " + TrafficDates.Format(Client.ArchiveFailed ? null : usage?.Total(group.Id)));
            if (Running && !Client.Decisions.ContainsKey(group.Id))
                sheet.Note("Ждём подтверждения выхода.");
            else if (Running && Client.Decisions.TryGetValue(group.Id, out var decision))
            {
                string exit = decision.Selected;
                sheet.Heading(plan.Describe(exit));
                if (exit == ExitRoute.Block)
                {
                    sheet.Note(decision.StopReason(data), "Gold");
                    var limit = data.Limits.Find(l => l.Profile == decision.LimitedProfile);
                    sheet.Add(Client.Sheets.Action(limit == null ? "Проверить подключения" : "Расход и лимиты", "Activity", () =>
                    {
                        Client.Sheets.Close(sheet);
                        if (limit == null)
                            Client.Navigate(DesktopPage.Connections);
                        else
                            Traffic(limit, DateTime.Today);
                        return Task.CompletedTask;
                    }));
                }
                else if (Client.Checks.TryGetValue(exit, out var reading))
                    sheet.Note(RouteText.Reading(reading), "Mint");
            }
            sheet.Note(RouteText.Failure(data, group));
            if (Client.Pending)
                sheet.Note("Карточка относится к текущему сеансу. Редактор откроет сохранённые настройки.", "Gold");
            if (await Client.Sheets.Open(sheet))
                await Client.OpenGroup(group.Id);
        }
    }
}
