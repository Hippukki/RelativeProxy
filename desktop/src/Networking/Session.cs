using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace RelativeProxy
{
    internal sealed class Exclusive : IDisposable
    {
        readonly Mutex gate;
        public Exclusive()
        {
            gate = new Mutex(false, @"Global\RelativeProxy-894d411c-389f-4f89-9308-62cc4cce5905");
            try
            {
                if (!gate.WaitOne(0))
                    throw new DisplayError("Туннель уже используется. Отключите его в работающей копии.", EventId.AlreadyRunning);
            }
            catch (AbandonedMutexException) { }
        }

        public void Dispose()
        {
            gate.ReleaseMutex();
            gate.Dispose();
        }
    }

    // One instance of the same executable runs elevated for a single session.
    // The UI owns the pipe. Both peers verify the OS-reported peer PID.
    internal sealed class Session
    {
        internal static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        const string Prefix = "RelativeProxy-";
        readonly object sync = new object();
        NamedPipeServerStream channel;
        bool stopRequested;
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);

        public static Process Elevate(string arguments)
        {
            return Process.Start(new ProcessStartInfo(Exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory
            });
        }

        static void SendStop(Stream channel)
        {
            channel.WriteByte(SessionProtocol.Stop);
            channel.Flush();
        }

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

        public void Run(Profile profile, TrafficPlan plan, Action<string, string> report)
        {
            string token = Guid.NewGuid().ToString("N");
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            using (var pipe = new NamedPipeServerStream(Prefix + token, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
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
                    SessionProtocol.WriteSettings(pipe, profile, plan);
                    lock (sync)
                    {
                        channel = pipe;
                        if (stopRequested)
                            SendStop(pipe);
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

        public static int Worker(int pid, string token)
        {
            Guid nonce;
            if (pid <= 0 || !Guid.TryParseExact(token, "N", out nonce))
                return 3;
            using (var pipe = new NamedPipeClientStream(".", Prefix + token, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(12000);
                uint peer;
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out peer) || peer != pid)
                    return 4;
                using (var parent = Process.GetProcessById(pid))
                    if (!string.Equals(parent.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase))
                        return 4;
                if (!SessionProtocol.TryReadSettings(pipe, out var profile, out var plan))
                    return 5;

                using (var output = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                {
                    Action<string, string> say = (code, msg) => output.WriteLine(code + "|" + msg);
                    var stop = Task.Run(() => SessionProtocol.ReadStop(pipe));
                    return RunWorker(profile, plan, stop, say);
                }
            }
        }

        static int RunWorker(Profile profile, TrafficPlan plan, Task<int> stop, Action<string, string> report)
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
                    var ip = CheckConfiguration(profile, plan, report);
                    if (stop.IsCompleted)
                    {
                        report("STOPPED", "Подключение отменено.");
                        return 0;
                    }
                    Guard.Arm(ip, profile.Port);
                    armed = true;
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

        static IPAddress CheckConfiguration(Profile profile, TrafficPlan plan, Action<string, string> report)
        {
            if (Engine.AdapterExists())
                throw new DisplayError("Имя RelativeProxy занято сетевым адаптером. Проверьте другие запущенные копии.", EventId.AdapterBusy);
            report("STAGE", "Определяем адрес прокси и проверяем ядро…");
            var clock = Stopwatch.StartNew();
            var ip = profile.Resolve();
            report("TRACE", new Diagnostic(EventId.ProxyResolved, 0, clock.ElapsedMilliseconds).Encode());
            clock.Restart();
            using (var check = new Engine(report))
                check.Start(profile, ip, true, plan);
            report("TRACE", new Diagnostic(EventId.ConfigChecked, 0, clock.ElapsedMilliseconds).Encode());
            return ip;
        }

        static void HoldProtectionUntilStop(Exception error, Task<int> stop, Action<string, string> report)
        {
            // Never use a crash or a failed login as permission to unlock.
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
                    report(verified ? "HELD" : "UNSAFE", verified ? SafeMessage(error) : "Нельзя подтвердить блокировку. Проверьте службу BFE и восстановите сеть.");
                previous = verified;
            }
            while (!stop.Wait(5000));
        }

        static void Forward(Profile profile, IPAddress ip, TrafficPlan plan, ProxyTiming timing, Task<int> stop, Action<string, string> report)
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

        static void MonitorTunnel(Engine engine, Profile profile, IPAddress ip, ProxyTiming timing, Task<int> stop, Action<string, string> report, ulong luid)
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
                        if (engine.Failures.TryRead(now, out var failure))
                            report("TRACE", failure.Encode());
                        engine.FlushDiagnostics();
                        if (now >= nextGuard || (health != null && health.IsCompleted))
                        {
                            nextGuard = now + 2500;
                            if (!Guard.Protected())
                                throw new DisplayError("Фильтры Windows недоступны. Проверьте службу BFE и восстановите сеть.", EventId.WfpUnavailable);
                            if (Engine.AdapterLuid() != luid)
                                throw new DisplayError("Адаптер TUN недоступен. Требуется повторное подключение.", EventId.AdapterLost);
                        }
                        if (health != null && health.IsCompleted)
                        {
                            var result = health.Status == TaskStatus.RanToCompletion ? health.Result : RouteResult.LocalError;
                            if (!stop.IsCompleted)
                            {
                                bool changed = status.Record(result, now);
                                report("TRACE", Diagnostic.Probe(result, now - probeStarted, status.NextMs - now).Encode());
                                if (changed)
                                    report(status.Code, status.Message);
                                readings.Checked(result == RouteResult.Ready);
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

        internal static string SafeMessage(Exception ex)
        {
            if (ex is DisplayError)
                return ex.Message;
            if (ex is Win32Exception w)
                return "Ошибка Windows " + w.NativeErrorCode + ".";
            if (ex is UnauthorizedAccessException)
                return "Windows отказала в доступе. Проверьте права.";
            return "Не удалось выполнить операцию (" + ex.GetType().Name + ").";
        }
    }
}
