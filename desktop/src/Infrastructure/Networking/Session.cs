// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace RelativeProxy
{
    /// <summary>
    /// Координатор сеанса между главным окном и сетевым процессом.
    /// </summary>
    /// <remarks>Перед передачей профиля обе стороны сверяют идентификаторы процессов.</remarks>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal sealed partial class Session
    {
        /// <summary>
        /// Путь к исполняемому файлу клиента.
        /// </summary>
        internal static readonly string Exe = Environment.ProcessPath ?? throw new InvalidOperationException();

        /// <summary>
        /// Префикс имени канала сеанса.
        /// </summary>
        const string Prefix = "RelativeProxy-";

        /// <summary>
        /// Блокировка доступа к каналу и признаку остановки.
        /// </summary>
        readonly object sync = new object();

        /// <summary>
        /// Канал активного сетевого процесса.
        /// </summary>
        NamedPipeServerStream channel;

        /// <summary>
        /// Признак запроса остановки до или после установки связи.
        /// </summary>
        bool stopRequested;

        /// <summary>
        /// Текущий запрос региона от подтверждённого расширения Chrome.
        /// </summary>
        bool browserRequested;

        /// <summary>
        /// Получить PID клиента канала.
        /// </summary>
        /// <param name="handle">Дескриптор сервера.</param>
        /// <param name="pid">Полученный PID клиента.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);

        /// <summary>
        /// Получить PID сервера канала.
        /// </summary>
        /// <param name="handle">Дескриптор клиента.</param>
        /// <param name="pid">Полученный PID сервера.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);

        /// <summary>
        /// Запустить клиент с правами администратора.
        /// </summary>
        /// <param name="arguments">Аргументы служебного режима.</param>
        /// <returns>Запущенный процесс или <see langword="null"/> при отсутствии процесса.</returns>
        public static Process Elevate(string arguments)
        {
            return Process.Start(new ProcessStartInfo(Exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory
            });
        }

        /// <summary>
        /// Передать явную команду отключения.
        /// </summary>
        /// <param name="channel">Поток команд сеанса.</param>
        static void SendStop(Stream channel)
        {
            channel.WriteByte(SessionProtocol.Stop);
            channel.Flush();
        }

        /// <summary>
        /// Включить или отозвать запрос без передачи из браузера сайтов или команд маршрутизации.
        /// </summary>
        /// <param name="active">К локальному мосту подключено расширение.</param>
        public void RequestBrowser(bool active)
        {
            lock (sync)
            {
                if (stopRequested || browserRequested == active)
                    return;
                browserRequested = active;
                if (channel == null)
                    return;
                try
                {
                    channel.WriteByte(active ? SessionProtocol.BrowserOn : SessionProtocol.BrowserOff);
                    channel.Flush();
                }
                catch (IOException) { }
            }
        }

        /// <summary>
        /// Передать сбой архива в процесс с сетевыми полномочиями, сохранив прочие направления.
        /// </summary>
        public void StopMetered()
        {
            lock (sync)
            {
                if (stopRequested || channel == null)
                    return;
                try
                {
                    channel.WriteByte(SessionProtocol.StorageFailure);
                    channel.Flush();
                }
                catch (IOException) { }
            }
        }

        /// <summary>
        /// Запросить однократное отключение туннеля.
        /// </summary>
        public void Disconnect()
        {
            lock (sync)
            {
                if (stopRequested)
                    return;
                stopRequested = true;
                if (channel != null)
                    try
                    {
                        SendStop(channel);
                    }
                    catch (IOException) { }
            }
        }

        /// <summary>
        /// Установить связь с сетевым процессом и принимать сообщения до его остановки.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        public void Run(Profile profile, TrafficPlan plan, Action<string, string> report)
        {
            Run(pipe => SessionProtocol.WriteSettings(pipe, profile, plan), report);
        }

        /// <summary>
        /// Запустить одну защищённую сессию для всех групп.
        /// </summary>
        /// <param name="settings">Применяемая конфигурация.</param>
        /// <param name="budgets">Состояние пакетов на момент подключения.</param>
        /// <param name="report">Получатель состояний и диагностики.</param>
        public void Run(ClientSettings settings, TrafficSeed[] budgets, Action<string, string> report)
        {
            Run(pipe => SessionProtocol.WriteSettings(pipe, settings, budgets), report);
        }

        /// <summary>
        /// Установить единственный проверенный канал, общий для обоих форматов настроек.
        /// </summary>
        /// <param name="send">Запись выбранного формата после проверки PID.</param>
        /// <param name="report">Получатель состояний и диагностики.</param>
        void Run(Action<Stream> send, Action<string, string> report)
        {
            string token = Guid.NewGuid().ToString("N");
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl,
                AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
            using (var pipe = NamedPipeServerStreamAcl.Create(Prefix + token, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 8192, 8192, acl))
            {
                var ready = pipe.BeginWaitForConnection(null, null);
                using (var worker = Elevate("--worker " + Process.GetCurrentProcess().Id + " " + token))
                {
                    if (worker == null)
                        throw new DisplayError("Windows не запустила сетевой процесс.", EventId.WorkerStartFailed);
                    var timeout = Stopwatch.StartNew();
                    while (!ready.AsyncWaitHandle.WaitOne(100))
                        if (worker.HasExited || timeout.ElapsedMilliseconds > 18000)
                            throw new DisplayError("Сетевой процесс не вышел на связь.", EventId.WorkerNotReady);
                    pipe.EndWaitForConnection(ready);
                    uint peer;
                    if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out peer) || peer != worker.Id || worker.HasExited)
                        throw new DisplayError("Не удалось подтвердить процесс. Пароль не передан.", EventId.WorkerUnverified);
                    send(pipe);
                    lock (sync)
                    {
                        channel = pipe;
                        if (stopRequested)
                            SendStop(pipe);
                        else if (browserRequested)
                        {
                            pipe.WriteByte(SessionProtocol.BrowserOn);
                            pipe.Flush();
                        }
                    }
                    try
                    {
                        SessionProtocol.ReadReports(pipe, report);
                        worker.WaitForExit(3000);
                    }
                    finally { lock (sync) { channel = null; } }
                }
            }
        }

        /// <summary>
        /// Проверить родительский процесс и принять настройки сеанса.
        /// </summary>
        /// <param name="pid">PID процесса интерфейса.</param>
        /// <param name="token">Идентификатор канала.</param>
        /// <returns>Код завершения сетевого процесса.</returns>
        public static int Worker(int pid, string token)
        {
            Guid nonce;
            if (pid <= 0 || !Guid.TryParseExact(token, "N", out nonce))
                return 3;
            using (var pipe = new NamedPipeClientStream(".", Prefix + token, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(12000);
                uint peer;
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out peer) || peer != pid)
                    return 4;
                using (var parent = Process.GetProcessById(pid))
                    if (!string.Equals(parent.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase))
                        return 4;
                if (!SessionProtocol.TryReadSettings(pipe, out var profile, out var plan, out var settings, out var budgets))
                    return 5;

                using (var output = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                {
                    Action<string, string> say = (code, msg) =>
                    {
                        lock (output)
                            output.WriteLine(code + "|" + msg);
                    };
                    var signals = new WorkerSignals();
                    var stop = Task.Run(() => SessionProtocol.ReadStop(pipe, signals.SetBrowser, signals.StopMetered));
                    return RunWorker(profile, plan, settings, budgets, stop, say, signals);
                }
            }
        }

        /// <summary>
        /// Подготовить блокировку и вести сеанс до команды остановки.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="settings">Снимок для управляемого сеанса или отсутствие для старого профиля.</param>
        /// <param name="budgets">Начальное состояние локальных лимитов.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        /// <returns>Ноль при штатной остановке, иначе код сбоя.</returns>
        /// <param name="signals">Сигналы связи с браузером и доступности архива.</param>
        static int RunWorker(Profile profile, TrafficPlan plan, ClientSettings settings, TrafficSeed[] budgets,
            Task<int> stop, Action<string, string> report, WorkerSignals signals)
        {
            bool armed = false;
            try
            {
                using (new Exclusive())
                {
                    if (Guard.Installed())
                    {
                        report("RECOVER", "Действует блокировка. Нажмите «Восстановить сеть».");
                        return 6;
                    }
                    var managed = settings == null ? null : new SessionPlan(settings);
                    var ports = managed == null ? null : new EnginePorts();
                    var ip = managed == null ? CheckConfiguration(profile, plan, report) : null;
                    if (managed != null)
                    {
                        if (Engine.AdapterExists())
                            throw new DisplayError("Адаптер RelativeProxy уже используется.", EventId.AdapterBusy);
                        report("STAGE", "Проверяем настройки подключений…");
                        using (var check = new Engine())
                            check.Start(TunnelConfig.Managed(managed.Servers, managed.Routes, ports), true);
                    }
                    if (stop.IsCompleted)
                    {
                        report("STOPPED", "Подключение отменено.");
                        return 0;
                    }
                    if (managed != null)
                        Guard.ArmManaged();
                    else
                        Guard.Arm(ip, profile.Port);
                    armed = true;
                    if (managed != null)
                        RunManaged(managed, ports, budgets, stop, report, signals);
                    else
                        RunProtected(profile, ip, plan, stop, report);
                    if (stop.Result != SessionProtocol.Stop)
                        return 7;
                    Guard.Remove();
                    armed = false;
                    report("STOPPED", "Туннель отключён. Действуют обычные маршруты Windows.");
                    return 0;
                }
            }
            catch (Exception ex)
            {
                report("TRACE", Diagnostic.FromException(ex).Encode());
                report(armed ? "RECOVER" : "ERROR", SafeMessage(ex));
                return 8;
            }
        }

        /// <summary>
        /// Проверить вход на прокси и запустить туннель при действующей блокировке.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        static void RunProtected(Profile profile, IPAddress ip, TrafficPlan plan, Task<int> stop,
            Action<string, string> report)
        {
            try
            {
                report("GUARD", "Прямой выход закрыт. Проверяем вход на прокси…");
                var timing = stop.IsCompleted ? null : Probe.CheckProxy(profile, ip);
                if (!stop.IsCompleted)
                {
                    report("AUTH", "Вход выполнен. Запускаем виртуальный адаптер…");
                    Forward(profile, ip, plan, timing, stop, report);
                }
            }
            catch (Exception ex)
            {
                if (!stop.IsCompleted)
                {
                    HoldProtectionUntilStop(ex, stop, report);
                }
            }
        }

        /// <summary>
        /// Проверить доступность адаптера, адрес прокси и настройки ядра.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        /// <returns>Зафиксированный на сеанс IP-адрес прокси.</returns>
        static IPAddress CheckConfiguration(Profile profile, TrafficPlan plan, Action<string, string> report)
        {
            if (Engine.AdapterExists())
                throw new DisplayError("Имя RelativeProxy занято сетевым адаптером. Проверьте другие запущенные копии.",
                    EventId.AdapterBusy);
            report("STAGE", "Определяем адрес прокси и проверяем ядро…");
            var clock = Stopwatch.StartNew();
            var ip = Probe.Resolve(profile);
            report("TRACE", new Diagnostic(EventId.ProxyResolved, 0, clock.ElapsedMilliseconds).Encode());
            clock.Restart();
            using (var check = new Engine(report))
                check.Start(profile, ip, true, plan);
            report("TRACE", new Diagnostic(EventId.ConfigChecked, 0, clock.ElapsedMilliseconds).Encode());
            return ip;
        }

        /// <summary>
        /// Контролировать блокировку после сбоя до явного отключения.
        /// </summary>
        /// <param name="error">Ошибка операции.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        static void HoldProtectionUntilStop(Exception error, Task<int> stop, Action<string, string> report)
        {
            // После ошибки блокировка действует до явной команды отключения.
            report("TRACE", Diagnostic.FromException(error).Encode());
            bool? previous = null;
            do
            {
                bool verified;
                try
                {
                    verified = Guard.Protected();
                }
                catch { verified = false; }
                if (verified != previous)
                    report(verified ? "HELD" : "UNSAFE", verified ? SafeMessage(error) : "Нельзя подтвердить блокировку. " +
                        "Проверьте службу BFE и восстановите сеть.");
                previous = verified;
            }
            while (!stop.Wait(5000));
        }

        /// <summary>
        /// Запустить ядро и разрешить трафик по выбранным маршрутам.
        /// </summary>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="timing">Результат измерения TCP при входе на прокси.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        static void Forward(Profile profile, IPAddress ip, TrafficPlan plan, ProxyTiming timing,
            Task<int> stop, Action<string, string> report)
        {
            using (var verified = plan.Split ? Engine.OpenVerified() : null)
            using (var engine = new Engine(report))
            {
                engine.Start(profile, ip, false, plan);
                ulong luid = engine.WaitAdapter(() => stop.IsCompleted);
                if (stop.IsCompleted)
                    return;
                if (!plan.Split)
                    Guard.AllowTunnel(luid);
                using (var lease = plan.Split ? Guard.AllowSplit(luid, ip, profile.Port, Engine.PathToExe) : null)
                    MonitorTunnel(engine, profile, ip, timing, stop, report, luid);
            }
        }

        /// <summary>
        /// Контролировать ядро и фильтры во время фоновых проверок.
        /// </summary>
        /// <param name="engine">Работающий процесс сетевого ядра.</param>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="timing">Результат измерения TCP при входе на прокси.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        static void MonitorTunnel(Engine engine, Profile profile, IPAddress ip, ProxyTiming timing,
            Task<int> stop, Action<string, string> report, ulong luid)
        {
            report("STARTING", "Проверяем маршруты Windows, DNS и TLS через туннель…");
            var watch = Stopwatch.StartNew();
            var status = new ConnectionHealth();
            long probeStarted = 0;
            Task<RouteResult> health = null;
            long nextGuard = 0;
            using (var cancel = new CancellationTokenSource())
            {
                var token = cancel.Token;
                var readings = new ConnectionReadings(timing.Milliseconds,
                    ct => ExitLookup.Run(luid, ct), ct => timing.Measure(ip, profile.Port, ct), token);
                try
                {
                    while (!stop.Wait(200))
                    {
                        if (!engine.Running)
                            throw new DisplayError(engine.Error, EventId.EngineExited);
                        long now = watch.ElapsedMilliseconds;
                        engine.FlushDiagnostics(includeTotals: health != null && health.IsCompleted);
                        if (now >= nextGuard || (health != null && health.IsCompleted))
                        {
                            nextGuard = now + 2500;
                            VerifyProtection(luid);
                        }
                        if (health != null && health.IsCompleted)
                        {
                            var result = health.Status == TaskStatus.RanToCompletion ? health.Result : RouteResult.LocalError;
                            if (!stop.IsCompleted)
                            {
                                PublishHealth(result, status, now, probeStarted, report, readings);
                            }
                            health = null;
                        }
                        if (!stop.IsCompleted)
                            readings.Publish(report);
                        if (health == null && now >= status.NextMs && !stop.IsCompleted)
                        {
                            probeStarted = now;
                            health = Task.Run(() => RouteCheck.Run(luid, token), token);
                        }
                    }
                }
                finally { cancel.Cancel(); }
            }
        }

        /// <summary>
        /// Проверить наличие блокировки и исходного адаптера.
        /// </summary>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        static void VerifyProtection(ulong luid)
        {
            if (!Guard.Protected())
                throw new DisplayError("Фильтры Windows недоступны. Проверьте службу BFE и восстановите сеть.", EventId.WfpUnavailable);
            if (Engine.AdapterLuid() != luid)
                throw new DisplayError("Адаптер TUN недоступен. Требуется повторное подключение.", EventId.AdapterLost);
        }

        /// <summary>
        /// Обновить состояние и передать результаты проверки.
        /// </summary>
        /// <param name="result">Результат проверки.</param>
        /// <param name="status">Планировщик проверок.</param>
        /// <param name="now">Текущее время сеанса в миллисекундах.</param>
        /// <param name="probeStarted">Начало проверки в миллисекундах.</param>
        /// <param name="report">Получатель сообщений.</param>
        /// <param name="readings">Координатор измерений.</param>
        static void PublishHealth(RouteResult result, ConnectionHealth status, long now, long probeStarted,
            Action<string, string> report, ConnectionReadings readings)
        {
            bool changed = status.Record(result, now);
            report("TRACE", Diagnostic.Probe(result, now - probeStarted, status.NextMs - now).Encode());
            if (changed)
                report(status.Code, status.Message);
            readings.Checked(result == RouteResult.Ready);
        }

        /// <summary>
        /// Подготовить пояснение к ошибке без раскрытия технических данных.
        /// </summary>
        /// <param name="ex">Перехваченное исключение.</param>
        /// <returns>Сообщение для пользователя.</returns>
        internal static string SafeMessage(Exception ex)
        {
            if (ex is DisplayError)
                return ex.Message;
            if (ex is Win32Exception windowsError)
                return "Ошибка Windows " + windowsError.NativeErrorCode + ".";
            if (ex is UnauthorizedAccessException)
                return "Windows отказала в доступе. Проверьте права.";
            return "Не удалось выполнить операцию (" + ex.GetType().Name + ").";
        }
    }
}
