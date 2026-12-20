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
        const byte Stop = 0x44;
        readonly object sync = new object();
        NamedPipeServerStream channel;
        bool requested;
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
            channel.WriteByte(Stop);
            channel.Flush();
        }
        public void Disconnect()
        {
            lock (sync)
            {
                if (requested)
                    return;
                requested = true;
                if (channel != null)
                    try
                    {
                        SendStop(channel);
                    }
                    catch (IOException) { }
            }
        }
        public void Run(Profile p, TrafficPlan plan, Action<string, string> report)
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
                using (var proc = Elevate("--worker " + Process.GetCurrentProcess().Id + " " + token))
                {
                    if (proc == null)
                        throw new DisplayError("Windows не запустила сетевой процесс.", EventId.WorkerStartFailed);
                    var sw = Stopwatch.StartNew();
                    while (!ready.AsyncWaitHandle.WaitOne(100))
                        if (proc.HasExited || sw.ElapsedMilliseconds > 18000)
                            throw new DisplayError("Сетевой процесс не вышел на связь.", EventId.WorkerNotReady);
                    pipe.EndWaitForConnection(ready);
                    uint peer;
                    if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out peer) || peer != proc.Id || proc.HasExited)
                        throw new DisplayError("Не удалось подтвердить процесс. Пароль не передан.", EventId.WorkerUnverified);
                    var packet = p.Encode();
                    try
                    {
                        using (var writer = new BinaryWriter(pipe, Encoding.UTF8, true))
                        {
                            writer.Write(packet.Length);
                            writer.Write(packet);
                            byte[] routes = plan.Encode();
                            writer.Write(routes.Length);
                            writer.Write(routes);
                            writer.Flush();
                        }
                    }
                    finally { Array.Clear(packet, 0, packet.Length); }
                    lock (sync)
                    {
                        channel = pipe;
                        if (requested)
                            SendStop(pipe);
                    }
                    try
                    {
                        bool ended = false;
                        using (var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 2048, true))
                        {
                            string s;
                            while ((s = reader.ReadLine()) != null)
                            {
                                int i = s.IndexOf('|');
                                if (i < 0)
                                    continue;
                                string kind = s.Substring(0, i);
                                report(kind, s.Substring(i + 1));
                                if (kind == "STOPPED" || kind == "ERROR" || kind == "RECOVER")
                                    ended = true;
                            }
                        }
                        if (!ended)
                            throw new IOException("Worker stopped");
                        proc.WaitForExit(3000);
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
                Profile p;
                TrafficPlan plan;
                using (var input = new BinaryReader(pipe, Encoding.UTF8, true))
                {
                    int length = input.ReadInt32();
                    if (length < 1 || length > 6000)
                        return 5;
                    byte[] data = input.ReadBytes(length);
                    try
                    {
                        if (data.Length != length)
                            return 5;
                        p = Profile.Decode(data);
                    }
                    finally { Array.Clear(data, 0, data.Length); }
                    int rulesLength = input.ReadInt32();
                    if (rulesLength < 6 || rulesLength > TrafficPlan.MaxBytes)
                        return 5;
                    var routes = input.ReadBytes(rulesLength);
                    if (routes.Length != rulesLength)
                        return 5;
                    plan = TrafficPlan.Decode(routes);
                }
                using (var output = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                {
                    Action<string, string> say = (code, msg) => output.WriteLine(code + "|" + msg);
                    var stop = Task.Run(() => { try { return pipe.ReadByte(); } catch { return -1; } });
                    bool armed = false;
                    try
                    {
                        using (new Exclusive())
                        {
                            if (Guard.Installed())
                            {
                                say("RECOVER", "Действует блокировка. Нажмите «Восстановить сеть».");
                                return 6;
                            }
                            if (Engine.AdapterExists())
                                throw new DisplayError("Имя RelativeProxy занято сетевым адаптером. Проверьте другие запущенные копии.", EventId.AdapterBusy);
                            say("STAGE", "Определяем адрес прокси и проверяем ядро…");
                            var clock = Stopwatch.StartNew();
                            var ip = p.Resolve();
                            say("TRACE", new Diagnostic(EventId.ProxyResolved, 0, clock.ElapsedMilliseconds).Encode());
                            clock.Restart();
                            using (var check = new Engine())
                                check.Start(p, ip, true, plan);
                            say("TRACE", new Diagnostic(EventId.ConfigChecked, 0, clock.ElapsedMilliseconds).Encode());
                            if (stop.IsCompleted)
                            {
                                say("STOPPED", "Подключение отменено.");
                                return 0;
                            }
                            Guard.Arm(ip, p.Port);
                            armed = true;
                            try
                            {
                                say("GUARD", "Прямой выход закрыт. Проверяем вход на прокси…");
                                var timing = stop.IsCompleted ? null : Probe.CheckProxy(p, ip);
                                if (!stop.IsCompleted)
                                {
                                    say("AUTH", "Вход выполнен. Запускаем виртуальный адаптер…");
                                    Forward(p, ip, plan, timing, stop, say);
                                }
                            }
                            catch (Exception ex)
                            {
                                if (!stop.IsCompleted)
                                {
                                    // Never use a crash or a failed login as permission to unlock.
                                    say("TRACE", Diagnostic.FromException(ex).Encode());
                                    bool? last = null;
                                    do
                                    {
                                        bool verified;
                                        try
                                        {
                                            verified = Guard.Protected();
                                        }
                                        catch { verified = false; }
                                        if (verified != last)
                                            say(verified ? "HELD" : "UNSAFE", verified ? SafeMessage(ex) : "Нельзя подтвердить блокировку. Проверьте службу BFE и восстановите сеть.");
                                        last = verified;
                                    }
                                    while (!stop.Wait(5000));
                                }
                            }
                            if (stop.Result != Stop)
                                return 7;
                            Guard.Remove();
                            armed = false;
                            say("STOPPED", "Туннель отключён. Действуют обычные маршруты Windows.");
                            return 0;
                        }
                    }
                    catch (Exception ex)
                    {
                        say("TRACE", Diagnostic.FromException(ex).Encode());
                        say(armed ? "RECOVER" : "ERROR", SafeMessage(ex));
                        return 8;
                    }
                }
            }
        }
        static void Forward(Profile p, IPAddress ip, TrafficPlan plan, ProxyTiming timing, Task<int> stop, Action<string, string> say)
        {
            using (var verified = plan.Split ? Engine.OpenVerified() : null)
            using (var engine = new Engine())
            {
                engine.Start(p, ip, false, plan);
                ulong luid = engine.WaitAdapter(() => stop.IsCompleted);
                if (stop.IsCompleted)
                    return;
                if (!plan.Split)
                    Guard.AllowTunnel(luid);
                using (var lease = plan.Split ? Guard.AllowSplit(luid, ip, p.Port, Engine.PathToExe) : null)
                    MonitorTunnel(engine, p, ip, timing, stop, say, luid);
            }
        }
        static void MonitorTunnel(Engine engine, Profile p, IPAddress ip, ProxyTiming timing, Task<int> stop, Action<string, string> say, ulong luid)
        {
            say("STARTING", "Проверяем маршруты Windows, DNS и TLS через туннель…");
            var watch = Stopwatch.StartNew();
            var status = new ConnectionHealth();
            long probeStarted = 0;
            Task<RouteResult> health = null;
            long nextGuard = 0;
            using (var cancel = new CancellationTokenSource())
            {
                var token = cancel.Token;
                var readings = new ConnectionReadings(timing.Milliseconds,
                    ct => ExitLookup.Run(luid, ct), ct => timing.Measure(ip, p.Port, ct), token);
                try
                {
                    while (!stop.Wait(200))
                    {
                        if (!engine.Running)
                            throw new DisplayError(engine.Error, EventId.EngineExited);
                        long now = watch.ElapsedMilliseconds;
                        if (engine.Failures.TryRead(now, out var report))
                            say("TRACE", report.Encode());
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
                                say("TRACE", Diagnostic.Probe(result, now - probeStarted, status.NextMs - now).Encode());
                                if (changed)
                                    say(status.Code, status.Message);
                                readings.Checked(result == RouteResult.Ready);
                            }
                            health = null;
                        }
                        if (!stop.IsCompleted)
                            readings.Publish(say);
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
