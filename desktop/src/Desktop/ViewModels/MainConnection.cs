// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Обработчики подключения согласуют состояние сетевого процесса с интерфейсом.</remarks>
    internal sealed partial class MainViewModel
    {
        /// <summary>
        /// Снимок запуска, включая возможный разовый вход. Не меняется при правке настроек.
        /// </summary>
        ClientSettings runningSettings;

        /// <summary>
        /// Последние измерения по каждому выходу активной сессии.
        /// </summary>
        readonly Dictionary<string, ExitReading> checks = new Dictionary<string, ExitReading>();

        /// <summary>
        /// Подтверждённое сетевым процессом назначение каждой группы.
        /// </summary>
        readonly Dictionary<string, RouteDecision> decisions = new Dictionary<string, RouteDecision>();

        /// <summary>
        /// Краткоживущие записи фактических ответов. Очищаются при смене сеанса.
        /// </summary>
        readonly List<RouteObservation> observed = new List<RouteObservation>();

        /// <summary>
        /// Профили, фактически закрытые сетевым процессом по лимиту.
        /// </summary>
        readonly HashSet<string> capped = new HashSet<string>();

        /// <summary>
        /// Состояние последней записи в дневной архив для предупреждения о неполных данных.
        /// </summary>
        volatile bool trafficUnavailable;

        /// <summary>
        /// Предупредить один раз за период каждого профиля без вывода адреса сервера.
        /// </summary>
        /// <param name="id">Внутренний идентификатор профиля.</param>
        void WarnTraffic(string id)
        {
            var current = runningSettings ?? settings;
            var profile = current?.Connections.Find(connection => connection.Id == id);
            var limit = current?.Limits.Find(policy => policy.Profile == id);
            if (profile == null || limit == null)
                return;
            journal.Add(EventId.TrafficWarning);
            var message = "«" + profile.Name + "» · израсходовано не менее " + limit.Warn + "% пакета.";
            UsageWarning?.Invoke(message);
        }

        /// <summary>
        /// Страна исходной сети для глобуса. Никогда не передаётся в прогноз или настройки.
        /// </summary>
        string originCountry;

        /// <summary>
        /// Обработать только сводные значения в потоке канала до обновления графического интерфейса.
        /// </summary>
        /// <param name="packet">Порция дневных приращений и отметок.</param>
        void ReceiveTraffic(string packet)
        {
            try
            {
                var day = SettingsCodec.Read<TrafficDay>(Convert.FromBase64String(packet));
                Archive.Add(day);
                foreach (var mark in day.Alerts)
                {
                    var profile = mark.Split('/')[0];
                    if (!disposed)
                        dispatcher.InvokeAsync(() => WarnTraffic(profile));
                }
            }
            catch (Exception)
            {
                session?.StopMetered();
                if (!trafficUnavailable)
                    journal.Add(EventId.TrafficUnavailable);
                trafficUnavailable = true;
            }
        }

        /// <summary>
        /// Применить сообщение сетевого процесса к интерфейсу.
        /// </summary>
        /// <param name="kind">Код сообщения.</param>
        /// <param name="message">Данные сообщения.</param>
        internal void UpdateSession(string kind, string message)
        {
            if (kind == "TRACE")
            {
                Diagnostic trace;
                if (Diagnostic.TryDecode(message, out trace))
                    journal.Add(trace);
                return;
            }
            if (isDisconnecting && !SessionStatus.IsTerminal(kind))
                return;
            switch (kind)
            {
                case "CAPS":
                    UpdateBlockedProfiles(message);
                    break;
                case "ORIGIN":
                    originCountry = message;
                    break;
                case "READING":
                    UpdateReading(message);
                    break;
                case "OBSERVED":
                    AddObservations(message);
                    break;
                case "PROBING":
                    decisions.Remove(message);
                    inspector?.RefreshDecision(message);
                    (Page as RoutesViewModel)?.Refresh(message);
                    if (message == ExitRoute.Default && connection.Code == "ONLINE")
                        SetStatus("ONLINE", "Подключено", "Проверка общего маршрута…");
                    break;
                case "ROUTE":
                    UpdateRoute(message);
                    break;
                case "BROWSER":
                    region.Accept(message);
                    break;
                default:
                    UpdateSessionStatus(kind, message);
                    break;
            }
        }

        /// <summary>
        /// Удалить устаревшие показания по остановленным подключениям.
        /// </summary>
        /// <param name="message">Ключи профилей с достигнутым лимитом через запятую.</param>
        void UpdateBlockedProfiles(string message)
        {
            capped.Clear();
            capped.UnionWith(message.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (var id in capped)
                checks.Remove(id);
            (Page as ConnectionsViewModel)?.UpdateChecks();
            if (capped.Count > 0)
                journal.Add(EventId.TrafficStopped);
        }

        /// <summary>
        /// Обновить задержку и сохранить данные входа только после успешной проверки активного профиля.
        /// </summary>
        /// <param name="message">Ключ выхода, задержка в миллисекундах и сведения об IP.</param>
        void UpdateReading(string message)
        {
            var fields = message.Split('|');
            if (fields.Length != 3 || !int.TryParse(fields[1], out var milliseconds))
                return;
            var id = fields[0];
            checks[id] = new ExitReading(milliseconds, ExitInfo.Decode(fields[2]));
            (Page as ConnectionsViewModel)?.UpdateChecks(id);
            inspector?.RefreshDecision();
            if (saveLoginOnSuccess && milliseconds > 0 && id == runningSettings.ActiveId)
                _ = SaveLogin();
        }

        /// <summary>
        /// Хранить в памяти только последние подтверждённые ответы для проверки маршрута.
        /// </summary>
        /// <param name="message">Кодированный набор наблюдений сетевого процесса.</param>
        void AddObservations(string message)
        {
            const int capacity = 256;
            observed.AddRange(SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(message)));
            if (observed.Count > capacity)
                observed.RemoveRange(0, observed.Count - capacity);
        }

        /// <summary>
        /// Применить подтверждённый выбор и объяснить смену выхода в журнале.
        /// </summary>
        /// <param name="message">Ключ группы, новый выход и причина решения.</param>
        void UpdateRoute(string message)
        {
            if (runningSettings == null ||
                !RouteReport.TryRead(message, runningSettings.Revision, out var groupId, out var decision))
                return;
            var chosen = decision.Selected;
            bool stopped = chosen == ExitRoute.Block;
            decisions.TryGetValue(groupId, out var previousDecision);
            var previous = previousDecision?.Selected;
            decisions[groupId] = decision;
            inspector?.RefreshDecision(groupId);
            (Page as RoutesViewModel)?.Refresh(groupId);
            if (groupId == ExitRoute.Default && connection.Code == "ONLINE")
                SetStatus("ONLINE", "Подключено", SessionSummary("Общий маршрут проверяется"));
            if (stopped && previous != null && capped.Contains(previous))
                checks.Remove(previous);

            var group = runningSettings.AllGroups.FirstOrDefault(item => item.Id == groupId);
            if (group == null || previous == null && !stopped)
                return;
            string transition = previous == chosen ? ExitName(chosen) : ExitName(previous) + " → " + ExitName(chosen);
            string interruption = !stopped && previous != null && previous != ExitRoute.Block
                ? " Выход изменился. Открытая передача может прерваться." : "";
            journal.RouteChanged(group.Name + " · " + transition + ". " + decision.Reason + interruption, stopped);
        }

        /// <summary>
        /// Найти безопасную подпись для записи о переключении.
        /// </summary>
        /// <param name="id">Ключ профиля или служебного выхода. При первой проверке отсутствует.</param>
        /// <returns>Имя или описание состояния без данных доступа.</returns>
        string ExitName(string id)
        {
            if (id == null)
                return "Первичная проверка";
            if (id == ExitRoute.Direct)
                return "Напрямую";
            if (id == ExitRoute.Block)
                return "Остановлено";
            return runningSettings.Connections.Find(profile => profile.Id == id)?.Name ?? "Нет выбора";
        }

        /// <summary>
        /// Назвать остановленное направление и дать следующее действие по подтверждённой причине.
        /// </summary>
        /// <param name="failed">Группы с отказом в данном цикле.</param>
        /// <returns>Краткая подсказка для карточки сеанса.</returns>
        string FailureSummary(ISet<string> failed)
        {
            var groups = runningSettings.AllGroups.Where(group => failed.Contains(group.Id)).ToArray();
            if (groups.Length == 1 && decisions.TryGetValue(groups[0].Id, out var decision) &&
                decision.Selected == ExitRoute.Block)
            {
                if (decision.AccountingUnavailable)
                    return groups[0].Name + " · проверьте хранилище и переподключитесь.";
                if (decision.LimitedProfile != null)
                    return RouteText.StopReason(runningSettings, decision);
                return groups[0].Name + " · " + decision.Reason;
            }
            return string.Join(", ", groups.Select(group => group.Name)) + " · Откройте группу для проверки.";
        }

        /// <summary>
        /// Сопоставить этапы подключения, сбои и восстановление с заголовком окна и журналом.
        /// </summary>
        /// <param name="kind">Код сообщения.</param>
        /// <param name="message">Данные сообщения.</param>
        void UpdateSessionStatus(string kind, string message)
        {
            switch (kind)
            {
                case "PARTIAL":
                    var failed = new HashSet<string>(message.Split(','));
                    SetStatus(kind, "Часть маршрутов недоступна", FailureSummary(failed));
                    break;
                case "STAGE":
                    journal.Add(EventId.WorkerConnected);
                    SetStatus(kind, "Подготовка", message);
                    break;
                case "GUARD":
                    journal.Add(EventId.WfpArmed);
                    SetStatus(kind, "Прямой выход закрыт", message);
                    break;
                case "AUTH":
                    journal.Add(EventId.ProxyAccepted);
                    SetStatus(kind, "Вход выполнен", message);
                    break;
                case "STARTING":
                    if (connection.Code != "STARTING")
                        journal.Add(EventId.TunnelReady);
                    SetStatus(kind, "Подключение", message);
                    break;
                case "ONLINE":
                    journal.Add(EventId.Online);
                    SetStatus(kind, "Подключено", SessionSummary(message));
                    break;
                case "DEGRADED":
                    journal.Add(EventId.Degraded);
                    SetStatus(kind, "Связь не подтверждена", message);
                    break;
                default:
                    UpdateStoppedSession(kind, message);
                    break;
            }
        }

        /// <summary>
        /// Отделить штатную остановку от ошибок процесса и действующей блокировки.
        /// </summary>
        /// <param name="kind">Тип события сетевого процесса.</param>
        /// <param name="message">Безопасное пояснение к состоянию.</param>
        void UpdateStoppedSession(string kind, string message)
        {
            switch (kind)
            {
                case "HELD":
                    MarkSessionStopped();
                    journal.Add(EventId.AccessBlocked);
                    SetStatus(kind, "Выход заблокирован", message);
                    break;
                case "UNSAFE":
                    MarkSessionStopped();
                    journal.Add(EventId.ProtectionUnverified);
                    SetStatus(kind, "Защита не подтверждена", message);
                    break;
                case "STOPPED":
                    journal.Add(EventId.Stopped);
                    SetStatus("OFF", "Отключено", message);
                    needsRecovery = false;
                    break;
                case "RECOVER":
                    journal.Add(EventId.RecoveryRequired);
                    needsRecovery = true;
                    SetStatus(kind, "Проверьте блокировку", message);
                    break;
                case "ERROR":
                    journal.Add(EventId.SessionFailed);
                    SetStatus(kind, "Ошибка подключения", message);
                    break;
            }
        }

        /// <summary>
        /// Показать фактическое общее назначение, не подменяя его сохранённым черновиком.
        /// </summary>
        /// <param name="fallback">Сообщение ядра до получения маршрута.</param>
        /// <returns>Подпись текущего сеанса.</returns>
        string SessionSummary(string fallback)
        {
            if (runningSettings == null || !decisions.TryGetValue(ExitRoute.Default, out var decision))
                return fallback;
            string label = runningSettings.Single ? "Подключение" : "Остальной трафик";
            return label + " · " + ExitName(decision.Selected);
        }

        /// <summary>
        /// При аварии ядра не выдавать предыдущие результаты за работающие выходы.
        /// </summary>
        void MarkSessionStopped()
        {
            originCountry = null;
            checks.Clear();
            observed.Clear();
            foreach (var group in runningSettings.AllGroups)
                decisions[group.Id] = new RouteDecision(ExitRoute.Block, "Сетевой модуль остановлен. Переподключитесь.");
            (Page as RoutesViewModel)?.Refresh();
            (Page as ConnectionsViewModel)?.UpdateChecks();
            inspector?.RefreshDecision();
            RefreshOverview(true);
        }

        /// <summary>
        /// Выбрать действие подключения с учётом текущего сеанса.
        /// </summary>
        /// <returns>Дождаться решения пользователя без блокировки интерфейса.</returns>
        [RelayCommand]
        public async Task Connect()
        {
            if (Saving || Sheets.IsOpen || isDisconnecting)
                return;
            if (session != null)
            {
                var current = session;
                ShowWindow();
                if (!exitRequested && !await Sheets.Ask("Отключить все маршруты?",
                    "Туннель и блокировка будут сняты. Приложения смогут использовать обычную сеть Windows.", "Отключить"))
                    return;
                if (session != current || isDisconnecting)
                    return;
                RequestDisconnect();
                return;
            }
            if (isBusy)
                return;
            if (needsRecovery)
            {
                await Restore();
                return;
            }
            if (routesUnavailable)
            {
                RetrySettings();
                return;
            }
            if (settings.Connections.Count == 0 && settings.AllGroups.Any(group => group.Target == "active") ||
                settings.Single && settings.Active == null)
            {
                ShowWindow();
                Navigate(DesktopPage.Connections);
                return;
            }
            await ConnectLogin(settings.Copy(), false);
        }

        /// <summary>
        /// Запустить сессию из сохранённой конфигурации или редактора разового входа.
        /// </summary>
        /// <param name="snapshot">Действующий снимок подключений и правил.</param>
        /// <param name="saveLogin">Сохранить ручной вход после успешного запроса.</param>
        /// <returns>Завершение проверки параметров запуска.</returns>
        internal async Task ConnectLogin(ClientSettings snapshot, bool saveLogin)
        {
            if (Saving || isBusy || session != null || routesUnavailable || needsRecovery)
                return;
            ShowWindow();
            try
            {
                var active = new SessionPlan(snapshot);
                if (snapshot.Active == null && active.Routes.All(route => route.Servers.Length == 0 && !route.AllowDirect))
                {
                    Navigate(DesktopPage.Connections);
                    Warn("Выберите доступный сервер или исправьте назначения в разделе «Маршруты».");
                    return;
                }
                if (active.Servers.Values.Any(server => server.Scheme == "http") && !await Sheets.Ask("HTTP без шифрования",
                    "До выбранного HTTP-прокси логин и пароль передаются без шифрования.", "Подключить"))
                    return;
                Navigate(DesktopPage.Home);
                _ = StartSession(snapshot, saveLogin);
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                SetStatus("ERROR", "Проверьте настройки", Session.SafeMessage(ex));
            }
        }

        /// <summary>
        /// Запросить остановку текущего сеанса.
        /// </summary>
        void RequestDisconnect()
        {
            if (isDisconnecting)
                return;
            journal.Add(EventId.UserDisconnect);
            isDisconnecting = true;
            RefreshButtons();
            SetStatus("STAGE", "Отключение", "Завершаем сетевой процесс и снимаем блокировку.");
            session.Disconnect();
        }

        /// <summary>
        /// Запустить сетевой процесс и обработать завершение подключения.
        /// </summary>
        /// <param name="snapshot">Снимок всех назначений и подключений на момент запуска.</param>
        /// <param name="saveLogin">Сохранить новый вход после подтверждения работоспособности.</param>
        /// <returns>Задача на весь срок работы сеанса.</returns>
        async Task StartSession(ClientSettings snapshot, bool saveLogin)
        {
            var current = BeginConnection(snapshot, saveLogin);
            try
            {
                await Task.Run(() => RunConnection(current, snapshot));
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                journal.Add(EventId.ElevationCancelled);
                SetStatus("OFF", "Подключение отменено", "Права не предоставлены. Сеть не менялась.");
            }
            catch (Exception error)
            {
                journal.Error(error);
                needsRecovery = connection.RequiresRecovery(error);
                if (needsRecovery)
                    SetStatus("RECOVER", "Проверьте блокировку",
                        "Связь с сетевым процессом потеряна. Для прямого доступа нажмите «Восстановить сеть».");
                else
                    SetStatus("ERROR", "Не удалось подключиться", Session.SafeMessage(error));
            }
            finally
            {
                EndConnection();
            }
        }

        /// <summary>
        /// Создать новый сеанс и показать ожидание прав для запуска туннеля.
        /// </summary>
        /// <param name="snapshot">Фиксированные назначения на момент запуска.</param>
        /// <param name="saveLogin">Сохранить новый вход после подтверждения работоспособности.</param>
        /// <returns>Инициализированный сеанс для запуска в фоне.</returns>
        internal Session BeginConnection(ClientSettings snapshot, bool saveLogin)
        {
            isBusy = true;
            isDisconnecting = false;
            ClearSessionReadings();
            connection.BeginSession();
            runningSettings = snapshot;
            saveLoginOnSuccess = saveLogin;
            journal.Add(EventId.StartManaged);
            var current = new Session();
            session = current;
            current.RequestBrowser(region.Connected);
            RefreshButtons();
            SetStatus("STAGE", "Ожидаем разрешения", "Windows запросит права для TUN и блокировки прямого выхода.");
            return current;
        }

        /// <summary>
        /// Восстановить расход перед запуском сети в рабочем потоке.
        /// </summary>
        /// <param name="current">Сеанс, которому принадлежат счётчики и команды остановки.</param>
        /// <param name="snapshot">Фиксированные назначения на момент запуска.</param>
        void RunConnection(Session current, ClientSettings snapshot)
        {
            var initial = Archive.Prepare(snapshot.Limits, DateTime.Today);
            trafficUnavailable = initial.Any(seed => seed.Unavailable);
            if (trafficUnavailable)
                journal.Add(EventId.TrafficUnavailable);
            current.Run(snapshot, initial, ReceiveSessionEvent);
        }

        /// <summary>
        /// Записать расход и диагностику в фоне, остальные события передать в поток интерфейса.
        /// </summary>
        /// <param name="code">Код события сетевого процесса.</param>
        /// <param name="message">Содержимое проверенного сообщения.</param>
        void ReceiveSessionEvent(string code, string message)
        {
            if (code == "USAGE")
                ReceiveTraffic(message);
            else if (code == "NET")
                journal.AddNetwork(message);
            else
                dispatcher.Invoke(() => UpdateSession(code, message));
        }

        /// <summary>
        /// Сбросить временные результаты проверок, наблюдений и блокировок между подключениями.
        /// </summary>
        void ClearSessionReadings()
        {
            originCountry = null;
            checks.Clear();
            decisions.Clear();
            observed.Clear();
            capped.Clear();
        }

        /// <summary>
        /// Завершить публикацию региона, сохранить расход и показать отложенные изменения после отключения.
        /// </summary>
        internal void EndConnection()
        {
            session = null;
            inspector?.Close();
            region.SetTunnel(false);
            runningSettings = null;
            saveLoginOnSuccess = false;
            ClearSessionReadings();
            try
            { Archive.Flush(); }
            catch { trafficUnavailable = true; }

            isDisconnecting = isBusy = false;
            if (pendingSettings)
            {
                pendingSettings = false;
                if (!Saving) LoadSettings();
            }
            Navigate(Section, true);
            RefreshButtons();

            if (exitRequested && !needsRecovery)
                ExitReady?.Invoke();
            else if (reconnect && !needsRecovery && !routesUnavailable)
                _ = ConnectLogin(settings.Copy(), false);
            else
                exitRequested = false;
            reconnect = false;
        }

        /// <summary>
        /// Запросить снятие оставшейся блокировки и обновить статус.
        /// </summary>
        /// <returns>Завершение запроса восстановления.</returns>
        internal async Task Restore()
        {
            if (isBusy)
                return;
            isBusy = true;
            RefreshButtons();
            try
            {
                journal.Add(EventId.RestoreRequested);
                int code = WindowsStartup.Admin() ? Program.Recover() : await Task.Run(() => Program.Recover());
                journal.Add(code == 0 ? EventId.RestoreOk : code == 2 ? EventId.RestoreCancelled : EventId.RestoreFailed);
                if (code == 0)
                {
                    needsRecovery = false;
                    SetStatus("OFF", "Блокировка снята", "Действуют обычные сетевые настройки Windows.");
                }
                else if (code != 2)
                    SetStatus("RECOVER", "Не удалось восстановить сеть", "Завершите активный туннель или перезагрузите Windows.");
            }
            catch (Win32Exception windowsError) when (windowsError.NativeErrorCode == 1223) { journal.Add(EventId.ElevationCancelled); }
            catch (Exception ex)
            {
                journal.Error(ex);
                Warn(Session.SafeMessage(ex));
            }
            finally
            {
                isBusy = false;
                RefreshButtons();
            }
        }

        /// <summary>
        /// Завершить клиент после подтверждённого отключения.
        /// </summary>
        /// <returns>Завершение запроса на выход.</returns>
        [RelayCommand]
        internal async Task Exit()
        {
            if (Saving || Sheets.IsOpen || isDisconnecting)
                return;
            if (isBusy && session == null)
            {
                ShowWindow();
                return;
            }
            if (session != null)
            {
                ShowWindow();
                var closing = session;
                if (!await Sheets.Ask("Выйти из Relative Proxy?", "Программа отключит туннель и снимет блокировку. " +
                    "Windows снова сможет подключаться к интернету напрямую.",
                    "Отключить и выйти"))
                    return;
                if (session != closing || isDisconnecting)
                    return;
                exitRequested = true;
                RequestDisconnect();
                return;
            }
            exitRequested = true;
            ExitReady?.Invoke();
        }
    }
}
