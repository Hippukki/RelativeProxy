// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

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
        /// Снять сетевую блокировку после подтверждения.
        /// </summary>
        /// <returns>Ноль при успехе, 2 при отказе пользователя или код ошибки запуска.</returns>
        internal static int Recover()
        {
            if (!WindowsStartup.Admin())
                return RunElevated("--recover");
            if (!Prompt.Ask("Восстановить сеть?", "Relative Proxy снимет свои фильтры. " +
                "Windows снова сможет подключаться к интернету напрямую.",
                "Восстановить сеть"))
                return 2;
            using (new Exclusive())
            {
                Guard.Remove();
                Prompt.Tell("Сеть восстановлена", "Фильтры Relative Proxy сняты. Остальные настройки Windows не изменены.",
                    "Mint");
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
                    throw new DisplayError("Требуется Windows 10 или 11 x64.");
                Environment.CurrentDirectory = Environment.SystemDirectory;
                Guard.ValidateLayout();
                if (worker)
                {
                    int pid;
                    if (!WindowsStartup.Admin() || !int.TryParse(args[1], out pid))
                        return 3;
                    return Session.Worker(pid, args[2]);
                }
                new App().InitializeComponent();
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
                    Prompt.Tell("Не удалось выполнить операцию", DisplayError.SafeMessage(ex), "Rose");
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
            if (!WindowsStartup.Admin())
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
            Prompt.Tell("Правила приняты", "Windows приняла правила для обоих режимов. " +
                "Тестовые изменения отменены. Передача данных через TUN не проверялась.",
                "Mint");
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
            var server = settings.Put(new ProfileSlot(1, "Проверка"), profile);
            settings.Groups.Add(new RouteGroup
            {
                Name = "Сервисы",
                Target = "profile", Reference = server.Id,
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
                Prompt.Tell("Файлы проверены", "Конфигурации ядра, каталог и мост Chrome доступны. " +
                    "Сетевые настройки не менялись. Туннель и блокировка проверяются при подключении.", "Mint");
            return 0;
        }

        /// <summary>
        /// Освободить данные до разрешения повторного запуска. Диспетчер WPF уже остановлен.
        /// </summary>
        /// <returns>Ноль только после полной очистки.</returns>
        private static int ResetDesktop()
        {
            string message;
            try
            {
                var failed = DesktopReset.Run();
                if (failed.Length == 0)
                {
                    MessageBox.Show("Данные Desktop удалены. Откройте приложение, чтобы настроить его заново.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return 0;
                }
                message = "Часть данных осталась. Проверьте разделы «" + string.Join("», «", failed) + "».";
            }
            catch (Exception)
            {
                message = "Не удалось выполнить сброс. Проверьте доступ к хранилищу Windows и закройте другие копии клиента.";
            }
            MessageBox.Show(message + " Затем снова откройте настройки и повторите сброс.",
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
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
                bool reset;
                var journal = new Journal(Journal.DefaultDirectory());
                using (journal)
                {
                    journal.Add(EventId.AppStart);
                    try
                    {
                        // Локальное подтверждение использует окно WPF. В отдельном процессе ждать UAC можно в фоне.
                        var connection = new ConnectionService(TrafficStorage.Archive, journal, () => new Session(),
                            () => WindowsStartup.Admin() ? Task.FromResult(Recover()) : Task.Run(Recover));
                        var preferences = new ProtectedFile("preferences.dpapi");
                        using var model = new MainViewModel(UserSettings.Store, connection, CatalogStore.Local,
                            UserSettings.SubscriptionKey, journal, new DesktopPreferences(preferences.Read, preferences.Write));
                        var window = new MainWindow(model);
                        Application.Current.MainWindow = window;
                        window.StartDesktop(minimized, wake);
                        Application.Current.Run();
                        reset = model.ResetOnExit;
                    }
                    catch (Exception ex)
                    {
                        journal.Error(ex);
                        throw;
                    }
                    finally { journal.Add(EventId.AppExit); }
                }
                if (reset)
                {
                    if (journal.Closed) return ResetDesktop();
                    MessageBox.Show("Сброс отменён. Журнал ещё занят. Откройте приложение и повторите сброс.",
                        Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return 1;
                }
            }
            return 0;
        }
    }
}
