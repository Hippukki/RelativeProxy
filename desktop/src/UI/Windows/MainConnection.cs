// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Обработчики подключения согласуют состояние сетевого процесса с интерфейсом.</remarks>
    internal sealed partial class MainWindow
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
        readonly Dictionary<string, string> exits = new Dictionary<string, string>();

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
            var profile = current?.Connections.Find(c => c.Id == id);
            var limit = current?.Limits.Find(l => l.Profile == id);
            if (profile == null || limit == null)
                return;
            journal.Add(EventId.TrafficWarning);
            var message = "«" + profile.Name + "» · израсходовано не менее " + limit.Warn + "% пакета.";
            tray.ShowBalloonTip(9000, "Предупреждение о расходе", message, System.Windows.Forms.ToolTipIcon.Warning);
            Invalidate();
        }

        /// <summary>
        /// Обработать только сводные значения в потоке канала до обновления графического интерфейса.
        /// </summary>
        /// <param name="packet">Порция дневных приращений и отметок.</param>
        void ReceiveTraffic(string packet)
        {
            try
            {
                var day = SettingsCodec.Read<TrafficDay>(Convert.FromBase64String(packet));
                TrafficStorage.Archive.Add(day);
                foreach (var mark in day.Alerts)
                {
                    var profile = mark.Split('/')[0];
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(() => WarnTraffic(profile)));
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
        void UpdateSession(string kind, string message)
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
                    capped.Clear();
                    capped.UnionWith(message.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                    foreach (var id in capped)
                        checks.Remove(id);
                    if (capped.Count > 0)
                        journal.Add(EventId.TrafficStopped);
                    break;
                case "READING":
                    var fields = message.Split('|');
                    if (fields.Length == 3 && int.TryParse(fields[1], out var ms))
                    {
                        checks[fields[0]] = new ExitReading(ms, ExitInfo.Decode(fields[2]));
                        (page as ConnectionsPage)?.UpdateChecks();
                        if (saveLoginOnSuccess && ms > 0 && fields[0] == runningSettings.ActiveId)
                            SaveLogin();
                    }
                    break;
                case "OBSERVED":
                    observed.AddRange(SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(message)));
                    if (observed.Count > 256)
                        observed.RemoveRange(0, observed.Count - 256);
                    break;
                case "PROBING":
                    exits.Remove(message);
                    break;
                case "ROUTE":
                    var change = message.Split('|');
                    if (change.Length != 3)
                        break;
                    string Display(string key) => key == null ? "Первичная проверка" : key == ExitRoute.Direct ? "Напрямую" : key == ExitRoute.Block ?
                        "Остановлено" : runningSettings.Connections.Find(c => c.Id == key)?.Name ?? "Нет выбора";
                    var group = runningSettings.AllGroups.FirstOrDefault(g => g.Id == change[0]);
                    exits.TryGetValue(change[0], out var previous);
                    exits[change[0]] = change[1];
                    if (change[1] == ExitRoute.Block && previous != null && capped.Contains(previous))
                        checks.Remove(previous);
                    if (group != null && (previous != null || change[1] == ExitRoute.Block))
                        journal.RouteChanged(group.Name + " · " + Display(previous) + " → " + Display(change[1]) +
                            ". " + change[2], change[1] == ExitRoute.Block);
                    break;
                case "PARTIAL":
                    var failed = message.Split(',');
                    var names = runningSettings.AllGroups.Where(g => failed.Contains(g.Id)).Select(g => g.Name);
                    SetStatus(kind, "Часть маршрутов недоступна", string.Join(", ", names) +
                        " · Откройте «Маршруты», чтобы проверить выход.");
                    break;
                case "BROWSER":
                    region.Accept(message);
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
                    SetStatus(kind, "Подключено", message);
                    break;
                case "DEGRADED":
                    journal.Add(EventId.Degraded);
                    SetStatus(kind, "Связь не подтверждена", message);
                    break;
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
        /// При аварии ядра не выдавать предыдущие результаты за работающие выходы.
        /// </summary>
        void MarkSessionStopped()
        {
            checks.Clear();
            observed.Clear();
            foreach (var group in runningSettings.AllGroups)
                exits[group.Id] = ExitRoute.Block;
            RefreshOverview(true);
        }

        /// <summary>
        /// Выбрать действие подключения с учётом текущего сеанса.
        /// </summary>
        void ConnectClicked()
        {
            if (!Enabled)
                return;
            if (session != null)
            {
                if (!exitRequested && !Prompt.Ask(this, "Отключить все маршруты?",
                    "Туннель и блокировка будут сняты. Приложения смогут использовать обычную сеть Windows.", "Отключить"))
                    return;
                if (session == null)
                    return;
                RequestDisconnect();
                return;
            }
            if (isBusy)
                return;
            if (needsRecovery)
            {
                RestoreClicked();
                return;
            }
            if (routesUnavailable)
            {
                RetrySettings();
                return;
            }
            if (settings.Connections.Count == 0 && settings.AllGroups.Any(g => g.Target == "active") ||
                settings.Single && settings.Active == null)
            {
                ShowWindow();
                ShowProfiles();
                return;
            }
            ConnectLogin(settings.Copy(), false);
        }

        /// <summary>
        /// Запустить сессию из сохранённой конфигурации или редактора разового входа.
        /// </summary>
        /// <param name="snapshot">Действующий снимок подключений и правил.</param>
        /// <param name="saveLogin">Сохранить ручной вход после успешного запроса.</param>
        async void ConnectLogin(ClientSettings snapshot, bool saveLogin)
        {
            if (isBusy || session != null || routesUnavailable || needsRecovery)
                return;
            ShowWindow();
            try
            {
                var active = new SessionPlan(snapshot);
                if (snapshot.Active == null && active.Routes.All(r => r.Servers.Length == 0 && !r.AllowDirect))
                {
                    ShowProfiles();
                    Warn("Выберите доступный сервер или исправьте назначения в разделе «Маршруты».");
                    return;
                }
                if (active.Servers.Values.Any(s => s.Scheme == "http") && !Prompt.Ask(this, "HTTP без шифрования",
                    "До выбранного HTTP-прокси логин и пароль передаются без шифрования.", "Подключить"))
                    return;
                Navigate(DesktopPage.Home);
                await StartSession(snapshot, saveLogin);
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
            isBusy = true;
            isDisconnecting = false;
            checks.Clear();
            exits.Clear();
            observed.Clear();
            capped.Clear();
            connection.BeginSession();
            runningSettings = snapshot;
            saveLoginOnSuccess = saveLogin;
            journal.Add(EventId.StartManaged);
            var current = new Session();
            session = current;
            current.RequestBrowser(region.Connected);
            RefreshButtons();
            SetStatus("STAGE", "Ожидаем разрешения", "Windows запросит права для TUN и блокировки прямого выхода.");
            try
            {
                void Report(string code, string message)
                {
                    if (code == "USAGE")
                    {
                        ReceiveTraffic(message);
                        return;
                    }
                    if (code == "NET")
                    {
                        journal.AddNetwork(message);
                        return;
                    }
                    Invoke(new Action(() => UpdateSession(code, message)));
                }

                await Task.Run(() =>
                {
                    var initial = TrafficStorage.Archive.Prepare(snapshot.Limits, DateTime.Today);
                    trafficUnavailable = initial.Any(seed => seed.Unavailable);
                    if (trafficUnavailable)
                        journal.Add(EventId.TrafficUnavailable);
                    current.Run(snapshot, initial, Report);
                });
            }
            catch (Win32Exception w) when (w.NativeErrorCode == 1223)
            {
                journal.Add(EventId.ElevationCancelled);
                SetStatus("OFF", "Подключение отменено", "Права не предоставлены. Сеть не менялась.");
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                needsRecovery = connection.RequiresRecovery(ex);
                SetStatus(needsRecovery ? "RECOVER" : "ERROR", needsRecovery ? "Проверьте блокировку" : "Не удалось подключиться",
                    needsRecovery ? "Связь с сетевым процессом потеряна. Для прямого доступа нажмите «Восстановить сеть»." : Session.SafeMessage(ex));
            }
            finally
            {
                session = null;
                region.SetTunnel(false);
                runningSettings = null;
                saveLoginOnSuccess = false;
                checks.Clear();
                exits.Clear();
                observed.Clear();
                capped.Clear();
                try { TrafficStorage.Archive.Flush(); }
                catch { trafficUnavailable = true; }
                isDisconnecting = isBusy = false;
                if (pendingSettings)
                {
                    pendingSettings = false;
                    LoadSettings();
                }
                if (page != overview)
                    Navigate(section, true);
                else
                    RefreshButtons();
                if (exitRequested && !needsRecovery)
                    Close();
                else
                    exitRequested = false;
            }
        }

        /// <summary>
        /// Запросить снятие оставшейся блокировки и обновить статус.
        /// </summary>
        async void RestoreClicked()
        {
            if (isBusy)
                return;
            isBusy = true;
            RefreshButtons();
            try
            {
                journal.Add(EventId.RestoreRequested);
                int code = Program.Admin() ? Program.Recover() : await Task.Run(() => Program.Recover());
                journal.Add(code == 0 ? EventId.RestoreOk : code == 2 ? EventId.RestoreCancelled : EventId.RestoreFailed);
                if (code == 0)
                {
                    needsRecovery = false;
                    SetStatus("OFF", "Блокировка снята", "Действуют обычные сетевые настройки Windows.");
                }
                else if (code != 2)
                    SetStatus("RECOVER", "Не удалось восстановить сеть", "Завершите активный туннель или перезагрузите Windows.");
            }
            catch (Win32Exception w) when (w.NativeErrorCode == 1223) { journal.Add(EventId.ElevationCancelled); }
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
        void ExitClicked()
        {
            if (!Enabled || isDisconnecting)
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
                if (!Prompt.Ask(this, "Выйти из Relative Proxy?", "Программа отключит туннель и снимет блокировку. Windows снова сможет подключаться к интернету напрямую.",
                    "Отключить и выйти"))
                    return;
                if (session != closing || isDisconnecting)
                    return;
                exitRequested = true;
                ConnectClicked();
                return;
            }
            exitRequested = true;
            Close();
        }
    }
}
