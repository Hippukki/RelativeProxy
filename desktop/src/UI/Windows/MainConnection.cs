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
            var profile = settings?.Connections.Find(c => c.Id == id);
            var limit = settings?.Limits.Find(l => l.Profile == id);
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
                trafficUnavailable = false;
                foreach (var mark in day.Alerts)
                {
                    var profile = mark.Split('/')[0];
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(() => WarnTraffic(profile)));
                }
            }
            catch (Exception)
            {
                if (!trafficUnavailable)
                    journal.Add(EventId.TrafficUnavailable);
                trafficUnavailable = true;
            }
        }

        /// <summary>
        /// Запросить подтверждение передачи данных входа по HTTP.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <returns>Истина для HTTPS или при согласии пользователя.</returns>
        bool Confirm(Profile profile)
        {
            return profile.Scheme != "http" || Prompt.Ask(this, "Подключение по HTTP",
                "Логин и пароль прокси передаются без шифрования. Их могут прочитать при перехвате трафика между компьютером и сервером.", "Продолжить по HTTP");
        }

        /// <summary>
        /// Проверить прокси без запуска туннеля.
        /// </summary>
        async void CheckClicked()
        {
            if (isBusy)
                return;
            if (Managed)
            {
                ShowProfiles();
                return;
            }
            try
            {
                var profile = ReadInput();
                if (!Confirm(profile))
                    return;
                isBusy = true;
                RefreshButtons();
                SetStatus("STAGE", "Проверяем прокси", "Проверяем CONNECT к 1.1.1.1:443. Настройки сети не меняются.");
                journal.Add(profile.Scheme == "https" ? EventId.TestHttps : EventId.TestHttp);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                await Task.Run(() => Probe.CheckProxy(profile, profile.Resolve()));
                journal.Add(new Diagnostic(EventId.TestOk, 0, timer.ElapsedMilliseconds));
                SetStatus("TEST", "Прокси отвечает", "Прокси принял запрос CONNECT. Туннель отключён.");
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                SetStatus("ERROR", "Проверка не пройдена", Session.SafeMessage(ex));
            }
            finally
            {
                isBusy = false;
                RefreshButtons();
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
                    if (capped.Count > 0)
                        journal.Add(EventId.TrafficStopped);
                    break;
                case "READING":
                    var fields = message.Split('|');
                    if (fields.Length == 3 && int.TryParse(fields[1], out var ms))
                    {
                        checks[fields[0]] = new ExitReading(ms, ExitInfo.Decode(fields[2]));
                        if (saveLoginOnSuccess && ms > 0 && fields[0] == runningSettings.ActiveId)
                            SaveLogin();
                    }
                    break;
                case "OBSERVED":
                    observed.AddRange(SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(message)));
                    if (observed.Count > 256)
                        observed.RemoveRange(0, observed.Count - 256);
                    break;
                case "ROUTE":
                    var change = message.Split('|');
                    if (change.Length != 3)
                        break;
                    string Display(string key) => key == ExitRoute.Direct ? "Напрямую" : key == ExitRoute.Block ?
                        "Остановлено" : runningSettings.Connections.Find(c => c.Id == key)?.Name ?? "Нет выбора";
                    var group = runningSettings.AllGroups.FirstOrDefault(g => g.Id == change[0]);
                    exits.TryGetValue(change[0], out var previous);
                    exits[change[0]] = change[1];
                    if (group != null && previous != null)
                        journal.RouteChanged(group.Name + " · " + Display(previous) + " → " + Display(change[1]) +
                            ". " + change[2], change[1] == ExitRoute.Block);
                    break;
                case "PARTIAL":
                    var failed = message.Split(',');
                    var names = runningSettings.AllGroups.Where(g => failed.Contains(g.Id)).Select(g => g.Name);
                    SetStatus(kind, "Часть маршрутов недоступна", string.Join(", ", names) +
                        " · Откройте «Маршруты», чтобы проверить выход.");
                    break;
                case "EXIT_IP":
                    if (connection.Code == "ONLINE")
                    {
                        var info = ExitInfo.Decode(message);
                        readings.SetExit(info);
                        region.SetExit(info);
                    }
                    break;
                case "PING":
                    if (connection.Code == "ONLINE")
                        readings.SetLatency(message);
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
                    journal.Add(EventId.AccessBlocked);
                    SetStatus(kind, "Выход заблокирован", message);
                    break;
                case "UNSAFE":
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
        /// Выбрать действие подключения с учётом текущего сеанса.
        /// </summary>
        async void ConnectClicked()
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
                ShowWindow();
                ShowRoutes();
                return;
            }
            ShowWindow();
            try
            {
                bool entered = !Managed && !usingSavedLogin;
                var snapshot = entered ? settings.WithLogin(ReadInput(), selected, remember.Checked) : settings.Copy();
                if (snapshot.Single && snapshot.Active == null)
                {
                    Warn("Выберите доступный сервер в «Подключениях».");
                    return;
                }
                var active = new SessionPlan(snapshot);
                if (active.Servers.Values.Any(s => s.Scheme == "http") && !Prompt.Ask(this, "HTTP без шифрования",
                    "До выбранного HTTP-прокси логин и пароль передаются без шифрования.", "Подключить"))
                    return;
                await StartSession(snapshot, entered && remember.Checked);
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

                await Task.Run(() => current.Run(snapshot, TrafficStorage.Archive.Seed(snapshot.Limits, DateTime.Today), Report));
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
                if (!usingSavedLogin && connection.HasBeenOnline)
                    pass.Clear();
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
