// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Сравнивает реальный выбор ядра, расчёт без сети и последнее наблюдение.
    /// </summary>
    internal sealed class RouteInspector(MainViewModel client, IReadOnlyList<RouteObservation> observed)
    {
        /// <summary>
        /// План сеанса или текущей конфигурации.
        /// </summary>
        readonly SessionPlan plan = client.Connection.Active ?? new SessionPlan(client.Settings);

        /// <summary>
        /// Прогноз после переподключения.
        /// </summary>
        readonly SessionPlan nextPlan = client.Pending ? new SessionPlan(client.Settings) : null;

        /// <summary>
        /// Есть ли реальные решения от ядра.
        /// </summary>
        readonly bool running = client.Running != null;

        /// <summary>
        /// Последний расчёт запретов для прогноза. У действующего выхода своё решение ядра.
        /// </summary>
        private (HashSet<string> Closed, HashSet<string> Unavailable) limits;

        /// <summary>
        /// День и ревизия последнего запроса истории.
        /// </summary>
        private (DateTime Date, long Revision) requested;

        /// <summary>
        /// Завершение текущего чтения без блокировки полей ввода.
        /// </summary>
        internal Task Ready { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// Содержимое боковой панели.
        /// </summary>
        readonly SheetViewModel sheet = new("Проверить маршрут", "Изменить правило", true);

        /// <summary>
        /// Адрес для локального расчёта.
        /// </summary>
        readonly TextField host = new("Сайт или адрес доставки") { MaxLength = 2048 };

        /// <summary>
        /// Программа для локального расчёта.
        /// </summary>
        readonly TextField application = new("Программа Windows · необязательно") { MaxLength = 255 };

        /// <summary>
        /// Описание режима или ошибка ввода.
        /// </summary>
        readonly NoteItem notes = new("");

        /// <summary>
        /// Направление и основание выбора.
        /// </summary>
        readonly DestinationCard forecast = new();

        /// <summary>
        /// Стоимость передачи.
        /// </summary>
        readonly NoteItem estimate = new("");

        /// <summary>
        /// Изменения после перезапуска туннеля.
        /// </summary>
        readonly DestinationCard preview = client.Pending ? new DestinationCard() : null;

        /// <summary>
        /// Последний наблюдавшийся ответ.
        /// </summary>
        readonly NoteItem actual = new("");

        /// <summary>
        /// Правило для перехода к редактированию.
        /// </summary>
        internal RouteGroup Selected { get; private set; }

        /// <summary>
        /// Показать проверку без открытия введённого адреса.
        /// </summary>
        /// <param name="sample">Правило для начального примера.</param>
        /// <returns>Ключ группы при переходе к редактированию.</returns>
        /// <param name="chromeSite">Имя хоста из панели Chrome без пути и параметров.</param>
        public async Task<string> Show(RouteGroup sample, string chromeSite = null)
        {
            var first = sample?.Items.FirstOrDefault();
            host.Value = chromeSite ?? InitialDomain(first);
            application.Value = chromeSite != null ? "chrome.exe" : first?.Kind == "windows" ? first.Name : "";
            sheet.Add(host);
            var examples = ServiceCatalog.Read(plan.Settings.Catalog).Services.Where(s => s.Sample != null).Take(4).ToArray();
            if (examples.Length > 0)
            {
                var choice = sheet.Add(new ChoiceField("Примеры", examples.Select(s => s.Name).Prepend("Свой адрес").ToArray()));
                choice.Changed = () =>
                {
                    if (choice.Index <= 0)
                        return;
                    application.Value = "";
                    host.Value = examples[choice.Index - 1].Sample;
                };
            }
            sheet.Add(application);
            sheet.Add(client.Sheets.Action("Домены программы", "List", async () =>
            {
                var previous = client.Settings;
                await new ProgramDomains(client, plan, observed).Show(application.Value);
                if (previous != client.Settings) Close();
            }, "Последние ответы в этом сеансе"));
            sheet.Add(notes);
            sheet.Add(forecast);
            sheet.Add(estimate);
            if (preview != null)
                sheet.Add(preview);
            sheet.Heading("Последний ответ в сеансе");
            sheet.Add(actual);
            sheet.Add(client.Sheets.Action("Обновить", "Activity", () => { Check(); return Task.CompletedTask; }));
            sheet.Note("Сайт не открывается. Оценка не учитывает служебный расход. Собственный DNS, скрытое имя сервера " +
                "или повторное использование соединения могут мешать распознаванию.");
            host.Changed = application.Changed = Check;
            Check();
            return await client.Sheets.Open(sheet) ? Selected?.Id : null;
        }

        /// <summary>
        /// Закрыть устаревшие показания при завершении сеанса.
        /// </summary>
        internal void Close() => client.Sheets.Dismiss(sheet);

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
            if (first?.Kind == "domain" || first?.Kind == "full")
                return first.Name;
            if (first?.Kind != "service")
                return "";
            var catalog = ServiceCatalog.Read((nextPlan ?? plan).Settings.Catalog);
            return catalog.Services.FirstOrDefault(service => service.Id == first.Name)?.Sample ?? "";
        }

        /// <summary>
        /// Сбросить прежний прогноз при каждом изменении ввода, в том числе при очистке и ошибке.
        /// </summary>
        void Check()
        {
            var prediction = running ? nextPlan : plan;
            var revision = (DateTime.Today, client.Archive.Revision);
            if (prediction != null && Ready.IsCompleted && requested != revision)
            {
                requested = revision;
                limits = default;
                Ready = LoadLimits(prediction.Settings);
            }
            Selected = null;
            sheet.CanApply = false;
            forecast.Value = null;
            estimate.Text = "";
            if (preview != null)
                preview.Value = null;
            notes.Tone = "Muted";
            actual.Text = "Нет подходящих наблюдений.";
            notes.Text = "Достаточно одного поля. Введённый сайт не открывается.";
            try
            {
                string domain = string.IsNullOrWhiteSpace(host.Value) ? null : RouteEntry.Domain(host.Value);
                string process = string.IsNullOrWhiteSpace(application.Value) ? null : RouteEntry.AppName(application.Value);
                if (domain == null && process == null)
                    return;
                var match = plan.Index.Match(process, domain);
                ShowForecast(match);
                ShowPreview(domain, process);
                ShowObservation(domain, process);
                Selected = match.Group;
                sheet.CanApply = true;
                notes.Text = ModeHint();
            }
            catch (DisplayError error)
            {
                notes.Tone = "Gold";
                notes.Text = error.Message;
            }
        }

        /// <summary>
        /// Уточнить, какие данные использовались для расчёта.
        /// </summary>
        /// <returns>Пояснение действий в текущем режиме.</returns>
        string ModeHint()
        {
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
            if (client.Decisions.TryGetValue(route.Id, out var decision))
                return decision;
            return new RouteDecision(ExitRoute.Block, "Ждём подтверждения выхода.", pending: true);
        }

        /// <summary>
        /// Рассчитать прогноз без измерений и состояния другого сеанса.
        /// </summary>
        /// <param name="snapshot">Неактивная конфигурация.</param>
        /// <param name="route">Маршрут выбранного правила.</param>
        /// <returns>Разрешённый выход или запрет.</returns>
        RouteDecision Forecast(SessionPlan snapshot, ExitRoute route) =>
            limits.Closed == null
                ? new RouteDecision(ExitRoute.Block, "Загружаем историю…", pending: true)
                : snapshot.Choose(route, null, null, limits.Closed, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    .WithAccounting(limits.Unavailable);

        /// <summary>
        /// Рассчитать действующие запреты один раз на ревизию архива для любых введённых адресов.
        /// </summary>
        /// <param name="settings">Настройки для следующего запуска.</param>
        /// <returns>Обновление прогноза с последним текстом полей.</returns>
        private async Task LoadLimits(ClientSettings settings)
        {
            var unavailable = new HashSet<string>();
            var closed = await Task.Run(() => client.Archive.Closed(settings, unavailable));
            if (sheet.Closed)
                return;
            limits = (closed, unavailable);
            Check();
        }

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
            string target = choice.Pending ? "Проверка…" :
                pool ? RouteText.Target(nextPlan.Settings, group) : nextPlan.Describe(choice.Selected);
            string note = pool || choice.Pending ? choice.Reason :
                choice.Selected == ExitRoute.Block ? choice.StopReason(nextPlan.Settings) : nextPlan.Estimate(choice.Selected);
            preview.Value = new Destination("ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ", target, group.Name + " · " + note, "Sky");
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
                forecast.Value = new Destination(heading, "Проверка…", choice.Reason, "Sky");
                return;
            }
            var id = choice.Selected;
            bool poolForecast = !running && group.Target == "pool" && choice.Alternatives.Length > 0;
            string output = poolForecast ? RouteText.Target(plan.Settings, group) : plan.Describe(id);
            string code = null;
            var server = plan.FindProfile(id);
            var reason = id == ExitRoute.Block ? choice.StopReason(plan.Settings) : choice.Reason;
            string explanation = match.Reason() + " " + reason;
            if (running && server != null && client.Checks.TryGetValue(id, out var reading) && reading.Available && reading.Exit?.Country != null)
            {
                code = reading.Exit.Country;
                output = (server.Server.IsProxy ? "Прокси" : "VPN") + " · " + (Countries.Name(code) ?? code);
                explanation = server.Name + " · " + server.Server.Description + "\n" + explanation;
            }
            if (choice.Alternatives.Length > 0)
                explanation += "\nДругие выходы · " + string.Join(", ", choice.Alternatives.Select(plan.Describe));
            var color = id == ExitRoute.Block ? "Gold" : "Mint";
            forecast.Value = new Destination(heading, output, explanation, color, code);
            bool mixed = poolForecast && route.Servers.Select(key => plan.Servers[key].IsProxy).Distinct().Count() > 1;
            string cost = mixed ? "Из пакета уйдёт 0 или около 1 ГБ в зависимости от выбранного выхода." : plan.Estimate(id);
            estimate.Text = cost;
            estimate.Tone = mixed || server?.Server.IsProxy == true ? "Gold" : color;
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
