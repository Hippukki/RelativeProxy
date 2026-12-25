// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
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

            var limits = data.Limits.Where(l => budgets.ContainsKey(l.Profile)).ToArray();
            var seeds = TrafficStorage.Archive.Seed(limits, DateTime.Today).ToDictionary(b => b.Profile);
            foreach (var limit in limits)
            {
                var seed = seeds[limit.Profile];
                var profile = data.Connections.Single(c => c.Id == limit.Profile);
                var used = seed.Unavailable ? (double?)null : (double)seed.Used / limit.Bytes;
                var closed = capped.Contains(limit.Profile) || limit.Stop && (seed.Unavailable || used >= 1);
                var state = closed ? "Приостановлено" : seed.Unavailable ? "Расход неизвестен" :
                    used >= 1 ? "Лимит исчерпан" : "Осталось " + TrafficDates.Format(limit.Bytes - seed.Used);
                bool warn = used * 100 >= limit.Warn;
                budgets[limit.Profile].Set(Glyph.Signal, profile.Name, (warn ? "Порог " + limit.Warn + "% · с " : "Прокси · с ") +
                    TrafficDates.Date(seed.Period).ToString("dd.MM", CultureInfo.InvariantCulture), state,
                    seed.Unavailable ? "Откройте «Трафик»" : TrafficDates.Format(seed.Used) + " из " +
                    TrafficDates.Format(limit.Bytes) + " · оценка", closed ? Theme.Rose : warn ? Theme.Amber : Theme.Mint, fraction: used);
            }
            foreach (var group in plan.Groups.Values)
                UpdateGroup(group, capped);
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
                    Note("Архив не прочитан или не записан. Выходы с остановкой могут быть закрыты. Проверьте диск и переподключитесь.", Theme.Amber);
                if (data.Connections.Count == 0)
                {
                    Note("Добавьте ссылку на подписку или свой HTTP/HTTPS-прокси. Для одного подключения группы не нужны.", Theme.Soft, 15);
                    Row(Button("Добавить подключение", profiles, Surface.Secondary, Glyph.Plus));
                }
                var limits = data.Limits.Where(l => data.Connections.Any(c => c.Id == l.Profile)).ToArray();
                if (limits.Length != 0)
                {
                    Note("Расход на устройстве", Theme.Text, 16, true);
                    foreach (var limit in limits)
                        budgets.Add(limit.Profile, Append(new OverviewCard(ScaleFactor, traffic), 76, 7));
                }
                Note(data.Single ? "Одно подключение и исключения" : "Маршруты", Theme.Text, 16, true);
                foreach (var g in plan.Groups.Values.OrderBy(g => g.Id == ExitRoute.Default))
                    routes.Add(g.Id, Append(new OverviewCard(ScaleFactor, () => Details(g)), 66, 7));
            }
            finally { ResumeLayout(true); }
        }

        /// <summary>
        /// Показать разрешённый выход, наблюдаемый результат и время последнего измерения.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <param name="capped">Профили, приостановленные по расходу.</param>
        void UpdateGroup(RouteGroup group, ISet<string> capped)
        {
            exits.TryGetValue(group.Id, out var output);
            ExitReading reading = null;
            if (output != null)
                checks.TryGetValue(output, out reading);
            var record = data.Connections.Find(c => c.Id == output);
            bool direct = output == ExitRoute.Direct || output == null && group.Target == "direct";
            bool stopped = output == ExitRoute.Block || group.Paused;
            bool failed = stopped || reading != null && !reading.Available;
            string title = !running ? RouteText.Target(data, group) : output == null ? "Ожидаем выход" :
                stopped ? "Остановлено" : direct ? "Напрямую" : plan.Describe(output);
            bool limited = stopped && plan.Routes.Single(r => r.Id == group.Id).Servers.Any(capped.Contains);
            string detail = !running ? "Отключено · Настроить" : stopped ?
                limited ? unreadable ? "Архив недоступен" : "Лимит · Откройте «Трафик»" : "Проверьте назначение" :
                reading == null ? "Проверка…" : (reading.Available ? (reading.Exit?.Address ?? "IP неизвестен") +
                    "  ·  " + reading.Milliseconds + " мс" : "Нет ответа") +
                "  ·  " + DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("HH:mm:ss");
            string country = reading?.Available == true ? reading.Exit?.Country : null;
            var type = record ?? (group.Target == "active" ? data.Active :
                group.Target == "profile" ? data.Connections.Find(c => c.Id == group.Reference) : null);
            bool proxy = !direct && type?.Server.IsProxy == true;
            var accent = failed || limited ? Theme.Amber : !running ? Theme.Soft : direct ? Theme.Mint :
                proxy ? Theme.Amber : Theme.Sky;
            var items = group.Id == ExitRoute.Default ? "Остальные соединения" : RouteText.Items(catalog, group);
            routes[group.Id].Set(failed ? Glyph.Warn : direct ? Glyph.Globe : proxy ? Glyph.Server : Glyph.Shield,
                group.Name, items, title + (country == null ? "" : " · " + (Countries.Name(country) ?? country)),
                detail, accent, country);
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
                            body.Note("Проверьте доступность серверов, страну и лимит. При восстановлении снова откройте соединение.", Theme.Amber);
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
