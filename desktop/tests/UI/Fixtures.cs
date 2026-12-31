// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Одни и те же сценарии исходного и нового клиентов на изолированных данных.</remarks>
    internal static partial class ClientScenarios
    {
        /// <summary>
        /// Подставить память на границе записи файлов и диспетчера учётных данных.
        /// </summary>
        /// <param name="data">Исходные профили.</param>
        /// <param name="log">Изолированный журнал.</param>
        /// <param name="folder">Место тестового каталога.</param>
        /// <param name="beforeWrite">Имитация задержки или ошибки перед заменой файла.</param>
        /// <param name="history">Замена архива для проверок медленного чтения.</param>
        /// <param name="local">Изолированное хранилище локальных предпочтений.</param>
        /// <returns>Продуктовая модель клиента без регистрации служб Windows.</returns>
        private static MainViewModel Create(ClientSettings data, Journal log, string folder, Action beforeWrite = null,
            TrafficArchive history = null, DesktopPreferences local = null)
        {
            var credentials = data.Connections.Where(item => item.Manual)
                .ToDictionary(item => item.Slot.ToString(), item => item.Server.Proxy());
            byte[] stored = null;
            void Replace(byte[] bytes)
            {
                beforeWrite?.Invoke();
                stored = bytes.ToArray();
            }
            var store = new SettingsStore(() => stored?.ToArray(), Replace, data.Copy,
                key => credentials.GetValueOrDefault(key), (server, key, _) => credentials.Add(key, server), key => credentials.Remove(key));
            var archive = history ?? new TrafficArchive(_ => null, (_, _) => { });
            if (history == null)
            {
                archive.Add(SampleToday());
                SeedHistory(archive);
            }
            var connection = new ConnectionService(archive, log, () => new Session(), () => throw new InvalidOperationException());
            return new MainViewModel(store, connection, new CatalogStore(folder), () => Enumerable.Repeat((byte)1, 32).ToArray(), log, local);
        }

        /// <summary>
        /// Данные для примеров управления источниками.
        /// </summary>
        /// <returns>Модель с расходом, подпиской и ручным профилем.</returns>
        private static ClientSettings ConnectedExample()
        {
            var data = Example();
            var source = new SubscriptionRecord { Name = "Моя подписка", Url = "https://provider.example/source", SendDeviceId = true };
            data.Subscriptions.Add(source);
            foreach (var item in data.Connections.Where(r => !r.Server.IsProxy))
                item.Source = source.Id;
            return data;
        }

        /// <summary>
        /// Воспроизвести события сеанса через штатный обработчик без изменения сетевых настроек.
        /// </summary>
        /// <param name="model">Тестируемая модель.</param>
        private static void Online(MainViewModel model)
        {
            model.Connection.Begin(new SessionPlan(model.Settings.Copy()));
            model.Connection.Report("READING", "de|34|192.0.2.41,DE");
            model.Connection.Report("READING", "fi|52|192.0.2.42,FI");
            model.Connection.Report("READING", "paid|71|203.0.113.8,NL");
            model.Connection.Report("READING", "direct|12|198.51.100.12,US");
            foreach (var route in new[] { "video|de", "work|paid", "bank|direct", "default|direct" })
                model.Connection.Report("ROUTE", route + "|Проверено");
            model.Connection.Report("ONLINE", "Выбранные подключения проверены.");
        }

        /// <summary>
        /// Подтвердить штатную остановку тем же сообщением, которое присылает сетевой процесс.
        /// </summary>
        /// <param name="model">Модель с тестовым сеансом.</param>
        /// <returns>Очистка состояния после завершения последних записей.</returns>
        private static async Task Offline(MainViewModel model)
        {
            model.Connection.Report("STOPPED", "Туннель отключён.");
            await model.Connection.EndAsync();
            Require(!model.Connected && model.Status == "Отключено" && model.GuardTone == "Muted" &&
                model.GuardCaption == "Туннель отключён", "A confirmed stop clears the guard indicator");
        }

        /// <summary>
        /// Проверить защиту и атомарную замену тестового снимка в отдельной временной папке.
        /// </summary>
        private static void CheckProtectedFile()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RpData-" + Guid.NewGuid().ToString("N"));
            string path = System.IO.Path.Combine(directory, "fixture.dpapi");
            try
            {
                var store = new ProtectedFile(path);
                var data = System.Text.Encoding.UTF8.GetBytes("private-test-value");
                Require(store.Read() == null, "New protected file");
                store.Write(data);
                Require(store.Read().SequenceEqual(data) &&
                    !System.Text.Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(path)).Contains("private-test-value"),
                    "DPAPI round trip without plaintext");
                var next = data.Reverse().ToArray();
                store.Write(next);
                Require(store.Read().SequenceEqual(next) && System.IO.Directory.GetFiles(directory).Length == 1,
                    "Atomic replacement leaves one file");
                System.IO.File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                bool rejected = false;
                try
                { store.Read(); }
                catch (System.Security.Cryptography.CryptographicException) { rejected = true; }
                Require(rejected && System.IO.File.ReadAllBytes(path).Length == 3, "Corrupt file retained");
            }
            finally
            {
                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
                if (System.IO.Directory.Exists(directory))
                    System.IO.Directory.Delete(directory);
            }
        }

        /// <summary>
        /// Проверить фильтр подтверждений, ориентацию карты и дуги у линии перемены дат.
        /// </summary>
        /// <param name="model">Модель с воспроизведёнными сообщениями рабочего процесса.</param>
        static void CheckGlobe(MainViewModel model)
        {
            var runningSettings = model.Running;
            var checks = model.Checks;
            var decisions = model.Decisions;
            var capped = model.Capped;
            var globe = new Globe();
            var data = new System.Collections.Generic.Dictionary<string, ExitReading>(checks)
            {
                [ExitRoute.Direct] = new ExitReading(18, ExitInfo.Decode("198.51.100.15,US"))
            };
            var routes = globe.Active(runningSettings, decisions.Values, data, capped, null);
            Require(routes.Origin == "US" && routes.Exits.SequenceEqual(new[] { ("DE", false), ("NL", true) }),
                "Separate the direct network, VPN, proxy and unselected probes");
            var unavailable = new System.Collections.Generic.HashSet<string> { "de" };
            var proxy = globe.Project(globe.Active(runningSettings, decisions.Values, data, unavailable, null));
            Require(proxy.Pins.Length == 2 && proxy.Links.Single().Proxy, "One arc to the available proxy");
            var selected = new[] { decisions["work"], decisions["work"], new RouteDecision("fi", "test", pending: true) };
            Require(globe.Active(runningSettings, selected, data, capped, null).Exits.Length == 1,
                "Deduplicate and skip pending");
            var offline = new System.Collections.Generic.Dictionary<string, ExitReading> { ["paid"] = new ExitReading() };
            Require(globe.Active(runningSettings, selected, offline, capped, "US").Exits.Length == 0,
                "Skip failed probes");

            var mixed = globe.Project(routes);
            Require(mixed.Links.Length == 2 && mixed.Links[0].Start == mixed.Links[1].Start &&
                mixed.Links[0].End != mixed.Links[1].End, "Both arcs must start at the network");
            data.Remove(ExitRoute.Direct);
            var unknown = globe.Project(globe.Active(runningSettings, decisions.Values, data, capped, null));
            Require(unknown.Pins.Length == 2 && unknown.Links.Length == 0, "Never connect one server to another");
            Require(globe.Active(runningSettings, selected, data, capped, "ES").Origin == "ES",
                "The single country check does not create a direct route");
            Require(globe.Active(runningSettings, selected, data, capped, "ZZ").Origin == null, "Unknown network");
            var shared = globe.Project(new Globe.Routes("US", new[] { ("NL", false), ("NL", true) }));
            Require(shared.Pins.Length == 2 && shared.Links.Length == 2 &&
                shared.Links[0].At(.5f) != shared.Links[1].At(.5f), "Show both transports to one country");
            var lower = shared.Links.Single(link => link.Proxy).At(.5f);
            var upper = shared.Links.Single(link => !link.Proxy).At(.5f);
            Require(lower.X * lower.X + lower.Y * lower.Y < 1 &&
                upper.X * upper.X + upper.Y * upper.Y > lower.X * lower.X + lower.Y * lower.Y &&
                shared.Links.Single(link => !link.Proxy).Points.Any(p => p.X * p.X + p.Y * p.Y > 1),
                "One route over the surface and one above the horizon");
            var split = globe.Project(new Globe.Routes("ES", new[] { ("US", true), ("TR", false) }));
            var west = split.Links.Single(link => link.Proxy);
            var east = split.Links.Single(link => !link.Proxy);
            Require(west.Start == east.Start && west.End.X < west.Start.X && east.End.X > east.Start.X,
                "Two independent directions from the same origin");
            Require(west.End.Y < west.Start.Y && west.At(.75f).Y < west.At(.25f).Y &&
                split.Links.All(link => link.Points.Any(p => p.X * p.X + p.Y * p.Y > 1)),
                "Tilted globe with off-centre arcs");
            var side = split.Fit(new RectangleF(0, 0, 420, 192));
            Require(side.Width > 420 && side.Height < side.Width && side.Left + side.Width / 2 < 210,
                "Wide off-centre view of the Earth");
            var nearby = globe.Project(new Globe.Routes("DE", new[] { ("NL", true) }));
            var local = globe.Project(new Globe.Routes("NL", new[] { ("NL", true) }));
            Require(local.Pins.Length == 1 && local.Links.Length == 0, "No loop within one country");
            var distant = globe.Project(new Globe.Routes("AU", new[] { ("BR", true), ("DE", false) }));
            Require(distant.Pins.Length == 3 && distant.Links.Length == 2, "Keep distant destinations in view");
            var pacific = globe.Project(new Globe.Routes("US", new[] { ("JP", false) }));
            Require(pacific.Links.Length == 1, "Project across the date line");
            foreach (var frame in new[] { mixed, unknown, shared, split, proxy, distant, pacific, nearby })
            {
                Require(frame.Land.Length > 500 && frame.Land.All(p => p.X * p.X + p.Y * p.Y <= 1.00001f),
                    "Visible hemisphere");
                foreach (var area in new[] { new RectangleF(20, 0, 420, 192), new RectangleF(5, 0, 196, 121),
                    new RectangleF(0, 0, 126, 142), new RectangleF(0, 0, 94, 170) })
                {
                    var disk = frame.Fit(area);
                    bool Inside(PointF p) => area.Contains(disk.X + (1 + p.X) * disk.Width / 2,
                        disk.Y + (1 + p.Y) * disk.Height / 2);
                    Require(frame.Pins.All(Inside), "Marker margins");
                    foreach (var link in frame.Links)
                    {
                        Require(link.At(0) == link.Start && link.At(1) == link.End, "Anchor both arc ends");
                        Require(link.Points.All(Inside), "Keep the whole curve inside the card");
                        var lengths = Enumerable.Range(1, 64).Select(i =>
                        {
                            var a = link.At((i - 1) / 64f);
                            var b = link.At(i / 64f);
                            return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                        }).ToArray();
                        Require(lengths.Min() > .95 * lengths.Max(), "Even speed through the bend");
                        for (int step = 0; step <= 128; step++)
                            Require(Inside(link.At(step / 128f)), "Moving light inside the card");
                    }
                }
            }
        }

        /// <summary>
        /// Собрать вымышленные серверы и назначения для трёх независимых выходов.
        /// </summary>
        /// <returns>Конфигурация демонстрации.</returns>
        static ClientSettings Example()
        {
            var data = new ClientSettings { Rest = RouteGroup.Default(false), ActiveId = "paid" };
            data.Connections.Add(new ConnectionRecord
            {
                Id = "de",
                Name = "Франкфурт",
                Country = "DE",
                Favorite = true,
                Server = new ServerSpec("hysteria2", "de.example", 443, "fixture")
            });
            data.Connections.Add(new ConnectionRecord
            {
                Id = "fi",
                Name = "Хельсинки",
                Country = "FI",
                Server = new ServerSpec("hysteria2", "fi.example", 443, "fixture")
            });
            data.Connections.Add(new ConnectionRecord
            {
                Id = "paid",
                Name = "Рабочий",
                Slot = 1,
                Country = "NL",
                Server = new ServerSpec("https", "paid.example", 443, "fixture", "demo")
            });
            data.Pools.Add(new ServerPool { Id = "europe", Name = "Европа", Members = { "de", "fi" } });
            data.Groups.Add(new RouteGroup
            {
                Id = "video",
                Name = "Видео",
                Target = "pool",
                Reference = "europe",
                Items = { new RouteMember("service", "youtube"), new RouteMember("service", "twitch") }
            });
            data.Groups.Add(new RouteGroup
            {
                Id = "work",
                Name = "Работа",
                Target = "profile",
                Reference = "paid",
                Items = { new RouteMember("service", "chatgpt"), new RouteMember("service", "codex") }
            });
            data.Groups.Add(new RouteGroup
            {
                Id = "bank",
                Name = "Банк",
                Target = "direct",
                AlwaysDirect = true,
                Items = { new RouteMember("windows", "bank.exe") }
            });
            data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 10000000000, Day = DateTime.Today.AddDays(-20).Day });
            data.Validate();
            data.Catalog = CatalogDirectory.Seed.Value.Pin(data);
            return data;
        }

        /// <summary>
        /// Добавить 2,16 ГБ прошлых дней к 240 МБ за сегодня, сохранив пороги проверяемого пакета.
        /// </summary>
        /// <param name="archive">Изолированный архив тестового клиента.</param>
        static void SeedHistory(TrafficArchive archive)
        {
            int[] volumes = { 80, 144, 52, 94, 89, 205, 76, 182, 146, 40, 82, 61, 190, 149, 56, 122, 85, 200, 107 };
            for (int index = 0; index < volumes.Length; index++)
            {
                var day = DateTime.Today.AddDays(index - volumes.Length);
                long total = volumes[index] * 1000000L;
                archive.Add(new TrafficDay
                {
                    Day = TrafficDates.Key(day),
                    Rows =
                    {
                        new TrafficRow
                        {
                            Direction = "proxy", Profile = "paid", Group = "work", Label = "Работа",
                            Down = total * 9 / 10, Up = total / 10, Service = "ChatGPT", App = "chrome.exe"
                        }
                    }
                });
            }
        }

        /// <summary>
        /// Задать объёмы текущих суток независимо от расхода в предыдущие дни.
        /// </summary>
        /// <returns>Синтетическая запись с тремя направлениями.</returns>
        static TrafficDay SampleToday()
        {
            return new TrafficDay
            {
                Day = TrafficDates.Key(DateTime.Today),
                Rows =
                {
                    new TrafficRow { Direction = "proxy", Profile = "paid", Group = "work", Label = "Работа",
                        Down = 210000000, Up = 30000000, App = "chrome.exe" },
                    new TrafficRow { Direction = "vpn", Profile = "de", Group = "video", Label = "Видео",
                        Down = 8500000000, Up = 200000000, App = "chrome.exe", Service = "YouTube" },
                    new TrafficRow { Direction = "direct", Profile = ExitRoute.Direct, Group = "bank", Label = "Банк",
                        Down = 22000000, Up = 3000000, App = "bank.exe" }
                }
            };
        }
    }
}
