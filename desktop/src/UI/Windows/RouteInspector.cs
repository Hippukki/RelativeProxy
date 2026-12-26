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
    internal sealed class RouteInspector : EditorWindow
    {
        /// <summary>
        /// Снимок активных правил и доступных серверов.
        /// </summary>
        readonly SessionPlan plan;

        /// <summary>
        /// Отдельные правила для справочного прогноза после переподключения.
        /// </summary>
        readonly SessionPlan nextPlan;

        /// <summary>
        /// Вывод отложенных изменений не заменяет состояние работающего сеанса.
        /// </summary>
        readonly InfoCard preview;

        /// <summary>
        /// Признак действующего сеанса с измерениями.
        /// </summary>
        readonly bool running;

        /// <summary>
        /// Последние проверки выхода по постоянному ключу.
        /// </summary>
        readonly IReadOnlyDictionary<string, ExitReading> checks;

        /// <summary>
        /// Подтверждённые ядром назначения групп.
        /// </summary>
        readonly IReadOnlyDictionary<string, RouteDecision> decisions;

        /// <summary>
        /// Недавние ответы до завершения текущего сеанса.
        /// </summary>
        readonly IReadOnlyList<RouteObservation> observed;

        /// <summary>
        /// Домен или адрес доставки для поиска по правилам.
        /// </summary>
        readonly TextBox host;

        /// <summary>
        /// Необязательное имя процесса для проверки исключений.
        /// </summary>
        readonly TextBox application;

        /// <summary>
        /// Пояснение режима или ошибки ввода.
        /// </summary>
        readonly Label notes;

        /// <summary>
        /// Выбранный выход, причина его выбора и разрешённые замены.
        /// </summary>
        readonly InfoCard forecast;

        /// <summary>
        /// Расход пакета на условный файл.
        /// </summary>
        readonly InfoCard estimate;

        /// <summary>
        /// Последний ответ для той же пары сайта и программы.
        /// </summary>
        readonly Label actual;

        /// <summary>
        /// Группа последнего успешного прогноза для перехода к её редактированию.
        /// </summary>
        internal RouteGroup Selected { get; private set; }

        /// <summary>
        /// Связать ввод с прогнозом и независимым поиском последнего фактического ответа.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="sample">Необязательная группа для предварительного заполнения.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="checks">Последние результаты проверок выходов.</param>
        /// <param name="decisions">Назначения, уже подтверждённые ядром.</param>
        /// <param name="observed">События с ответами за текущий сеанс.</param>
        /// <param name="deferred">Сохранённые изменения, ожидающие следующего подключения.</param>
        internal RouteInspector(ClientSettings data, RouteGroup sample, bool running,
            IReadOnlyDictionary<string, ExitReading> checks, IReadOnlyDictionary<string, RouteDecision> decisions,
            IReadOnlyList<RouteObservation> observed, ClientSettings deferred = null)
            : base("Проверить маршрут", "Изменить правило", 762, 624)
        {
            plan = new SessionPlan(data);
            this.running = running;
            this.checks = checks;
            this.decisions = decisions;
            if (running && deferred != null)
                nextPlan = new SessionPlan(deferred);
            this.observed = observed;
            var first = sample?.Items.FirstOrDefault();
            host = Body.Input("Сайт или адрес доставки", InitialDomain(first), 2048);
            AddExamples(data);
            application = Body.Input("Программа Windows · необязательно", first?.Kind == "windows" ? first.Name : "", 255);
            notes = Body.Note("Достаточно одного поля. Введённый сайт не открывается.", Theme.Soft, 13);
            forecast = Body.Info("", "", Theme.Mint, Glyph.Routes);
            estimate = Body.Info("", "", Theme.Sky, Glyph.Chart);
            if (nextPlan != null)
                preview = Body.Info("", "", Theme.Sky, Glyph.Routes);
            Body.Section("Последний ответ в сеансе", Body.Button("Обновить", Check, Surface.Link, Glyph.Pulse), 16);
            actual = Body.Note("Нет данных.", Theme.Soft, 13);
            Body.Note("Сайт не открывается. Оценка не учитывает служебный расход. Собственный DNS, скрытое имя сервера " +
                "или повторное использование соединения могут мешать распознаванию.", Theme.Hint, 13);

            host.TextChanged += (sender, args) => Check();
            application.TextChanged += (sender, args) => Check();
            AcceptButton = null;
            Check();
        }

        /// <summary>
        /// Предложить примеры из текущего каталога без обращения к сети.
        /// </summary>
        /// <param name="data">Снимок пользователя с выбранной версией каталога.</param>
        void AddExamples(ClientSettings data)
        {
            var examples = ServiceCatalog.Read(data.Catalog).Services.Where(service => service.Domains.Any()).Take(4);
            var buttons = examples.Select(service => Body.Button(service.Name, () =>
            {
                application.Clear();
                host.Text = service.Domains.First();
                host.Focus();
                host.SelectAll();
            }, Surface.Secondary)).ToArray();
            if (buttons.Length > 0)
                Body.Row(buttons);
        }

        /// <summary>
        /// Обновить открытую проверку после подтверждения или отзыва назначения выбранной группы.
        /// </summary>
        /// <param name="group">Ключ группы либо отсутствие при аварийной остановке всего сеанса.</param>
        public void RefreshDecision(string group = null)
        {
            if (running && Selected != null && (group == null || Selected.Id == group))
                Check();
        }

        /// <summary>
        /// Предложить первый домен выбранного правила или сервиса.
        /// </summary>
        /// <param name="first">Первое условие группы, если задано.</param>
        /// <returns>Домен или пустая строка при открытии без примера.</returns>
        string InitialDomain(RouteMember first)
        {
            if (first?.Kind == "domain")
                return first.Name;
            if (first?.Kind != "service")
                return "";
            var catalog = ServiceCatalog.Read((nextPlan ?? plan).Settings.Catalog);
            return catalog.Services.FirstOrDefault(service => service.Id == first.Name)?.Domains.FirstOrDefault() ?? "";
        }

        /// <summary>
        /// Сбросить прежний прогноз при каждом изменении ввода, в том числе при очистке и ошибке.
        /// </summary>
        void Check()
        {
            Selected = null;
            Apply.Enabled = false;
            forecast.Visible = estimate.Visible = false;
            if (preview != null)
                preview.Visible = false;
            notes.ForeColor = Theme.Soft;
            actual.Text = "Нет подходящих наблюдений.";
            notes.Text = "Достаточно одного поля. Введённый сайт не открывается.";
            try
            {
                string domain = string.IsNullOrWhiteSpace(host.Text) ? null : RouteEntry.Domain(host.Text);
                string process = string.IsNullOrWhiteSpace(application.Text) ? null : RouteEntry.AppName(application.Text);
                if (domain == null && process == null)
                    return;
                var match = plan.Index.Match(process, domain);
                ShowForecast(match);
                ShowPreview(domain, process);
                ShowObservation(domain, process);
                Selected = match.Group;
                Apply.Enabled = !plan.Settings.Single || Selected.AlwaysDirect;
                notes.Text = ModeHint();
            }
            catch (DisplayError error)
            {
                notes.ForeColor = Theme.Amber;
                notes.Text = error.Message;
            }
        }

        /// <summary>
        /// Уточнить, какие данные использовались для расчёта.
        /// </summary>
        /// <returns>Пояснение действий в текущем режиме.</returns>
        string ModeHint()
        {
            if (plan.Settings.Single && !Selected.AlwaysDirect)
                return "Сейчас работает режим одного подключения.";
            return running ? "Показано решение текущего сеанса для новых соединений." :
                "Туннель отключён. Это прогноз после подключения.";
        }

        /// <summary>
        /// Повторный выбор допустим только для ещё не запущенного плана. Остановка не заменяет последний рабочий выход.
        /// </summary>
        /// <param name="route">Маршрут действующей группы.</param>
        /// <returns>Подтверждённое решение, ожидание проверки либо автономный прогноз.</returns>
        RouteDecision Predict(ExitRoute route)
        {
            if (!running)
                return Forecast(plan, route);
            if (decisions.TryGetValue(route.Id, out var decision))
                return decision;
            return new RouteDecision(ExitRoute.Block, "Ждём подтверждения выхода.", pending: true);
        }

        /// <summary>
        /// Рассчитать прогноз без измерений и состояния другого сеанса.
        /// </summary>
        /// <param name="snapshot">Неактивная конфигурация.</param>
        /// <param name="route">Маршрут выбранного правила.</param>
        /// <returns>Разрешённый выход или запрет.</returns>
        static RouteDecision Forecast(SessionPlan snapshot, ExitRoute route) =>
            snapshot.Choose(route, null, null, TrafficStorage.Closed(snapshot.Settings), DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        /// <summary>
        /// Сопоставить тот же ввод с отложенными настройками независимо от действующей группы.
        /// </summary>
        /// <param name="domain">Нормализованный домен или отсутствие.</param>
        /// <param name="process">Имя приложения или отсутствие.</param>
        void ShowPreview(string domain, string process)
        {
            if (nextPlan == null)
                return;
            var group = nextPlan.Index.Match(process, domain).Group;
            var route = nextPlan.Routes.Single(item => item.Id == group.Id);
            var choice = Forecast(nextPlan, route);
            bool pool = group.Target == "pool" && choice.Alternatives.Length > 0;
            string target = pool ? RouteText.Target(nextPlan.Settings, group) : nextPlan.Describe(choice.Selected);
            string note = pool ? choice.Reason : nextPlan.Estimate(choice.Selected);
            preview.Set(target, group.Name + " · " + note, Theme.Sky, Glyph.Routes, "ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ");
            preview.Visible = true;
        }

        /// <summary>
        /// Объяснить разрешённое направление и возможный расход при автоматическом выборе.
        /// </summary>
        /// <param name="match">Совпавшее условие и его источник.</param>
        void ShowForecast(RuleMatch match)
        {
            var group = match.Group;
            var route = plan.Routes.Single(item => item.Id == group.Id);
            var choice = Predict(route);
            string heading = (running ? "СЕЙЧАС" : "ПРОГНОЗ") + "  /  " + group.Name;
            if (choice.Pending)
            {
                forecast.Set("Проверка…", choice.Reason, Theme.Sky, Glyph.Routes, heading);
                forecast.Visible = true;
                return;
            }
            var id = choice.Selected;
            bool poolForecast = !running && group.Target == "pool" && choice.Alternatives.Length > 0;
            string output = poolForecast ? RouteText.Target(plan.Settings, group) : plan.Describe(id);
            string code = null;
            var server = plan.FindProfile(id);
            var reason = id == ExitRoute.Block ? RouteText.StopReason(plan.Settings, choice) : choice.Reason;
            string explanation = match.Reason() + " " + reason;
            if (running && server != null && checks.TryGetValue(id, out var reading) && reading.Available && reading.Exit?.Country != null)
            {
                code = reading.Exit.Country;
                output = (server.Server.IsProxy ? "Прокси" : "VPN") + " · " + (Countries.Name(code) ?? code);
                explanation = server.Name + " · " + server.Server.Description + "\n" + explanation;
            }
            if (choice.Alternatives.Length > 0)
                explanation += "\nДругие выходы · " + string.Join(", ", choice.Alternatives.Select(plan.Describe));
            var color = id == ExitRoute.Block ? Theme.Amber : Theme.Mint;
            forecast.Set(output, explanation, color, Glyph.Routes, heading, code);
            bool mixed = poolForecast && route.Servers.Select(key => plan.Servers[key].IsProxy).Distinct().Count() > 1;
            string cost = mixed ? "Из пакета уйдёт 0 или около 1 ГБ в зависимости от выбранного выхода." : plan.Estimate(id);
            estimate.Set("", cost, mixed || server?.Server.IsProxy == true ? Theme.Amber : color, Glyph.Chart);
            // WinForms создаёт дескрипторы по мере показа. Сохраняем порядок даже при пустом вводе на старте.
            forecast.Visible = true;
            estimate.Visible = true;
        }

        /// <summary>
        /// Показать только ответ, совпадающий со всеми введёнными условиями.
        /// </summary>
        /// <param name="domain">Уточнённое имя сайта либо отсутствие.</param>
        /// <param name="process">Имя программы либо отсутствие.</param>
        void ShowObservation(string domain, string process)
        {
            var seen = observed.LastOrDefault(item => (domain == null || item.Domain == domain) &&
                (process == null || item.App == process));
            if (seen == null)
                return;
            var group = plan.Settings.AllGroups.FirstOrDefault(item => item.Id == seen.Group);
            var time = DateTimeOffset.FromUnixTimeSeconds(seen.Time).LocalDateTime.ToString("g");
            actual.Text = time + " · " + (group?.Name ?? "Прежняя группа") + " → " + plan.Describe(seen.Exit);
        }
    }
}
