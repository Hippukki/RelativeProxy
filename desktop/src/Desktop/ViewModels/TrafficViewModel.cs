// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy
{
    /// <summary>
    /// Подписанное действие с выделением текущего сегмента.
    /// </summary>
    internal sealed record Segment(string Label, bool Selected, ICommand Select);

    /// <summary>
    /// Общий объём по направлению до применения фильтра профиля.
    /// </summary>
    internal sealed record DirectionCard(string Label, string Total, string Detail, string Tone, bool Selected, ICommand Select);

    /// <summary>
    /// Наблюдаемый расход за день. Отсутствие наблюдений не подменяется нулём.
    /// </summary>
    internal sealed record DayPoint(string Label, long? Total, long Down, long Up);

    /// <summary>
    /// Периоды, профили, ограничения и детализация трафика.
    /// </summary>
    internal sealed partial class TrafficViewModel : ObservableObject
    {
        /// <summary>
        /// Хранилище и активная сессия.
        /// </summary>
        readonly MainViewModel client;

        /// <summary>
        /// Сохранённые лимиты для изменения.
        /// </summary>
        ClientSettings Data => client.Settings;

        /// <summary>
        /// Период и показания всегда соответствуют реально действующим ограничениям.
        /// </summary>
        ClientSettings Applied => client.Running ?? Data;

        /// <summary>
        /// Переход из карточки обзора.
        /// </summary>
        TrafficPeriod opened;

        /// <summary>
        /// Номер вкладки с периодом.
        /// </summary>
        int range = 2;

        /// <summary>
        /// Профиль, определяющий начало периода.
        /// </summary>
        string billing;

        /// <summary>
        /// Способ детализации.
        /// </summary>
        int breakdown;

        /// <summary>
        /// Каждая разбивка сохраняет свой поиск, порядок и страницу до ухода из раздела.
        /// </summary>
        private readonly TrafficTable[] tables =
        [
            new("Группа", "Найти группу"),
            new("Сервис", "Найти сервис"),
            new("Приложение", "Найти приложение")
        ];

        /// <summary>
        /// Направление выбранной карточки.
        /// </summary>
        string direction = "proxy";

        /// <summary>
        /// Фильтр профиля внутри направления.
        /// </summary>
        string profile;

        /// <summary>
        /// Дата последнего обновления для смены суток.
        /// </summary>
        DateTime rendered;

        /// <summary>
        /// Версия локальных счётчиков.
        /// </summary>
        long revision;

        /// <summary>
        /// Следующее разрешённое обновление при работе туннеля.
        /// </summary>
        long nextTick;

        /// <summary>
        /// Номер запроса защищает новый фильтр от запоздавшего ответа по предыдущему периоду.
        /// </summary>
        private long request;

        /// <summary>
        /// Завершение запроса выбранного периода с обновлением привязок.
        /// </summary>
        internal Task Ready { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// Управление интервалом.
        /// </summary>
        [ObservableProperty] private Segment[] periods;

        /// <summary>
        /// Варианты детализации.
        /// </summary>
        [ObservableProperty] private Segment[] breakdowns;

        /// <summary>
        /// Карточки прокси, VPN и прямого выхода.
        /// </summary>
        [ObservableProperty] private DirectionCard[] directions;

        /// <summary>
        /// Необязательный выбор расчётного периода.
        /// </summary>
        [ObservableProperty] private ChoiceField billingChoice;

        /// <summary>
        /// Необязательный фильтр по серверу.
        /// </summary>
        [ObservableProperty] private ChoiceField profileChoice;

        /// <summary>
        /// Суточные значения для интерактивного графика.
        /// </summary>
        [ObservableProperty] private DayPoint[] days = [];

        /// <summary>
        /// Название графика.
        /// </summary>
        [ObservableProperty] private string heading;

        /// <summary>
        /// Цвет гистограммы.
        /// </summary>
        [ObservableProperty] private string tone;

        /// <summary>
        /// Команды редактирования ограничений.
        /// </summary>
        [ObservableProperty] private ActionItem[] limits;

        /// <summary>
        /// Независимые показатели из подписок.
        /// </summary>
        [ObservableProperty] private ActionItem[] sources;

        /// <summary>
        /// Видимая разбивка трафика.
        /// </summary>
        [ObservableProperty] private TrafficTable table;

        /// <summary>
        /// Перенести фокус в поиск по команде окна.
        /// </summary>
        internal event Action FindRequested;

        /// <summary>
        /// Запросить выделение текущего текста поиска без изменения выдачи.
        /// </summary>
        internal void Find() => FindRequested?.Invoke();

        /// <summary>
        /// Открыть последний расчётный период.
        /// </summary>
        /// <param name="owner">Активный клиент.</param>
        public TrafficViewModel(MainViewModel owner)
        {
            client = owner;
            table = tables[0];
        }

        /// <summary>
        /// Обновить данные при переходе через полночь или записи новых байтов.
        /// </summary>
        public void Tick()
        {
            if (!Ready.IsCompleted || client.Sheets.IsOpen || nextTick > Environment.TickCount64)
                return;
            if (rendered != DateTime.Today || revision != client.Archive.Revision)
                Refresh();
        }

        /// <summary>
        /// Перейти к выбранному пакету из обзора.
        /// </summary>
        /// <param name="period">Расчётный период профиля.</param>
        public void ShowPeriod(TrafficPeriod period)
        {
            opened = period;
            range = 2;
            direction = "proxy";
            billing = profile = period.Profile;
            Refresh();
        }

        /// <summary>
        /// Показать расход одного защищённого пакета и состояние границы расчётного месяца.
        /// </summary>
        /// <param name="limit">Параметры локального пакета.</param>
        /// <param name="seed">Текущее состояние расчётного периода.</param>
        /// <returns>Текст расхода и остатка с указанием блокировки при её наличии.</returns>
        public static string Summary(TrafficLimit limit, TrafficSeed seed)
        {
            if (seed.Unavailable)
                return "История недоступна · " + (limit.Stop ? "подключение приостановлено" : "расход неизвестен");
            if (!seed.Recorded && seed.Used == 0)
                return "Пакет " + TrafficDates.Format(limit.Bytes) + " · нет данных о расходе";
            var amount = TrafficDates.Format(seed.Used) + " из " + TrafficDates.Format(limit.Bytes);
            if (seed.Used < limit.Bytes)
                return amount + " · Осталось " + TrafficDates.Format(limit.Bytes - seed.Used);
            return amount + (limit.Stop ? " · Остановлено" : " · Лимит исчерпан");
        }

        /// <summary>
        /// Назвать график без выделения отсутствующего профиля.
        /// </summary>
        /// <param name="key">Сетевое направление.</param>
        /// <returns>Общее название.</returns>
        static string DirectionLabel(string key) => key == "proxy" ? "Прокси" : key == "vpn" ? "VPN" : "Напрямую";

        /// <summary>
        /// Определить название единственного задействованного профиля без его реквизитов.
        /// </summary>
        /// <param name="rows">Отобранные строки истории.</param>
        /// <returns>Название или отсутствие единственного известного сервера.</returns>
        string ProfileLabel(TrafficRow[] rows)
        {
            var ids = rows.Select(row => row.Profile).Distinct().Take(2).ToArray();
            if (ids.Length != 1)
                return null;
            var server = Applied.Connections.Find(item => item.Id == ids[0]);
            return server == null ? null : server.Name + " · " + server.Server.Description;
        }

        /// <summary>
        /// Отличить отложенную правку тарифа от несвязанного изменения настроек.
        /// </summary>
        /// <param name="current">Применённый лимит.</param>
        /// <param name="saved">Сохранённый лимит.</param>
        /// <returns>Лимит добавлен, изменён или снят.</returns>
        static bool LimitChanged(TrafficLimit current, TrafficLimit saved) =>
            current?.Bytes != saved?.Bytes || current?.Day != saved?.Day ||
            current?.Warn != saved?.Warn || current?.Stop != saved?.Stop;

        /// <summary>
        /// Обновить график и итоговые строки по одному чтению архива.
        /// </summary>
        [RelayCommand]
        public void Refresh() => Ready = LoadPeriod(++request);

        /// <summary>
        /// Прочитать защищённые файлы и подготовить данные графика вне потока окна.
        /// </summary>
        /// <param name="id">Номер выбора периода и фильтра.</param>
        /// <returns>Отображение только последнего запроса активной страницы.</returns>
        private async Task LoadPeriod(long id)
        {
            nextTick = Environment.TickCount64 + 3000;
            rendered = DateTime.Today;
            revision = client.Archive.Revision;
            var end = rendered;
            var applied = Applied;
            bool Current() => id == request && client.Page == this && Applied == applied;
            try
            {
                if (opened?.End != rendered)
                    opened = null;
                var names = Applied.Connections.ToDictionary(s => s.Id, s => s.Name);
                var budgets = Applied.Limits.Where(limit => names.ContainsKey(limit.Profile)).ToArray();
                var start = SelectPeriod(rendered, budgets, names);
                // Переход из пакета может сразу уточнить период. Не читать уже заменённый запрос.
                await Task.Yield();
                if (!Current())
                    return;
                var (days, rows, seeds) = await Task.Run(() =>
                {
                    var history = client.Archive.Read(start, end);
                    var usage = client.Archive.Seed(budgets, end).ToDictionary(seed => seed.Profile);
                    return (history, history.SelectMany(day => day.Rows).ToArray(), usage);
                });
                if (!Current())
                    return;
                Directions = [Card(rows, "proxy", "Gold"), Card(rows, "vpn", "Sky"), Card(rows, "direct", "Mint")];
                Tone = Directions.First(item => item.Selected).Tone;
                var matching = rows.Where(row => row.Direction == direction).ToArray();
                SelectProfile(matching, names);
                bool Include(TrafficRow row) => row.Direction == direction && (profile == null || row.Profile == profile);
                var selected = matching.Where(Include).ToArray();
                Heading = ProfileLabel(selected) ?? DirectionLabel(direction);
                var points = days.Select(day =>
                {
                    var all = day.Rows.Where(Include).ToArray();
                    return new DayPoint(TrafficDates.Date(day.Day).ToString("d MMM", CultureInfo.GetCultureInfo("ru-RU")),
                        all.Length == 0 ? null : all.Sum(row => row.Total), all.Sum(row => row.Down), all.Sum(row => row.Up));
                }).ToArray();
                if (Days == null || !Days.SequenceEqual(points))
                    Days = points;
                ShowBudgets(budgets, seeds);
                ShowTotals(selected, points.Sum(day => day.Total) ?? 0);
                Sources = Data.Subscriptions.Select(s => client.Sheets.Action(s.Name, "Layers", () =>
                {
                    var details = new SheetViewModel(s.Name, "Понятно") { IsDialog = true, ShowCancel = false };
                    SubscriptionEditor.AddSummary(details, s);
                    return client.Sheets.Open(details);
                }, "Данные провайдера отдельно от счётчика устройства", "Sky")).ToArray();
            }
            catch (Exception)
            {
                if (!Current())
                    return;
                revision = -1;
                Days = [];
                Directions = [];
                Limits = [];
                Table.Update([], 0, "Не удалось прочитать статистику. Проверьте доступ к локальному хранилищу.");
            }
        }

        /// <summary>
        /// Собрать действие сегмента с немедленным обновлением.
        /// </summary>
        /// <param name="text">Название.</param>
        /// <param name="selected">Текущее значение.</param>
        /// <param name="action">Изменение фильтра.</param>
        /// <returns>Сегмент выбора.</returns>
        private Segment Tab(string text, bool selected, Action action) => new(text, selected,
            new RelayCommand(() => { action(); Refresh(); }));

        /// <summary>
        /// Выбрать календарное начало периода, учитывая короткие месяцы.
        /// </summary>
        /// <param name="today">Сегодня.</param>
        /// <param name="budgets">Действующие пакеты.</param>
        /// <param name="names">Имена подключений.</param>
        /// <returns>Первый день интервала.</returns>
        DateTime SelectPeriod(DateTime today, TrafficLimit[] budgets, IReadOnlyDictionary<string, string> names)
        {
            int position = Math.Max(0, Array.FindIndex(budgets, limit => limit.Profile == billing));
            var selected = budgets.Length == 0 ? null : budgets[position];
            billing = selected?.Profile;
            var start = opened?.Start ?? TrafficDates.Period(today, selected?.Day ?? 1);
            string period = selected == null ? "Месяц" : "Период с " + start.ToString("dd.MM");
            Periods = new[] { "Сегодня", "7 дней", period }.Select((label, i) =>
                Tab(label, range == i, () => { opened = null; range = i; })).ToArray();
            BillingChoice = null;
            if (range == 0)
                return today;
            if (range == 1)
                return today.AddDays(-6);
            if (budgets.Length > 1)
            {
                var choice = new ChoiceField("Расчётный период профиля", budgets.Select(b => names[b.Profile]).ToArray(), position);
                choice.Changed = () =>
                {
                    if (choice != BillingChoice || choice.Index == position)
                        return;
                    opened = null;
                    billing = budgets[choice.Index].Profile;
                    profile = null;
                    Refresh();
                };
                BillingChoice = choice;
            }
            return start;
        }

        /// <summary>
        /// Сводка по всем серверам выбранного типа.
        /// </summary>
        /// <param name="rows">Расход за период.</param>
        /// <param name="key">Направление.</param>
        /// <param name="color">Ключ цвета.</param>
        /// <returns>Карточка переключения.</returns>
        DirectionCard Card(TrafficRow[] rows, string key, string color)
        {
            var matching = rows.Where(row => row.Direction == key).ToArray();
            long? total = matching.Length == 0 ? null : matching.Sum(row => row.Total);
            string label = key == "direct" ? "Обычная сеть" : ProfileLabel(matching) ?? "Все подключения";
            return new(DirectionLabel(key), TrafficDates.Format(total), label, color, direction == key,
                new RelayCommand(() => { direction = key; profile = null; Refresh(); }));
        }

        /// <summary>
        /// Предложить только профили выбранного направления, включая удалённые с историей.
        /// </summary>
        /// <param name="rows">Данные направления.</param>
        /// <param name="names">Доступные профили.</param>
        void SelectProfile(TrafficRow[] rows, IReadOnlyDictionary<string, string> names)
        {
            var keys = rows.Select(row => row.Profile).Distinct().ToList();
            if (profile != null && !keys.Contains(profile) && names.ContainsKey(profile))
                keys.Add(profile);
            if (!keys.Contains(profile))
                profile = null;
            ProfileChoice = null;
            if (keys.Count <= 1)
                return;
            string Label(string id) => names.TryGetValue(id, out var name) ? name :
                "Прежний профиль · " + id[..Math.Min(6, id.Length)];
            var choice = new ChoiceField("Подключение", keys.Select(Label).Prepend("Все подключения").ToArray(), keys.IndexOf(profile) + 1);
            choice.Changed = () =>
            {
                if (ProfileChoice != choice)
                    return;
                profile = choice.Index <= 0 ? null : keys[choice.Index - 1];
                Refresh();
            };
            ProfileChoice = choice;
        }

        /// <summary>
        /// Вывести расшифровку по выбранному измерению.
        /// </summary>
        /// <param name="selected">Уже отфильтрованный трафик.</param>
        /// <param name="periodBytes">Объём всех дней на графике в байтах.</param>
        void ShowTotals(TrafficRow[] selected, long periodBytes)
        {
            Breakdowns = new[] { "По группам", "По сервисам", "По приложениям" }
                .Select((label, i) => Tab(label, breakdown == i, () => breakdown = i)).ToArray();
            string Key(TrafficRow row) => breakdown == 1 ? row.Service : row.App;
            IEnumerable<(string Label, IEnumerable<TrafficRow> Rows)> groups = breakdown == 0
                ? TrafficGroups.Split(selected, Applied.AllGroups)
                : selected.Any(r => Key(r) != null)
                    ? selected.GroupBy(r => Key(r) ?? "Без разбивки").Select(g => (g.Key, g.AsEnumerable()))
                    : [];
            var totals = groups.Select(g => new TrafficTotal(g.Label ?? "", g.Rows.Sum(r => r.Total),
                g.Rows.Sum(r => r.Down), g.Rows.Sum(r => r.Up))).ToArray();
            var current = tables[breakdown];
            current.Update(totals, periodBytes, selected.Length == 0 ? "Нет данных за выбранный период." : "Нет данных для разбивки.");
            Table = current;
        }

        /// <summary>
        /// Сопоставить работающие ограничения с отложенными изменениями.
        /// </summary>
        /// <param name="budgets">Лимиты текущего сеанса.</param>
        /// <param name="seeds">Счётчики и отметки из фонового запроса.</param>
        private void ShowBudgets(TrafficLimit[] budgets, IReadOnlyDictionary<string, TrafficSeed> seeds)
        {
            Limits = Data.Connections.Where(server => server.Server.IsProxy).OrderByDescending(server => server.Id == profile).Select(proxy =>
            {
                var limit = budgets.FirstOrDefault(b => b.Profile == proxy.Id);
                string title = limit == null ? "Задать лимит" : "Лимит · " + TrafficDates.Format(limit.Bytes);
                string detail = limit == null ? "Предупреждение и остановка" : Summary(limit, seeds[proxy.Id]);
                var editable = Data.Limits.Find(item => item.Profile == proxy.Id);
                if (client.Running != null && LimitChanged(limit, editable))
                    detail += " · Изменения после переподключения";
                return client.Sheets.Action(proxy.Name + " · " + title, "ChartNoAxesColumn", () => EditLimit(proxy, editable), detail, "Gold");
            }).ToArray();
        }

        /// <summary>
        /// Предложить изменение лимита конкретного прокси.
        /// </summary>
        /// <param name="connection">Подключение.</param>
        /// <param name="current">Сохранённое ограничение.</param>
        /// <returns>Закрытие редактора.</returns>
        internal async Task EditLimit(ConnectionRecord connection, TrafficLimit current)
        {
            var form = new SheetViewModel("Лимит прокси", "Проверить и сохранить", true);
            form.Heading(connection.Name);
            var summary = form.Note(current == null ? "Лимит пока не задан" : "Загружаем историю…");
            var number = form.Add(new TextField("Объём пакета в ГБ · 1 ГБ = 1 000 000 000 байт",
                ((current?.Bytes ?? 10 * TrafficLimit.BytesPerGigabyte) / (decimal)TrafficLimit.BytesPerGigabyte)
                    .ToString(CultureInfo.CurrentCulture))
            { MaxLength = 18 });
            var start = form.Add(new TextField("День начала периода · от 1 до 31", (current?.Day ?? 1).ToString()) { MaxLength = 2 });
            var percent = form.Add(new TextField("Предупредить при расходе, %", (current?.Warn ?? 80).ToString()) { MaxLength = 3 });
            var stop = form.Add(new ToggleField("Остановить все передачи профиля при 100%", current?.Stop ?? true));
            var remove = current == null ? null : form.Add(new ToggleField("Удалить ограничение, оставить статистику"));
            var groups = ConnectionActions.Affected(Data, [connection.Id]).Select(group => group.Name).ToArray();
            if (groups.Length > 0)
                form.Note("Затронуты группы · " + string.Join(", ", groups));
            form.Note("Остановка действует на весь профиль. Данные в пути и задержка измерения могут дать небольшой перерасход.", "Gold");
            form.Submit = () => SaveLimit(connection.Id, remove?.Value == true ? null :
                TrafficLimit.FromInput(connection.Id, number.Value, start.Value, percent.Value, stop.Value));
            var open = client.Sheets.Open(form);
            if (current != null)
            {
                var seed = await Task.Run(() => client.Archive.Seed([current], DateTime.Today).Single());
                if (!form.Closed)
                    summary.Text = Summary(current, seed);
            }
            await open;
        }

        /// <summary>
        /// Проверить последствия изменения лимита и сохранить только подтверждённый снимок.
        /// </summary>
        /// <param name="profile">Постоянный ключ подключения.</param>
        /// <param name="limit">Новый лимит или отсутствие при удалении.</param>
        /// <returns>Истина при успешном сохранении.</returns>
        async Task<bool> SaveLimit(string profile, TrafficLimit limit)
        {
            var next = Data.Copy();
            next.Limits.RemoveAll(previous => previous.Profile == profile);
            string effect = "Лимит будет снят. История сохранится.";
            if (limit != null)
            {
                var seed = await Task.Run(() => client.Archive.Seed([limit], DateTime.Today).Single());
                effect = Summary(limit, seed) + ". " + (limit.Stop ?
                    "При исчерпании остановятся все передачи этого профиля." : "Только предупреждение. Прокси продолжит работу.");
                next.Limits.Add(limit);
            }
            if (client.Running != null)
                effect += "\nИзменение лимита вступит в силу после переподключения.";
            if (!await client.Sheets.Ask("Применить лимит?", effect, "Сохранить"))
                return false;

            if (client.Running == null)
                opened = null;
            await client.SaveAsync(next);
            return true;
        }
    }
}
