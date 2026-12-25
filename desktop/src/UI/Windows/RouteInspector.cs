// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Проверка домена и программы по действующей таблице без обращения к сайту.
    /// </summary>
    internal static class RouteInspector
    {
        /// <summary>
        /// Показать прогноз отдельно от последнего подтверждённого ответа.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="sample">Необязательная группа для предварительного заполнения.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="checks">Последние результаты проверок выходов.</param>
        /// <param name="exits">Назначения, уже подтверждённые ядром.</param>
        /// <param name="observed">События с ответами за текущий сеанс.</param>
        /// <returns>Группа, которую пользователь решил изменить, или отсутствие выбора.</returns>
        public static RouteGroup Show(Form owner, ClientSettings data, RouteGroup sample, bool running,
            IReadOnlyDictionary<string, ExitReading> checks, IReadOnlyDictionary<string, string> exits,
            IReadOnlyList<RouteObservation> observed)
        {
            var plan = new SessionPlan(data);
            var catalog = ServiceCatalog.Read(data.Catalog);
            using (var dialog = new EditorWindow("Проверить маршрут", "Изменить правило", 710, 650))
            {
                var page = dialog.Body;
                var first = sample?.Items.FirstOrDefault();
                var start = first?.Kind == "service" ? catalog.Get(first.Name).Domains.FirstOrDefault() :
                    first?.Kind == "domain" ? first.Name : "";
                var host = page.Input("Сайт или адрес доставки", start ?? "", 2048);
                var app = page.Input("Программа Windows · например chrome.exe", first?.Kind == "windows" ? first.Name : "", 255);
                var notes = page.Note("Достаточно одного поля. Введённый сайт не открывается.", Theme.Hint);
                page.Note("Прогноз по правилам", Theme.Text, 17, true);
                var forecast = page.Note("", Theme.Mint, 16, true);
                var explanation = page.Note("");
                var estimate = page.Note("");
                page.Note("Последний ответ в этой сессии", Theme.Text, 17, true);
                var actual = page.Note("Нет данных.");
                page.Note("Собственный DNS, скрытое имя сервера и повторное использование соединения могут мешать распознаванию. Расчёт на файл исключает служебный расход.", Theme.Hint);
                RouteGroup selected = null;
                void Check()
                {
                    dialog.Apply.Enabled = false;
                    forecast.Text = explanation.Text = estimate.Text = "";
                    actual.Text = "Нет подходящих наблюдений.";
                    try
                    {
                        string domain = host.Text.Trim().Length > 0 ? RouteEntry.Domain(host.Text) : null;
                        string process = app.Text.Trim().Length > 0 ? RouteEntry.AppName(app.Text) : null;
                        if (domain == null && process == null)
                            return;
                        var match = plan.Index.Match(process, domain);
                        selected = match.Group;
                        var route = plan.Routes.Single(r => r.Id == selected.Id);
                        exits.TryGetValue(route.Id, out var previous);
                        var choice = plan.Choose(route, running ? checks.ToDictionary(p => p.Key, p => p.Value.Milliseconds) : null,
                            previous, TrafficStorage.Closed(data), DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                            running ? checks.ToDictionary(p => p.Key, p => p.Value.Exit?.Country) : null);
                        var id = choice.Selected;
                        bool poolForecast = !running && selected.Target == "pool" && choice.Alternatives.Length > 0;
                        string output = poolForecast ? RouteText.Target(data, selected) : plan.Describe(id);
                        if (running && checks.TryGetValue(id, out var reading) && reading.Exit?.Country != null)
                            output += " · " + Countries.Name(reading.Exit.Country);
                        forecast.Text = selected.Name + " → " + output;
                        forecast.ForeColor = id == ExitRoute.Block ? Theme.Amber : Theme.Mint;
                        explanation.Text = match.Reason() + " " + choice.Reason + (choice.Alternatives.Length == 0 ? "" :
                            "\nДругие разрешённые выходы · " + string.Join(", ", choice.Alternatives.Select(plan.Describe)));
                        estimate.Text = poolForecast && route.Servers.Select(k => plan.Servers[k].IsProxy).Distinct().Count() > 1 ?
                            "Для файла 1 ГБ расход пакета составит 0 или около 1 ГБ в зависимости от выбранного выхода." :
                            plan.Estimate(id);
                        var seen = observed.LastOrDefault(o => (domain == null || o.Domain == domain) &&
                            (process == null || o.App == process));
                        if (seen != null)
                            actual.Text = DateTimeOffset.FromUnixTimeSeconds(seen.Time).LocalDateTime.ToString("g") + " · " +
                                (data.AllGroups.FirstOrDefault(g => g.Id == seen.Group)?.Name ?? "Прежняя группа") +
                                " → " + plan.Describe(seen.Exit);
                        notes.Text = data.Single && !selected.AlwaysDirect ? "Сейчас работает режим одного подключения." :
                            running ? "Показан прогноз с учётом последней проверки выходов." :
                            "Туннель отключён. Это прогноз после подключения.";
                        dialog.Apply.Enabled = !data.Single || selected.AlwaysDirect;
                    }
                    catch (DisplayError ex) { notes.Text = ex.Message; }
                }
                host.TextChanged += (s, e) => Check();
                app.TextChanged += (s, e) => Check();
                page.Row(page.Button("Обновить прогноз", Check, Surface.Secondary, Glyph.Pulse));
                dialog.AcceptButton = null;
                Check();
                return dialog.ShowDialog(owner) == DialogResult.OK ? selected : null;
            }
        }
    }
}
