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
        readonly Action traffic;

        /// <summary>
        /// Переход к добавлению подключения.
        /// </summary>
        readonly Action profiles;

        /// <summary>
        /// Строки групп по постоянным ключам.
        /// </summary>
        readonly Dictionary<string, OverviewCard> routes = new Dictionary<string, OverviewCard>();

        /// <summary>
        /// Строки расхода по идентификаторам профилей.
        /// </summary>
        readonly Dictionary<string, OverviewCard> budgets = new Dictionary<string, OverviewCard>();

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
        public OverviewPage(float scale, Action<string> edit, Action traffic, Action profiles) : base(scale)
        {
            this.edit = edit;
            this.traffic = traffic;
            this.profiles = profiles;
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
            if (data == null)
                return;

            UpdateBudgets(capped);
            foreach (var route in plan.Routes)
                UpdateGroup(route, capped);
        }

        /// <summary>
        /// Обновить суммы всех отображаемых пакетов из одного чтения архива.
        /// </summary>
        /// <param name="capped">Профили, приостановленные по расходу.</param>
        void UpdateBudgets(ISet<string> capped)
        {
            var limits = data.Limits.Where(limit => budgets.ContainsKey(limit.Profile)).ToArray();
            var seeds = TrafficStorage.Archive.Seed(limits, DateTime.Today).ToDictionary(seed => seed.Profile);
            foreach (var limit in limits)
            {
                var seed = seeds[limit.Profile];
                var profile = plan.FindProfile(limit.Profile);
                var used = seed.Unavailable ? (double?)null : (double)seed.Used / limit.Bytes;
                bool closed = capped.Contains(limit.Profile) || limit.Stop && (seed.Unavailable || used >= 1);
                bool warn = used * 100 >= limit.Warn;
                var period = TrafficDates.Date(seed.Period).ToString("dd.MM", CultureInfo.InvariantCulture);
                var caption = (warn ? "Порог " + limit.Warn + "% · с " : "Прокси · с ") + period;
                var detail = seed.Unavailable ? "Откройте «Трафик»" :
                    TrafficDates.Format(seed.Used) + " из " + TrafficDates.Format(limit.Bytes) + " · оценка";
                var color = warn ? Theme.Amber : Theme.Mint;
                budgets[limit.Profile].Set(Glyph.Signal, profile.Name, caption, BudgetState(limit, seed, closed),
                    detail, closed ? Theme.Rose : color, fraction: used);
            }
        }

        /// <summary>
        /// Объяснить остаток без подстановки нулевого расхода при потере архива.
        /// </summary>
        /// <param name="limit">Настройки пакета.</param>
        /// <param name="seed">Расход в текущем расчётном периоде.</param>
        /// <param name="closed">Выход остановлен действующей политикой лимитов.</param>
        /// <returns>Подпись текущего состояния пакета.</returns>
        static string BudgetState(TrafficLimit limit, TrafficSeed seed, bool closed)
        {
            if (closed)
                return "Приостановлено";
            if (seed.Unavailable)
                return "Расход неизвестен";
            if (seed.Used >= limit.Bytes)
                return "Лимит исчерпан";
            return "Осталось " + TrafficDates.Format(limit.Bytes - seed.Used);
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
                if (pending)
                    Note("Здесь показан действующий сеанс. Сохранённые изменения вступят в силу после переподключения.", Theme.Amber);
                if (unreadable)
                    Note("Архив не прочитан или не записан. Выходы с остановкой могут быть закрыты. " +
                        "Проверьте диск и переподключитесь.", Theme.Amber);
                if (data.Connections.Count == 0)
                {
                    Note("Добавьте ссылку на подписку или свой HTTP/HTTPS-прокси. Для одного подключения группы не нужны.", Theme.Soft, 15);
                    Row(Button("Добавить подключение", profiles, Surface.Secondary, Glyph.Plus));
                }
                var limits = data.Limits.Where(limit => plan.FindProfile(limit.Profile) != null).ToArray();
                if (limits.Length != 0)
                {
                    Note("Расход на устройстве", Theme.Text, 16, true);
                    foreach (var limit in limits)
                        budgets.Add(limit.Profile, Append(new OverviewCard(ScaleFactor, traffic), 76, 7));
                }
                Note(data.Single ? "Одно подключение и исключения" : "Маршруты", Theme.Text, 16, true);
                foreach (var group in plan.Groups.Values.OrderBy(item => item.Id == ExitRoute.Default))
                    routes.Add(group.Id, Append(new OverviewCard(ScaleFactor, () => Details(group)), 66, 7));
            }
            finally { ResumeLayout(true); }
        }

        /// <summary>
        /// Показать разрешённый выход, наблюдаемый результат и время последнего измерения.
        /// </summary>
        /// <param name="route">Скомпилированный маршрут вместе с разрешённым резервом.</param>
        /// <param name="capped">Профили, приостановленные по расходу.</param>
        void UpdateGroup(ExitRoute route, ISet<string> capped)
        {
            var group = plan.Groups[route.Id];
            exits.TryGetValue(group.Id, out var output);
            ExitReading reading = null;
            if (output != null)
                checks.TryGetValue(output, out reading);

            bool stopped = output == ExitRoute.Block || group.Paused;
            bool failed = stopped || reading != null && !reading.Available;
            bool limited = stopped && route.Servers.Any(capped.Contains);
            var title = GroupTitle(group, output);
            string country = reading?.Available == true ? reading.Exit?.Country : null;
            if (country != null)
                title += " · " + (Countries.Name(country) ?? country);

            var items = group.Id == ExitRoute.Default ? "Остальные соединения" : RouteText.Items(catalog, group);
            var glyph = failed ? Glyph.Warn : ExitGlyph(group, output);
            routes[group.Id].Set(glyph, group.Name, items, title, GroupDetail(stopped, limited, reading),
                GroupAccent(glyph), country);
        }

        /// <summary>
        /// Отличить сохранённое назначение от подтверждённого выхода сеанса.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <param name="output">Ключ подтверждённого выхода либо отсутствие при первой проверке.</param>
        /// <returns>Заголовок назначения без страны.</returns>
        string GroupTitle(RouteGroup group, string output)
        {
            if (!running)
                return RouteText.Target(data, group);
            if (output == null)
                return "Ожидаем выход";
            return group.Paused ? "Остановлено" : plan.Describe(output);
        }

        /// <summary>
        /// Сформировать вторую строку карточки с причиной остановки или временем измерения.
        /// </summary>
        /// <param name="stopped">Назначение приостановлено.</param>
        /// <param name="limited">Хотя бы один из разрешённых выходов закрыт по лимиту.</param>
        /// <param name="reading">Последняя проверка выхода при наличии.</param>
        /// <returns>Подсказка к состоянию или результат измерения.</returns>
        string GroupDetail(bool stopped, bool limited, ExitReading reading)
        {
            if (!running)
                return "Отключено · Настроить";
            if (limited)
                return unreadable ? "Архив недоступен" : "Лимит · Откройте «Трафик»";
            if (stopped)
                return "Проверьте назначение";
            if (reading == null)
                return "Проверка…";

            string result = reading.Available
                ? (reading.Exit?.Address ?? "IP неизвестен") + "  ·  " + reading.Milliseconds + " мс"
                : "Нет ответа";
            var time = DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("HH:mm:ss");
            return result + "  ·  " + time;
        }

        /// <summary>
        /// Определить вид подключения по фактическому выходу или настройкам до запуска.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <param name="output">Ключ подтверждённого выхода либо отсутствие при первой проверке.</param>
        /// <returns>Значок прямой сети, прокси или VPN.</returns>
        Glyph ExitGlyph(RouteGroup group, string output)
        {
            if (output == ExitRoute.Direct || output == null && group.Target == "direct")
                return Glyph.Globe;
            var profile = plan.FindProfile(output);
            if (profile == null && group.Target == "active")
                profile = data.Active;
            if (profile == null && group.Target == "profile")
                profile = plan.FindProfile(group.Reference);
            return profile?.Server.IsProxy == true ? Glyph.Server : Glyph.Shield;
        }

        /// <summary>
        /// Различить остановку, ожидание подключения и активные направления.
        /// </summary>
        /// <param name="glyph">Значок состояния карточки.</param>
        /// <returns>Цвет индикатора.</returns>
        Color GroupAccent(Glyph glyph)
        {
            if (glyph == Glyph.Warn)
                return Theme.Amber;
            if (!running)
                return Theme.Soft;
            if (glyph == Glyph.Globe)
                return Theme.Mint;
            return glyph == Glyph.Server ? Theme.Amber : Theme.Sky;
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
                    body.Note(group.Name, Theme.Text, 17, true);
                    body.Note(RouteText.Target(data, group), Theme.Soft, 15, true);
                    if (group.Items.Count > 0)
                        body.Note(RouteText.Items(catalog, group));
                    if (running && exits.TryGetValue(group.Id, out var exit))
                    {
                        body.Note(plan.Describe(exit), exit == ExitRoute.Block ? Theme.Amber : Theme.Mint, 16, true);
                        if (checks.TryGetValue(exit, out var reading))
                        {
                            var strip = body.Append(new ConnectionStrip(ScaleFactor), 88);
                            strip.Reset(true);
                            strip.SetExit(reading.Exit);
                            strip.SetLatency(reading.Milliseconds.ToString(CultureInfo.InvariantCulture));
                            body.Note((reading.Available ? "Проверено " : "Выход не ответил ") +
                                DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("G"));
                        }
                        else if (exit == ExitRoute.Block)
                            body.Note("Проверьте доступность серверов, страну и лимит. " +
                                "При восстановлении снова откройте соединение.", Theme.Amber);
                    }
                    body.Note(RouteText.Failure(data, group));
                    if (pending)
                        body.Note("Карточка относится к текущему сеансу. Редактор откроет сохранённые настройки.", Theme.Amber);
                    if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                        edit(group.Id);
                }
            }
            catch (Exception ex) { Prompt.Tell(FindForm(), "Маршрут", Session.SafeMessage(ex), Notice.Caution); }
        }
    }
}
