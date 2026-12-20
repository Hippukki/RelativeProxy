using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RelativeProxy
{
    internal sealed class Engine : IDisposable
    {
        public const string Version = "1.14.10";
        const string ExpectedSha = "60b7336156e510111d69ebe58a82d3cef4f96450ee1c4aa65927bd2c4bf4f663";
        internal static string PathToExe
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine", "sing-box.exe");
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int type, IntPtr info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        IntPtr job;
        Process process;
        volatile string failure;
        internal readonly ConnectFailures Failures = new ConnectFailures();
        readonly NetworkTrace trace;
        readonly Action<string, string> report;

        public Engine(Action<string, string> report = null)
        {
            this.report = report;
            if (report != null)
                trace = new NetworkTrace();
        }

        public void FlushDiagnostics()
        {
            trace?.Flush(report);
        }

        public string Error
        {
            get
            {
                return failure ?? "Ядро остановилось. Проверьте поддержку Wintun и права администратора.";
            }
        }

        public bool Running
        {
            get
            {
                return process != null && !process.HasExited;
            }
        }

        public static FileStream OpenVerified()
        {
            if (!File.Exists(PathToExe))
                throw new DisplayError("Нет engine\\sing-box.exe. Распакуйте архив целиком.", EventId.EngineMissing);
            var file = new FileStream(PathToExe, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                string hash;
                using (var h = SHA256.Create())
                    hash = BitConverter.ToString(h.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                if (hash != ExpectedSha)
                    throw new DisplayError("Контрольная сумма ядра не совпадает. Запуск отменён.", EventId.EngineHashMismatch);
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        // Give the engine a private job before providing the configuration. It cannot
        // start a tunnel before EOF on stdin. The last handle is owned by the worker.
        public void Start(Profile profile, IPAddress ip, bool check = false, TrafficPlan plan = null)
        {
            byte[] data = TunnelConfig.Build(profile, ip, plan);
            try
            {
                CreateWorkerJob();
                var child = new Process { StartInfo = StartInfo(check) };
                child.ErrorDataReceived += OnLine;
                child.OutputDataReceived += OnLine;
                using (OpenVerified())
                {
                    if (!child.Start())
                        throw new DisplayError("Не удалось запустить сетевое ядро.", EventId.EngineStartFailed);
                    process = child;
                }
                if (!AssignProcessToJobObject(job, child.Handle))
                    throw new Win32Exception();
                child.BeginErrorReadLine();
                child.BeginOutputReadLine();
                using (var stream = child.StandardInput.BaseStream)
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush();
                }
                if (check && (!child.WaitForExit(15000) || child.ExitCode != 0))
                    throw new DisplayError("Ядро отклонило конфигурацию.", EventId.EngineConfigFailed);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { Array.Clear(data, 0, data.Length); }
        }

        void CreateWorkerJob()
        {
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                throw new Win32Exception();
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64, LimitFlags at offset 16.
            var info = Marshal.AllocHGlobal(144);
            try
            {
                Marshal.Copy(new byte[144], 0, info, 144);
                Marshal.WriteInt32(info, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(job, 9, info, 144))
                    throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(info); }
        }

        static ProcessStartInfo StartInfo(bool check)
        {
            var startInfo = new ProcessStartInfo(PathToExe, (check ? "check" : "run") + " --disable-color -c stdin")
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            startInfo.EnvironmentVariables["PATH"] = Environment.SystemDirectory + ";" + Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            startInfo.EnvironmentVariables["NO_COLOR"] = "1";
            return startInfo;
        }

        void OnLine(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Data))
                return;
            // Only parsed error records leave this process. Never forward the source line.
            trace?.Observe(e.Data);
            if (e.Data.StartsWith("DEBUG[", StringComparison.Ordinal) || e.Data.StartsWith("INFO[", StringComparison.Ordinal))
                return;
            Failures.Observe(e.Data);
            var text = e.Data.ToLowerInvariant();
            if (text.Contains("x509:"))
                failure = "Проверьте сертификат и доменное имя HTTPS-прокси.";
            else if (text.Contains("407 proxy"))
                failure = "Прокси отклонил логин или пароль.";
            else if (text.Contains("fatal") && text.Contains("tun"))
                failure = "Не удалось создать TUN. Проверьте права и другие VPN.";
            else if (text.Contains("decode config"))
                failure = "Ошибка формата настроек ядра.";
        }

        public static bool AdapterExists()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name.Equals(TunnelConfig.Adapter, StringComparison.OrdinalIgnoreCase));
        }

        public static ulong AdapterLuid()
        {
            var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.Name == TunnelConfig.Adapter && x.OperationalStatus == OperationalStatus.Up);
            if (n == null)
                return 0;
            var ips = n.GetIPProperties().UnicastAddresses.Select(ip => ip.Address).ToArray();
            if (!ips.Contains(IPAddress.Parse(TunnelConfig.V4)) || !ips.Contains(IPAddress.Parse(TunnelConfig.V6)))
                return 0;
            ulong luid;
            return Guard.ConvertInterfaceAliasToLuid(TunnelConfig.Adapter, out luid) == 0 ? luid : 0;
        }

        public ulong WaitAdapter(Func<bool> cancelled)
        {
            var start = Stopwatch.StartNew();
            while (start.ElapsedMilliseconds < 25000)
            {
                if (cancelled())
                    return 0;
                if (!Running)
                    throw new DisplayError(Error, EventId.EngineExited);
                try
                {
                    var luid = AdapterLuid();
                    if (luid != 0)
                        return luid;
                }
                catch (NetworkInformationException) { }
                Thread.Sleep(180);
            }
            throw new DisplayError("Интерфейс TUN не появился. Проверьте Wintun и поддержку IPv6.", EventId.AdapterTimedOut);
        }

        public void Dispose()
        {
            if (job != IntPtr.Zero)
            {
                CloseHandle(job);
                job = IntPtr.Zero;
            }
            if (process == null)
                return;
            try
            {
                if (!process.WaitForExit(2500))
                {
                    process.Kill();
                    if (!process.WaitForExit(3500))
                        throw new DisplayError("Не удалось остановить ядро. Перезагрузите Windows.", EventId.EngineStopFailed);
                }
                // Drain asynchronous stdout/stderr callbacks after the child has exited.
                process.WaitForExit();
            }
            finally
            {
                process.Dispose();
                process = null;
                FlushDiagnostics();
            }
        }
    }
}
