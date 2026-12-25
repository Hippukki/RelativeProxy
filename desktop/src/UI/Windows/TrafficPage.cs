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
        /// Признак действующей сессии с прежними ограничениями.
        /// </summary>
        readonly bool running;

        /// <summary>
        /// Выбранный период в списке календарных интервалов.
        /// </summary>
        int range;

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
        /// <param name="running">Признак активной сессии.</param>
        /// <param name="saved">Обновление состояния после записи.</param>
        public TrafficPage(float scale, ClientSettings settings, bool running, Action<ClientSettings> saved) : base(scale)
        {
            data = settings;
            this.running = running;
            this.saved = saved;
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
            return TrafficDates.Format(seed.Used) + " из " + TrafficDates.Format(limit.Bytes) +
                (seed.Used >= limit.Bytes ? limit.Stop ? " · Остановлено" : " · Лимит исчерпан" :
                    " · Осталось " + TrafficDates.Format(limit.Bytes - seed.Used));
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
                var budgets = data.Limits.Where(l => data.Connections.Any(c => c.Id == l.Profile)).ToArray();
                var ranges = new List<string> { "Сегодня", "Последние 7 дней" };
                if (budgets.Length == 0)
                    ranges.Add("Текущий месяц");
                else
                    ranges.AddRange(budgets.Select(l => "Расчётный период · " + data.Connections.Single(c => c.Id == l.Profile).Name));
                range = Math.Min(range, ranges.Count - 1);
                var period = Choice("Период", ranges.ToArray(), range);
                period.SelectionChangeCommitted += (s, e) =>
                {
                    range = period.SelectedIndex;
                    BeginInvoke(new Action(Render));
                };
                var start = range == 0 ? today : range == 1 ? today.AddDays(-6) :
                    TrafficDates.Period(today, budgets.Length == 0 ? 1 : budgets[range - 2].Day);
                var days = TrafficStorage.Archive.Read(start, today);
                var rows = days.SelectMany(d => d.Rows).ToArray();
                AppButton Tab(string key, string name, Glyph glyph)
                {
                    var records = rows.Where(r => r.Direction == key).ToArray();
                    var size = TrafficDates.Format(records.Length == 0 ? (long?)null : records.Sum(r => r.Total));
                    return Button(name + " · " + size, () =>
                    {
                        direction = key;
                        profile = null;
                        Render();
                    }, direction == key ? Surface.ChoiceOn : Surface.Secondary, glyph);
                }
                Row(Tab("proxy", "Прокси", Glyph.Server), Tab("vpn", "VPN", Glyph.Shield), Tab("direct", "Напрямую", Glyph.Globe));
                var keys = rows.Where(r => r.Direction == direction).Select(r => r.Profile).Distinct().ToList();
                if (keys.Count > 1)
                {
                    string Label(string id) => data.Connections.Find(c => c.Id == id)?.Name ?? "Прежний профиль · " + id.Substring(0, Math.Min(6, id.Length));
                    var filter = Choice("Подключение", new[] { "Все подключения" }.Concat(keys.Select(Label)).ToArray(), keys.IndexOf(profile) + 1);
                    filter.SelectionChangeCommitted += (s, e) =>
                    {
                        profile = filter.SelectedIndex <= 0 ? null : keys[filter.SelectedIndex - 1];
                        BeginInvoke(new Action(Render));
                    };
                }
                if (!keys.Contains(profile))
                    profile = null;
                var selected = rows.Where(r => r.Direction == direction && (profile == null || r.Profile == profile)).ToArray();
                Append(new TrafficChart(days, direction, profile,
                    direction == "proxy" ? Theme.Amber : direction == "vpn" ? Theme.Sky : Theme.Mint, ScaleFactor), 152);
                if (selected.Length == 0)
                    Note("Нет данных за выбранный период.");
                else
                {
                    Note("↓ Получено " + TrafficDates.Format(selected.Sum(r => r.Down)) +
                        "     ↑ Отправлено " + TrafficDates.Format(selected.Sum(r => r.Up)), Theme.Text, 15, true);
                    Details("По группам", selected, r => r.Label);
                    Details("По сервисам", selected, r => r.Service);
                    Details("По приложениям", selected, r => r.App);
                }
                Note("Лимиты подключений", Theme.Text, 17, true);
                var seeds = TrafficStorage.Archive.Seed(budgets, today).ToDictionary(b => b.Profile);
                foreach (var c in data.Connections.Where(c => c.Server.IsProxy))
                {
                    var limit = budgets.FirstOrDefault(b => b.Profile == c.Id);
                    Note(c.Name + " · " + (limit == null ? "Лимит не задан" : Summary(limit, seeds[c.Id])), Theme.Soft);
                    Row(Button(limit == null ? "Задать лимит" : "Изменить лимит", () => EditLimit(c, limit)));
                }
                if (!data.Connections.Any(c => c.Server.IsProxy))
                    Note("Добавьте HTTP/HTTPS-профиль, чтобы настроить предупреждение или остановку.");
                foreach (var source in data.Subscriptions)
                    Note(source.Name + "\n" + SubscriptionWindow.Summary(source), Theme.Soft);
                Note("Оценка на этом устройстве. Строки разных разбивок описывают один и тот же объём. Служебные запросы учитываются при наличии данных. Трафик вне туннеля не учтён. Счётчик провайдера может отличаться.", Theme.Hint);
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
        /// Независимо сгруппировать одни и те же строки, не прибавляя суммы к общему объёму.
        /// </summary>
        /// <param name="name">Заголовок разбивки.</param>
        /// <param name="selected">Срез по направлению и профилю.</param>
        /// <param name="key">Правило группировки строк.</param>
        void Details(string name, TrafficRow[] selected, Func<TrafficRow, string> key)
        {
            Note(name, Theme.Text, 15, true);
            var known = selected.Where(r => key(r) != null).ToArray();
            if (known.Length == 0)
            {
                Note("Нет данных для разбивки.", Theme.Hint);
                return;
            }
            var totals = selected.GroupBy(r => key(r) ?? "Без разбивки").OrderByDescending(g => g.Sum(r => r.Total));
            foreach (var group in totals)
                Note(group.Key + "   ·   " + TrafficDates.Format(group.Sum(r => r.Total)) +
                    "    ↓ " + TrafficDates.Format(group.Sum(r => r.Down)) + "    ↑ " + TrafficDates.Format(group.Sum(r => r.Up)));
        }

        /// <summary>
        /// Определить параметры локального пакета и объяснить последствия всем зависимым группам.
        /// </summary>
        /// <param name="c">Профиль для настройки пакета.</param>
        /// <param name="current">Прежнее ограничение профиля при наличии.</param>
        void EditLimit(ConnectionRecord c, TrafficLimit current)
        {
            using (var form = new EditorWindow("Лимит · " + c.Name, "Проверить и сохранить", 658))
            {
                var body = form.Body;
                var number = body.Input("Объём пакета в ГБ · 1 ГБ = 1 000 000 000 байт",
                    ((current?.Bytes ?? 10000000000L) / 1000000000m).ToString(CultureInfo.CurrentCulture), 18);
                var start = body.Input("День начала периода · от 1 до 31", (current?.Day ?? 1).ToString(), 2);
                var percent = body.Input("Предупредить при расходе, %", (current?.Warn ?? 80).ToString(), 3);
                var stop = body.Check("Остановить все передачи профиля при 100%", current?.Stop ?? true);
                var remove = current == null ? null : body.Check("Удалить ограничение, оставить статистику", false);
                var groups = ConnectionActions.Affected(data, new[] { c.Id }).Select(g => g.Name).ToArray();
                if (groups.Length > 0)
                    body.Note("Затронуты группы · " + string.Join(", ", groups));
                body.Note("Остановка происходит при обнаружении порога. Байты в передаче и задержка измерения могут привести к небольшому превышению.", Theme.Amber);
                form.Submit = () =>
                {
                    var next = data.Copy();
                    next.Limits.RemoveAll(l => l.Profile == c.Id);
                    string effect = "Лимит будет снят. История сохранится.";
                    if (remove?.Checked != true)
                    {
                        if (!decimal.TryParse(number.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out var gb) || gb < .000000001m || gb > 1000000m ||
                            !int.TryParse(start.Text, out int day) || day < 1 || day > 31 ||
                            !int.TryParse(percent.Text, out int warning) || warning < 1 || warning > 100)
                            throw new DisplayError("Проверьте размер, день от 1 до 31 и порог от 1 до 100%.");
                        var limit = new TrafficLimit { Profile = c.Id, Bytes = (long)(gb * 1000000000m), Day = day, Warn = warning, Stop = stop.Checked };
                        var seed = TrafficStorage.Archive.Seed(new[] { limit }, DateTime.Today).Single();
                        effect = Summary(limit, seed) + ". " + (limit.Stop ?
                            "При исчерпании остановятся все передачи этого профиля." : "Только предупреждение. Прокси продолжит работу.");
                        next.Limits.Add(limit);
                    }
                    if (running)
                        effect += "\nИзменение лимита вступит в силу после переподключения.";
                    if (!Prompt.Ask(form, "Применить лимит?", effect, "Сохранить"))
                        return false;
                    UserSettings.Save(next);
                    data = next;
                    saved(next);
                    return true;
                };
                if (form.ShowDialog(FindForm()) == DialogResult.OK)
                    Render();
            }
        }
    }
}
