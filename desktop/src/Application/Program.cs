// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Relative Proxy Desktop")]
[assembly: AssemblyDescription("Клиент прокси и VPN для Windows с маршрутизацией сервисов, приложений и сайтов")]
[assembly: AssemblyProduct("Relative Proxy Desktop")]
[assembly: AssemblyCopyright("Copyright (C) 2026 Hippukki")]
[assembly: AssemblyVersion("0.8.0.0")]
[assembly: AssemblyFileVersion("0.8.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace RelativeProxy
{
    /// <summary>
    /// Точка входа Windows-клиента и его сетевого процесса.
    /// </summary>
    internal static class Program
    {
        /// <summary>
        /// Заголовок приложения.
        /// </summary>
        public const string Title = "Relative Proxy Desktop";

        /// <summary>
        /// Раздел автозагрузки текущего пользователя.
        /// </summary>
        const string AutoRun = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>
        /// Имя записи Relative Proxy в автозагрузке.
        /// </summary>
        const string AutoKey = "RelativeProxyDesktop";

        /// <summary>
        /// Команда запуска в области уведомлений.
        /// </summary>
        static string AutoCommand
        {
            get
            {
                return "\"" + Session.Exe + "\" --tray";
            }
        }

        /// <summary>
        /// Управление запуском клиента при входе пользователя.
        /// </summary>
        /// <value>Истина, если команда автозапуска ведёт к текущей установке.</value>
        public static bool Auto
        {
            get
            {
                using (var registration = Registry.CurrentUser.OpenSubKey(AutoRun))
                    return string.Equals(registration?.GetValue(AutoKey) as string, AutoCommand, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var registration = Registry.CurrentUser.CreateSubKey(AutoRun))
                {
                    if (value)
                        registration.SetValue(AutoKey, AutoCommand, RegistryValueKind.String);
                    else
                        registration.DeleteValue(AutoKey, false);
                }
            }
        }

        /// <summary>
        /// Проверить права текущего процесса.
        /// </summary>
        /// <returns>Истина при наличии прав администратора.</returns>
        internal static bool Admin()
        {
            using (var me = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>
        /// Снять сетевую блокировку после подтверждения.
        /// </summary>
        /// <returns>Ноль при успехе, 2 при отказе пользователя или код ошибки запуска.</returns>
        internal static int Recover()
        {
            if (!Admin())
                return RunElevated("--recover");
            if (!Prompt.Ask(null, "Восстановить сеть?", "Relative Proxy снимет свои фильтры. " +
                "Windows снова сможет подключаться к интернету напрямую.",
                "Восстановить сеть"))
                return 2;
            using (new Exclusive())
            {
                Guard.Remove();
                Prompt.Tell(null, "Сеть восстановлена", "Фильтры Relative Proxy сняты. Остальные настройки Windows не изменены.",
                    Notice.Success);
            }
            return 0;
        }

        /// <summary>
        /// Выбрать режим запуска и передать ему управление.
        /// </summary>
        /// <param name="args">Аргументы командной строки.</param>
        /// <returns>Код завершения выбранного режима.</returns>
        [STAThread]
        static int Main(string[] args)
        {
            bool worker = args.Length == 3 && args[0] == "--worker";
            bool verifyPackage = args.Length == 1 && args[0] == "--verify-package";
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
                if (args.Length > 1)
                    return 2;

                switch (args.Length == 0 ? null : args[0])
                {
                    case "--recover":
                        return Recover();
                    case "--check-guard":
                        return CheckGuard();
                    case "--check":
                    case "--verify-package":
                        return CheckFiles(!verifyPackage);
                    case "--tray":
                        return RunDesktop(true);
                    case null:
                        return RunDesktop(false);
                    default:
                        return 2;
                }
            }
            catch (Exception ex)
            {
                if (!worker && !verifyPackage && !(ex is Win32Exception windowsError && windowsError.NativeErrorCode == 1223))
                    Prompt.Tell(null, "Не удалось выполнить операцию", Session.SafeMessage(ex), Notice.Error);
                return 1;
            }
        }

        /// <summary>
        /// Запустить служебную команду от имени администратора.
        /// </summary>
        /// <param name="command">Ключ режима запуска.</param>
        /// <returns>Код завершения процесса либо 1 при неудачном запуске.</returns>
        static int RunElevated(string command)
        {
            using (var proc = Session.Elevate(command))
            {
                if (proc == null)
                    return 1;
                proc.WaitForExit();
                return proc.ExitCode;
            }
        }

        /// <summary>
        /// Проверить оба набора фильтров с откатом изменений.
        /// </summary>
        /// <returns>Код завершения проверки WFP.</returns>
        static int CheckGuard()
        {
            if (!Admin())
                return RunElevated("--check-guard");

            using (new Exclusive())
            {
                ulong sample = 0;
                foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    if (Guard.ConvertInterfaceAliasToLuid(adapter.Name, out sample) == 0 && sample != 0)
                        break;
                if (sample == 0)
                    throw new DisplayError("Нет интерфейса для проверки.");
                Guard.CheckRules(sample);
                using (Engine.OpenVerified())
                    Guard.CheckSplit(sample, Engine.PathToExe);
            }
            Prompt.Tell(null, "Правила приняты", "Windows приняла правила для обоих режимов. " +
                "Тестовые изменения отменены. Передача данных через TUN не проверялась.",
                Notice.Success);
            return 0;
        }

        /// <summary>
        /// Проверить прежние конфигурации, каталог, мост и управляемую сессию без открытия туннеля.
        /// </summary>
        /// <param name="notify">Показать результат пользователю при запуске через CheckFiles.cmd.</param>
        /// <returns>Ноль после успешной проверки.</returns>
        static int CheckFiles(bool notify)
        {
            var profile = new Profile("https", "proxy.example", "8443", "test", "test");
            using (var engine = new Engine())
                engine.Start(profile, IPAddress.Parse("192.0.2.17"), true);
            using (var engine = new Engine())
                engine.Start(profile, IPAddress.Parse("192.0.2.17"), true, TrafficPlan.Sample());
            var settings = new ClientSettings { Rest = RouteGroup.Default(false) };
            settings.Put(new ProfileSlot(1, "Проверка"), profile);
            settings.Groups.Add(new RouteGroup
            {
                Name = "Сервисы",
                Target = "active",
                Items = { new RouteMember("service", "youtube"), new RouteMember("service", "twitch") }
            });
            settings.Catalog = CatalogDirectory.Seed.Value.Pin(settings);
            var session = new SessionPlan(settings);
            var ports = new EnginePorts();
            using (var engine = new Engine())
            using (var api = new EngineControl(ports.Api, ports.ApiSecret))
                engine.Start(TunnelConfig.Managed(session.Servers, session.Routes, ports), true);
            new BrowserProjection(session);
            ChromeRegion.CheckFiles();
            if (notify)
                Prompt.Tell(null, "Файлы проверены", "Конфигурации ядра, каталог и мост Chrome доступны. " +
                    "Сетевые настройки не менялись. Туннель и блокировка проверяются при подключении.", Notice.Success);
            return 0;
        }

        /// <summary>
        /// Открыть главное окно или активировать ранее запущенный клиент.
        /// </summary>
        /// <param name="minimized">Признак запуска в области уведомлений.</param>
        /// <returns>Ноль при штатном завершении.</returns>
        static int RunDesktop(bool minimized)
        {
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
                        using (var window = new MainWindow(minimized, wake, journal) { CheckCatalog = true })
                        {
                            window.StartDesktop();
                            Application.Run(window);
                        }
                    }
                    catch (Exception ex)
                    {
                        journal.Error(ex);
                        throw;
                    }
                    finally { journal.Add(EventId.AppExit); }
                }
            }
            return 0;
        }
    }
}
