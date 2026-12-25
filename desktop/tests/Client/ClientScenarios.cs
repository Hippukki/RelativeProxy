// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Сценарии навигации и отрисовки настоящего главного окна без системных служб.
    /// </summary>
    internal static class ClientScenarios
    {
        /// <summary>
        /// Собрать вымышленные серверы и назначения для трёх независимых выходов.
        /// </summary>
        /// <returns>Конфигурация демонстрации.</returns>
        static ClientSettings Example()
        {
            var data = new ClientSettings { Rest = RouteGroup.Default(false), ActiveId = "paid" };
            data.Connections.Add(new ConnectionRecord
            {
                Id = "de", Name = "Франкфурт", Country = "DE", Favorite = true,
                Server = new ServerSpec("hysteria2", "de.example", 443, "fixture")
            });
            data.Connections.Add(new ConnectionRecord
            {
                Id = "fi", Name = "Хельсинки", Country = "FI",
                Server = new ServerSpec("hysteria2", "fi.example", 443, "fixture")
            });
            data.Connections.Add(new ConnectionRecord
            {
                Id = "paid", Name = "Рабочий", Slot = 1, Country = "NL",
                Server = new ServerSpec("https", "paid.example", 443, "fixture", "demo")
            });
            data.Pools.Add(new ServerPool { Id = "europe", Name = "Европа", Members = { "de", "fi" } });
            data.Groups.Add(new RouteGroup
            {
                Id = "video", Name = "Видео", Target = "pool", Reference = "europe",
                Items = { new RouteMember("service", "youtube"), new RouteMember("service", "twitch") }
            });
            data.Groups.Add(new RouteGroup
            {
                Id = "work", Name = "Работа", Target = "profile", Reference = "paid",
                Items = { new RouteMember("service", "chatgpt"), new RouteMember("service", "codex") }
            });
            data.Groups.Add(new RouteGroup
            {
                Id = "bank", Name = "Банк", Target = "direct", AlwaysDirect = true,
                Items = { new RouteMember("windows", "bank.exe") }
            });
            data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 10000000000, Day = 1 });
            data.Validate();
            return data;
        }

        /// <summary>
        /// Отрисовать окна без запуска реального туннеля, записи профилей и регистрации расширения.
        /// </summary>
        /// <param name="args">Необязательный каталог для снимков с вымышленными данными.</param>
        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--probe")
                    DirectExitCheck.Run();
                else
                    RunScenarios(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.ExitCode = 1;
            }
        }

        /// <summary>
        /// Запустить все сценарии на потоке интерфейса с исключениями вместо диалогов Windows.
        /// </summary>
        /// <param name="args">Необязательный каталог вымышленных снимков.</param>
        static void RunScenarios(string[] args)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = args.Length == 1 ? Path.GetFullPath(args[0]) : null;
            if (folder != null)
                Directory.CreateDirectory(folder);
            var initial = new TrafficDay
            {
                Day = TrafficDates.Key(DateTime.Today),
                Rows =
                {
                    new TrafficRow { Direction = "proxy", Profile = "paid", Group = "work", Label = "Работа",
                        Down = 2100000000, Up = 300000000, App = "chrome.exe" },
                    new TrafficRow { Direction = "vpn", Profile = "de", Group = "video", Label = "Видео",
                        Down = 8500000000, Up = 200000000, App = "chrome.exe", Service = "YouTube" },
                    new TrafficRow { Direction = "direct", Profile = ExitRoute.Direct, Group = "bank", Label = "Банк",
                        Down = 22000000, Up = 3000000, App = "bank.exe" }
                }
            };
            using (var wake = new ManualResetEvent(false))
            using (var log = new Journal(Path.Combine(Path.GetTempPath(), "RelativeProxy-forms-" + Guid.NewGuid().ToString("N"))))
            {
                foreach (float factor in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    TrafficStorage.Reset(initial);
                    UserSettings.Sample = Example();
                    using (var form = new MainWindow(false, wake, log, factor))
                        form.CheckPages(folder);
                }
                TrafficStorage.Reset(new TrafficDay { Day = TrafficDates.Key(DateTime.Today) });
                UserSettings.Sample = new ClientSettings();
                using (var form = new MainWindow(false, wake, log, 1f))
                    form.CheckEmpty(folder);
            }
            Console.WriteLine("Four sections, shortcuts, 100/125/150/200% layout, partial failure, resumed exits and empty state passed.");
        }
    }
}
