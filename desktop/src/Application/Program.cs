using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Relative Proxy Desktop")]
[assembly: AssemblyDescription("HTTP- и HTTPS-прокси для Windows с маршрутизацией по приложениям и сайтам")]
[assembly: AssemblyProduct("Relative Proxy Desktop")]
[assembly: AssemblyVersion("0.6.2.0")]
[assembly: AssemblyFileVersion("0.6.2.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace RelativeProxy
{
    internal static class Program
    {
        public const string Title = "Relative Proxy Desktop";
        const string AutoRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AutoKey = "RelativeProxyDesktop";
        static string AutoCommand
        {
            get
            {
                return "\"" + Session.Exe + "\" --tray";
            }
        }
        public static bool Auto
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AutoRun))
                    return string.Equals(k?.GetValue(AutoKey) as string, AutoCommand, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(AutoRun))
                {
                    if (value)
                        k.SetValue(AutoKey, AutoCommand, RegistryValueKind.String);
                    else
                        k.DeleteValue(AutoKey, false);
                }
            }
        }
        internal static bool Admin()
        {
            using (var me = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
        }
        internal static int Recover()
        {
            if (!Admin())
            {
                using (var proc = Session.Elevate("--recover"))
                {
                    if (proc == null)
                        return 1;
                    proc.WaitForExit();
                    return proc.ExitCode;
                }
            }
            if (!Prompt.Ask(null, "Восстановить сеть?", "Relative Proxy снимет свои фильтры. Windows снова сможет подключаться к интернету напрямую.", "Восстановить сеть"))
                return 2;
            using (new Exclusive())
            {
                Guard.Remove();
                Prompt.Tell(null, "Сеть восстановлена", "Фильтры Relative Proxy сняты. Остальные настройки Windows не изменены.", Notice.Success);
            }
            return 0;
        }
        [STAThread]
        static int Main(string[] args)
        {
            bool worker = args.Length == 3 && args[0] == "--worker";
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT || Environment.OSVersion.Version.Major < 10 || IntPtr.Size != 8)
                    throw new DisplayError("Требуется Windows 10 или 11 x64 с .NET Framework 4.8.");
                Environment.CurrentDirectory = Environment.SystemDirectory;
                Guard.ValidateLayout();
                if (worker)
                {
                    int pid;
                    if (!Admin() || !int.TryParse(args[1], out pid))
                        return 3;
                    return Session.Worker(pid, args[2]);
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (args.Length == 1 && args[0] == "--recover")
                    return Recover();
                if (args.Length == 1 && args[0] == "--check-guard")
                {
                    if (!Admin())
                    {
                        using (var child = Session.Elevate("--check-guard"))
                        {
                            if (child == null)
                                return 1;
                            child.WaitForExit();
                            return child.ExitCode;
                        }
                    }
                    using (new Exclusive())
                    {
                        ulong sample = 0;
                        foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                            if (Guard.ConvertInterfaceAliasToLuid(n.Name, out sample) == 0 && sample != 0)
                                break;
                        if (sample == 0)
                            throw new DisplayError("Нет интерфейса для проверки.");
                        Guard.CheckRules(sample);
                        using (Engine.OpenVerified())
                            Guard.CheckSplit(sample, Engine.PathToExe);
                    }
                    Prompt.Tell(null, "Правила приняты", "Windows приняла правила для обоих режимов. Тестовые изменения отменены. Передача данных через TUN не проверялась.", Notice.Success);
                    return 0;
                }
                if (args.Length == 1 && args[0] == "--check")
                {
                    var p = new Profile("https", "proxy.example", "8443", "test", "test");
                    using (var engine = new Engine())
                        engine.Start(p, IPAddress.Parse("192.0.2.17"), true);
                    using (var engine = new Engine())
                        engine.Start(p, IPAddress.Parse("192.0.2.17"), true, TrafficPlan.Sample());
                    Prompt.Tell(null, "Файлы проверены", "Ядро и конфигурация прошли проверку. Сетевые настройки не изменились. Туннель и блокировка проверяются при подключении.", Notice.Success);
                    return 0;
                }
                if (args.Length > 1 || (args.Length == 1 && args[0] != "--tray"))
                    return 2;
                bool first;
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\RelativeProxy-UI-8B39ECC9", out first))
                {
                    if (!first)
                    {
                        wake.Set();
                        return 0;
                    }
                    using (var journal = new Journal(Journal.DefaultDirectory()))
                    {
                        journal.Add(EventId.AppStart);
                        try
                        {
                            using (var window = new MainWindow(args.Length == 1, wake, journal))
                                Application.Run(window);
                        }
                        catch (Exception ex) { journal.Error(ex); throw; }
                        finally { journal.Add(EventId.AppExit); }
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!worker && !(ex is Win32Exception w && w.NativeErrorCode == 1223))
                    Prompt.Tell(null, "Не удалось выполнить операцию", Session.SafeMessage(ex), Notice.Error);
                return 1;
            }
        }
    }
}
