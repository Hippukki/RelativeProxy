// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Действие после подтверждённой остановки процесса и сохранения расхода.
    /// </summary>
    internal enum AfterDisconnect
    {
        /// <summary>
        /// Остаться отключённым.
        /// </summary>
        Stay,

        /// <summary>
        /// Запросить запуск сохранённой конфигурации.
        /// </summary>
        Reconnect,

        /// <summary>
        /// Завершить клиент.
        /// </summary>
        Exit
    }

    /// <summary>
    /// Жизненный цикл одного подключения. Команды и уведомления о состоянии выполняются
    /// в контексте вызывающей стороны, работа с процессом и архивом — в фоне.
    /// </summary>
    internal sealed partial class ConnectionService
    {
        /// <summary>
        /// Создать отдельный канал для каждого запуска.
        /// </summary>
        readonly Func<ISessionWorker> createWorker;

        /// <summary>
        /// Восстановление сети с системным подтверждением.
        /// </summary>
        readonly Func<Task<int>> recover;

        /// <summary>
        /// Журнал текущего клиента.
        /// </summary>
        readonly Journal journal;

        /// <summary>
        /// Канал от запуска до завершения последней записи.
        /// </summary>
        ISessionWorker worker;

        /// <summary>
        /// Сохранить разовый вход только после первого успешного измерения.
        /// </summary>
        bool saveLoginOnSuccess;

        /// <summary>
        /// Ожидаемое действие при штатной остановке.
        /// </summary>
        AfterDisconnect afterStop;

        /// <summary>
        /// Время подтверждённого подключения.
        /// </summary>
        readonly Stopwatch uptime = new();

        /// <summary>
        /// Последний запрос данных для Chrome. Повторный такт не пишет в канал.
        /// </summary>
        bool browserRequested;

        /// <summary>
        /// Последовательность коротких управляющих команд к текущему процессу.
        /// </summary>
        Task controls = Task.CompletedTask;

        /// <summary>
        /// Состояние сетевой защиты и последняя стадия подключения.
        /// </summary>
        public SessionStatus Status { get; } = new();

        /// <summary>
        /// Единый архив для сетевого процесса, расчёта лимитов и просмотра статистики.
        /// </summary>
        public TrafficArchive Archive { get; }

        /// <summary>
        /// План запущенного процесса, включая возможный разовый вход.
        /// </summary>
        public SessionPlan Active { get; private set; }

        /// <summary>
        /// Запуск, работа, завершение или восстановление сети.
        /// </summary>
        public bool Busy { get; private set; }

        /// <summary>
        /// После запроса остановки нельзя принимать новые показания или запускать второй процесс.
        /// </summary>
        public bool Disconnecting => disconnecting;

        /// <summary>
        /// Проверяется и фоновым запуском сразу после чтения архива, до запроса UAC.
        /// </summary>
        volatile bool disconnecting;

        /// <summary>
        /// Сетевые настройки сохранены после запуска и ожидают применения.
        /// </summary>
        public bool Pending { get; private set; }

        /// <summary>
        /// Сначала требуется проверить оставшиеся фильтры Windows.
        /// </summary>
        public bool NeedsRecovery { get; private set; }

        /// <summary>
        /// Активные маршруты можно отображать на карте.
        /// </summary>
        public bool HasLiveRoutes => Active != null && !Disconnecting && Status.Code is "ONLINE" or "PARTIAL" or "STARTING";

        /// <summary>
        /// Длительность текущего подключения или отсутствие работающего туннеля.
        /// </summary>
        public TimeSpan? Elapsed => uptime.IsRunning ? uptime.Elapsed : null;

        /// <summary>
        /// Изменение состояния с безопасным пояснением для пользователя.
        /// </summary>
        public event Action<string, string, string> StatusChanged;

        /// <summary>
        /// Восстановление началось или завершилось.
        /// </summary>
        public event Action RecoveryChanged;

        /// <summary>
        /// Передать действие владельцу после освобождения всех ресурсов сеанса.
        /// </summary>
        public event Action<AfterDisconnect> Ended;

        /// <summary>
        /// Запрос сохранения ранее подтверждённых пользователем реквизитов.
        /// </summary>
        public event Action<ClientSettings> LoginVerified;

        /// <summary>
        /// Подключить службы текущего пользователя без запуска сетевого процесса.
        /// </summary>
        /// <param name="archive">Дневные срезы пользователя.</param>
        /// <param name="journal">Журнал приложения.</param>
        /// <param name="createWorker">Фабрика канала сетевого процесса.</param>
        /// <param name="recover">Запрос восстановления, возвращающий код завершения.</param>
        public ConnectionService(TrafficArchive archive, Journal journal, Func<ISessionWorker> createWorker,
            Func<Task<int>> recover)
        {
            Archive = archive;
            this.journal = journal;
            this.createWorker = createWorker;
            this.recover = recover;
        }

        /// <summary>
        /// Отметить подтверждённое сохранение сетевых настроек во время работы.
        /// </summary>
        public void SettingsChanged() => Pending = Active != null;

        /// <summary>
        /// Записать этап подключения и обновить длительность сеанса.
        /// </summary>
        /// <param name="code">Состояние сетевого процесса.</param>
        /// <param name="title">Краткое название.</param>
        /// <param name="detail">Подробности события.</param>
        void SetStatus(string code, string title, string detail)
        {
            if (Active != null && (code == "OFF" || SessionStatus.IsTerminal(code)))
                disconnecting = true;
            Status.SetCode(code);
            if (code is "ONLINE" or "PARTIAL")
                uptime.Start();
            else if (SessionStatus.IsTerminal(code) || code is "OFF" or "HELD" or "UNSAFE")
                uptime.Reset();
            StatusChanged?.Invoke(code, title, detail);
        }

        /// <summary>
        /// Подготовить изолированный план и сбросить показания прежнего процесса.
        /// </summary>
        /// <param name="plan">Проверенный план запуска.</param>
        /// <param name="saveLogin">Сохранить вход после подтверждения.</param>
        internal void Begin(SessionPlan plan, bool saveLogin)
        {
            if (Busy || NeedsRecovery)
                throw new InvalidOperationException();
            worker = createWorker();
            Busy = true;
            disconnecting = false;
            afterStop = AfterDisconnect.Stay;
            Active = plan;
            saveLoginOnSuccess = saveLogin;
            Status.BeginSession();
            journal.Add(EventId.StartManaged);
            SetStatus("STAGE", "Ожидаем разрешения", "Windows запросит права для TUN и блокировки прямого выхода.");
        }

        /// <summary>
        /// Вести подключение до закрытия канала и завершения всех записей.
        /// </summary>
        /// <param name="plan">Проверенный план на момент подтверждения.</param>
        /// <param name="saveLogin">Сохранить подтверждённый разовый вход.</param>
        /// <returns>Завершение подключения, включая обработку отказа Windows.</returns>
        public async Task RunAsync(SessionPlan plan, bool saveLogin)
        {
            if (Busy || NeedsRecovery)
                return;
            try
            {
                Begin(plan, saveLogin);
                await RunWorker(worker, plan.Settings);
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                journal.Add(EventId.ElevationCancelled);
                SetStatus("OFF", "Подключение отменено", "Права не предоставлены. Сеть не менялась.");
            }
            catch (Exception error)
            {
                journal.Error(error);
                NeedsRecovery = worker != null && Status.RequiresRecovery(error);
                if (NeedsRecovery)
                    SetStatus("RECOVER", "Проверьте блокировку",
                        "Связь с сетевым процессом потеряна. Для прямого доступа нажмите «Восстановить сеть».");
                else
                    SetStatus("ERROR", "Не удалось подключиться", DisplayError.SafeMessage(error));
            }
            finally { await EndAsync(); }
        }

        /// <summary>
        /// Запросить остановку именно того сеанса, для которого было получено подтверждение.
        /// </summary>
        /// <param name="expected">План до открытия подтверждения.</param>
        /// <param name="next">Действие после остановки.</param>
        public void Disconnect(SessionPlan expected, AfterDisconnect next = AfterDisconnect.Stay)
        {
            if (worker == null || expected != Active || Disconnecting)
                return;
            journal.Add(EventId.UserDisconnect);
            disconnecting = true;
            afterStop = next;
            SetStatus("STAGE", "Отключение", "Завершаем сетевой процесс и снимаем блокировку.");
            Send(worker.Disconnect);
        }

        /// <summary>
        /// Запросить данные региона при появлении потребителя в Chrome.
        /// </summary>
        /// <param name="enabled">Подключено расширение.</param>
        public void RequestBrowser(bool enabled)
        {
            if (worker == null || Disconnecting || browserRequested == enabled)
                return;
            browserRequested = enabled;
            var current = worker;
            Send(() => current.RequestBrowser(enabled));
        }

        /// <summary>
        /// Не ждать записи в канал на потоке владельца. Смена режима Chrome не обгоняет остановку.
        /// </summary>
        /// <param name="command">Действие над захваченным экземпляром канала.</param>
        void Send(Action command)
        {
            controls = controls.ContinueWith(_ =>
            {
                try
                { command(); }
                catch (Exception error) { journal.Error(error); }
            }, TaskScheduler.Default);
        }

        /// <summary>
        /// Дождаться сохранения последних порций перед новым запуском или выходом из программы.
        /// </summary>
        /// <returns>Освобождение сеанса и уведомление владельца.</returns>
        internal async Task EndAsync()
        {
            disconnecting = true;
            // После обрыва нельзя оставлять последнюю зелёную индикацию и разрешать автоперезапуск.
            if (Active != null && Status.Code != "OFF" && !SessionStatus.IsTerminal(Status.Code))
                UpdateStoppedSession("RECOVER", "Сетевой процесс не подтвердил отключение. Проверьте блокировку сети.");
            await controls;
            try
            { await Task.Run(Archive.Flush); }
            catch (Exception) { ReportArchiveFailure(); }

            worker = null;
            Active = null;
            saveLoginOnSuccess = browserRequested = Pending = false;
            ClearSessionReadings();
            uptime.Reset();
            disconnecting = Busy = false;
            Ended?.Invoke(NeedsRecovery ? AfterDisconnect.Stay : afterStop);
        }

        /// <summary>
        /// Предупредить о блокировке, оставшейся после предыдущего сеанса.
        /// </summary>
        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        public void CheckPreviousSession()
        {
            try
            {
                if (Guard.Installed())
                {
                    journal.Add(EventId.ExistingBlock);
                    NeedsRecovery = true;
                    SetStatus("RECOVER", "Обнаружена блокировка", "Если туннель запущен в другом сеансе, отключите его там. " +
                        "После сбоя нажмите «Восстановить сеть».");
                }
            }
            catch { /* Сетевой процесс повторит проверку WFP с правами администратора. */ }
        }

        /// <summary>
        /// Запросить подтверждённое восстановление фильтров без параллельного запуска туннеля.
        /// </summary>
        /// <returns>Окончание восстановления или отказ пользователя.</returns>
        public async Task RestoreAsync()
        {
            if (Busy)
                return;
            Busy = true;
            RecoveryChanged?.Invoke();
            try
            {
                journal.Add(EventId.RestoreRequested);
                int code = await recover();
                journal.Add(code == 0 ? EventId.RestoreOk : code == 2 ? EventId.RestoreCancelled : EventId.RestoreFailed);
                if (code == 0)
                {
                    NeedsRecovery = false;
                    SetStatus("OFF", "Блокировка снята", "Действуют обычные сетевые настройки Windows.");
                }
                else if (code != 2)
                {
                    NeedsRecovery = true;
                    SetStatus("RECOVER", "Не удалось восстановить сеть", "Завершите активный туннель или перезагрузите Windows.");
                }
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223) { journal.Add(EventId.ElevationCancelled); }
            catch (Exception error)
            {
                journal.Error(error);
                throw;
            }
            finally
            {
                Busy = false;
                RecoveryChanged?.Invoke();
            }
        }
    }
}
