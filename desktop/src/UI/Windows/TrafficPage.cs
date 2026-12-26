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
    /// Сравнение фактических выходов за один и тот же период и настройка локальных пакетов.
    /// </summary>
    internal sealed class TrafficPage : PageColumn
    {
        /// <summary>
        /// Данные редактора, обновляемые только после успешной записи.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// Получатель сохранённых настроек.
        /// </summary>
        readonly Action<ClientSettings> saved;

        /// <summary>
        /// Снимок запущенной сессии с действующими ограничениями.
        /// </summary>
        readonly ClientSettings active;

        /// <summary>
        /// До переподключения данные расчёта принадлежат сеансу. Редактор открывает сохранённый тариф.
        /// </summary>
        ClientSettings Applied => active ?? data;

        /// <summary>
        /// Границы выбранной карточки при переходе из сводки.
        /// </summary>
        TrafficPeriod opened;

        /// <summary>
        /// Выбранный период в списке календарных интервалов.
        /// </summary>
        int range = 2;

        /// <summary>
        /// Ключ профиля, определяющего начало периода.
        /// </summary>
        string billing;

        /// <summary>
        /// Выбранная разбивка одного и того же расхода.
        /// </summary>
        int breakdown;

        /// <summary>
        /// Направление для графика и детализации.
        /// </summary>
        string direction = "proxy";

        /// <summary>
        /// Идентификатор профиля, если задан дополнительный фильтр.
        /// </summary>
        string profile;

        /// <summary>
        /// Открыть сводку без изменения действующих маршрутов.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="settings">Проверенный снимок настроек.</param>
        /// <param name="active">Действующие настройки сеанса либо отсутствие до подключения.</param>
        /// <param name="saved">Обновление состояния после записи.</param>
        public TrafficPage(float scale, ClientSettings settings, ClientSettings active, Action<ClientSettings> saved) : base(scale)
        {
            data = settings;
            this.active = active;
            this.saved = saved;
            Render();
        }

        /// <summary>
        /// Открыть период конкретного пакета без изменения лимита или активного сервера.
        /// </summary>
        /// <param name="period">Профиль и границы текущего пакета на сводке.</param>
        public void ShowPeriod(TrafficPeriod period)
        {
            opened = period;
            range = 2;
            direction = "proxy";
            billing = profile = period.Profile;
            Render();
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
        /// Обновить список, суммы и график при изменении выбора.
        /// </summary>
        void Render()
        {
            SuspendLayout();
            try
            {
                ClearPage();
                var today = DateTime.Today;
                if (opened != null && opened.End != today)
                    opened = null;
                var names = Applied.Connections.ToDictionary(server => server.Id, server => server.Name);
                var budgets = Applied.Limits.Where(limit => names.ContainsKey(limit.Profile)).ToArray();
                var start = SelectPeriod(today, budgets, names);
                var days = TrafficStorage.Archive.Read(start, opened?.End ?? today);
                var rows = days.SelectMany(day => day.Rows).ToArray();

                Row(DirectionTab(rows, "proxy", "Прокси", Theme.Amber),
                    DirectionTab(rows, "vpn", "VPN", Theme.Sky),
                    DirectionTab(rows, "direct", "Напрямую", Theme.Mint));
                var matching = rows.Where(row => row.Direction == direction).ToArray();
                SelectProfile(matching, names);
                var color = direction == "proxy" ? Theme.Amber : direction == "vpn" ? Theme.Sky : Theme.Mint;
                var selected = profile == null ? matching : matching.Where(row => row.Profile == profile).ToArray();
                var label = ProfileLabel(selected) ?? DirectionLabel(direction);
                Append(new TrafficChart(days, direction, profile, label, color, ScaleFactor), days.Length == 1 ? 122 : 283, 15);
                ShowBudgets(today, budgets);
                ShowTotals(selected);
                foreach (var source in data.Subscriptions)
                    Note(source.Name + "\n" + SubscriptionWindow.Summary(source), Theme.Soft);
                Note("Оценка на этом устройстве. " +
                    "Строки разных разбивок описывают один и тот же объём. " +
                    "Служебные запросы учитываются при наличии данных. " +
                    "Трафик вне туннеля не учтён. Счётчик провайдера может отличаться.", Theme.Hint, 13);
            }
            catch (Exception)
            {
                Note("Не удалось прочитать статистику. Проверьте доступ к локальному хранилищу.", Theme.Amber);
            }
            finally
            {
                Row(Button("Обновить", Render, Surface.Secondary, Glyph.Pulse));
                ResumeLayout(true);
            }
        }

        /// <summary>
        /// Связать короткий переключатель с календарными датами и отдельными периодами пакетов.
        /// </summary>
        /// <param name="today">Текущая местная дата.</param>
        /// <param name="budgets">Доступные пакеты.</param>
        /// <param name="names">Имена серверов.</param>
        /// <returns>Первый день интервала.</returns>
        DateTime SelectPeriod(DateTime today, TrafficLimit[] budgets, IReadOnlyDictionary<string, string> names)
        {
            int position = Math.Max(0, Array.FindIndex(budgets, limit => limit.Profile == billing));
            var selected = budgets.Length == 0 ? null : budgets[position];
            billing = selected?.Profile;
            var start = opened?.Start ?? TrafficDates.Period(today, selected?.Day ?? 1);
            string period = selected == null ? "Месяц" : "Период с " + start.ToString("dd.MM");
            Segments(new[] { "Сегодня", "7 дней", period }, range, index =>
            {
                opened = null;
                range = index;
                Render();
            });
            if (range == 0)
                return today;
            if (range == 1)
                return today.AddDays(-6);
            if (budgets.Length > 1)
            {
                var profileNames = budgets.Select(limit => names[limit.Profile]).ToArray();
                var picker = Choice("Расчётный период профиля", profileNames, position);
                picker.SelectionChangeCommitted += (sender, args) =>
                {
                    opened = null;
                    billing = budgets[picker.SelectedIndex].Profile;
                    profile = null;
                    BeginInvoke(new Action(Render));
                };
            }
            return start;
        }

        /// <summary>
        /// Собрать общую сумму направления до фильтрации по серверу.
        /// </summary>
        /// <param name="rows">Строки интервала.</param>
        /// <param name="key">Направление в истории.</param>
        /// <param name="name">Подпись направления.</param>
        /// <param name="accent">Цвет графика.</param>
        /// <returns>Интерактивная карточка направления.</returns>
        MetricCard DirectionTab(TrafficRow[] rows, string key, string name, Color accent)
        {
            var matching = rows.Where(row => row.Direction == key).ToArray();
            long? total = matching.Length == 0 ? (long?)null : matching.Sum(row => row.Total);
            string label = key == "direct" ? "Обычная сеть" : ProfileLabel(matching) ?? "Все подключения";
            return new MetricCard(ScaleFactor, name, TrafficDates.Format(total), label, accent, direction == key, () =>
            {
                direction = key;
                profile = null;
                Render();
            });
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
        /// Сохранить выбор профиля при смене периода только при наличии соответствующих записей.
        /// </summary>
        /// <param name="rows">Данные выбранного направления.</param>
        /// <param name="names">Названия профилей по постоянным ключам.</param>
        void SelectProfile(TrafficRow[] rows, IReadOnlyDictionary<string, string> names)
        {
            var keys = rows.Select(row => row.Profile).Distinct().ToList();
            if (profile != null && !keys.Contains(profile) && names.ContainsKey(profile))
                keys.Add(profile);
            if (!keys.Contains(profile))
                profile = null;
            if (keys.Count <= 1)
                return;

            string Label(string id) => names.TryGetValue(id, out var name) ? name :
                "Прежний профиль · " + id.Substring(0, Math.Min(6, id.Length));
            var choices = new[] { "Все подключения" }.Concat(keys.Select(Label)).ToArray();
            var filter = Choice("Подключение", choices, keys.IndexOf(profile) + 1);
            filter.SelectionChangeCommitted += (sender, args) =>
            {
                profile = filter.SelectedIndex <= 0 ? null : keys[filter.SelectedIndex - 1];
                BeginInvoke(new Action(Render));
            };
        }

        /// <summary>
        /// Разбить расход на категории с явным обозначением отсутствующих измерений.
        /// </summary>
        /// <param name="selected">Записи с учётом всех фильтров.</param>
        void ShowTotals(TrafficRow[] selected)
        {
            if (selected.Length == 0)
            {
                Note("Нет данных за выбранный период.");
                return;
            }
            var labels = new[] { "По группам", "По сервисам", "По приложениям" };
            Segments(labels, breakdown, index =>
            {
                breakdown = index;
                Render();
            });
            if (breakdown == 0)
                ShowBreakdown(TrafficGroups.Split(selected, Applied.AllGroups));
            else
                Details(selected, row => breakdown == 1 ? row.Service : row.App);
        }

        /// <summary>
        /// Вывести текущие лимиты независимо от периода графика и выбранного направления.
        /// </summary>
        /// <param name="today">Местная дата конца периода.</param>
        /// <param name="budgets">Настроенные лимиты существующих подключений.</param>
        void ShowBudgets(DateTime today, TrafficLimit[] budgets)
        {
            var seeds = TrafficStorage.Archive.Seed(budgets, today).ToDictionary(seed => seed.Profile);
            var limits = budgets.ToDictionary(limit => limit.Profile);
            var proxies = data.Connections.Where(server => server.Server.IsProxy)
                .OrderByDescending(server => server.Id == profile).ToArray();
            foreach (var proxy in proxies)
            {
                limits.TryGetValue(proxy.Id, out var limit);
                string title = limit == null ? "Задать лимит" : "Лимит · " + TrafficDates.Format(limit.Bytes);
                string description = limit == null ? "Предупреждение и остановка" : Summary(limit, seeds[proxy.Id]);
                var editable = data.Limits.Find(item => item.Profile == proxy.Id);
                if (active != null && LimitChanged(limit, editable))
                    description += " · Изменения после переподключения";
                Entry(proxy.Name + "  ·  " + title, description, Glyph.Chart, Theme.Amber, () => EditLimit(proxy, editable));
            }
            if (proxies.Length == 0)
                Note("Добавьте HTTP/HTTPS-профиль, чтобы настроить предупреждение или остановку.");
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
        /// Независимо сгруппировать одни и те же строки, не прибавляя суммы к общему объёму.
        /// </summary>
        /// <param name="selected">Срез по направлению и профилю.</param>
        /// <param name="key">Правило группировки строк.</param>
        void Details(TrafficRow[] selected, Func<TrafficRow, string> key)
        {
            var known = selected.Where(row => key(row) != null).ToArray();
            if (known.Length == 0)
            {
                Note("Нет данных для разбивки.", Theme.Hint);
                return;
            }
            var totals = selected.GroupBy(row => key(row) ?? "Без разбивки");
            ShowBreakdown(totals.Select(group => (group.Key, group.AsEnumerable())));
        }

        /// <summary>
        /// Вывести уже разделённые группы без повторной группировки по подписи.
        /// </summary>
        /// <param name="totals">Подписи и относящиеся к ним строки.</param>
        void ShowBreakdown(IEnumerable<(string Label, IEnumerable<TrafficRow> Rows)> totals)
        {
            foreach (var group in totals.OrderByDescending(item => item.Rows.Sum(row => row.Total)))
            {
                string amount = TrafficDates.Format(group.Rows.Sum(row => row.Total));
                string down = TrafficDates.Format(group.Rows.Sum(row => row.Down));
                string up = TrafficDates.Format(group.Rows.Sum(row => row.Up));
                Note(group.Label + "   ·   " + amount + "    ↓ " + down + "    ↑ " + up);
            }
        }

        /// <summary>
        /// Определить параметры локального пакета и объяснить последствия всем зависимым группам.
        /// </summary>
        /// <param name="connection">Профиль для настройки пакета.</param>
        /// <param name="current">Прежнее ограничение профиля при наличии.</param>
        void EditLimit(ConnectionRecord connection, TrafficLimit current)
        {
            using (var form = new EditorWindow("Лимит прокси", "Проверить и сохранить", 722, 538))
            {
                var body = form.Body;
                string detail = current == null ? "Лимит пока не задан" :
                    Summary(current, TrafficStorage.Archive.Seed(new[] { current }, DateTime.Today).Single());
                body.Info(connection.Name, detail, Theme.Sky, Glyph.Server);
                var number = body.Input("Объём пакета в ГБ · 1 ГБ = 1 000 000 000 байт",
                    ((current?.Bytes ?? 10 * TrafficLimit.BytesPerGigabyte) / (decimal)TrafficLimit.BytesPerGigabyte)
                        .ToString(CultureInfo.CurrentCulture), 18);
                var start = body.Input("День начала периода · от 1 до 31", (current?.Day ?? 1).ToString(), 2);
                var percent = body.Input("Предупредить при расходе, %", (current?.Warn ?? 80).ToString(), 3);
                var stop = body.Check("Остановить все передачи профиля при 100%", current?.Stop ?? true);
                var remove = current == null ? null : body.Check("Удалить ограничение, оставить статистику", false);
                var groups = ConnectionActions.Affected(data, new[] { connection.Id }).Select(group => group.Name).ToArray();
                if (groups.Length > 0)
                    body.Note("Затронуты группы · " + string.Join(", ", groups));
                body.Info("", "Остановка действует на весь профиль. Данные в пути и задержка измерения могут дать небольшой перерасход.",
                    Theme.Amber, Glyph.Warn);
                form.Submit = () =>
                {
                    var limit = remove?.Checked == true ? null :
                        TrafficLimit.FromInput(connection.Id, number.Text, start.Text, percent.Text, stop.Checked);
                    return SaveLimit(form, connection.Id, limit);
                };
                if (form.ShowDialog(FindForm()) == DialogResult.OK)
                    Render();
            }
        }

        /// <summary>
        /// Проверить последствия изменения лимита и сохранить только подтверждённый снимок.
        /// </summary>
        /// <param name="form">Владелец диалога подтверждения.</param>
        /// <param name="profile">Постоянный ключ подключения.</param>
        /// <param name="limit">Новый лимит или отсутствие при удалении.</param>
        /// <returns>Истина при успешном сохранении.</returns>
        bool SaveLimit(Form form, string profile, TrafficLimit limit)
        {
            var next = data.Copy();
            next.Limits.RemoveAll(previous => previous.Profile == profile);
            string effect = "Лимит будет снят. История сохранится.";
            if (limit != null)
            {
                var seed = TrafficStorage.Archive.Seed(new[] { limit }, DateTime.Today).Single();
                effect = Summary(limit, seed) + ". " + (limit.Stop ?
                    "При исчерпании остановятся все передачи этого профиля." : "Только предупреждение. Прокси продолжит работу.");
                next.Limits.Add(limit);
            }
            if (active != null)
                effect += "\nИзменение лимита вступит в силу после переподключения.";
            if (!Prompt.Ask(form, "Применить лимит?", effect, "Сохранить"))
                return false;

            UserSettings.Save(next);
            if (active == null)
                opened = null;
            data = next;
            saved(next);
            return true;
        }
    }
}
