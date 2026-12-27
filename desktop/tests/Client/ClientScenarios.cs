// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        /// Проверить выбор страны в самой форме, независимость черновика и исключение приложения.
        /// </summary>
        static void CheckGroupEditor()
        {
            var initial = Example();
            initial.Groups.Add(new RouteGroup
            {
                Id = "docs",
                Name = "Документы",
                Target = "pool",
                Reference = "europe",
                Items = { new RouteMember("domain", "documentation.example") }
            });
            ClientSettings proposed = null;
            bool Preview(ClientSettings draft, string key)
            {
                draft.Validate();
                proposed = draft;
                return false;
            }
            var video = initial.Groups.Single(group => group.Id == "video");
            using (var form = new GroupWindow(initial, video, Preview))
            {
                var pool = form.Body.Controls.OfType<ServerPoolEditor>().Single();
                var pin = pool.Controls.OfType<ComboBox>().Single();
                pin.SelectedIndex = pin.Items.IndexOf("Только Финляндия");
                if (pin.SelectedIndex < 0 || form.Submit())
                    throw new InvalidOperationException("Review cancellation must retain the draft");
                var changed = RouteReview.ChangedGroups(initial, proposed, video.Id, null).Select(group => group.Id);
                if (!changed.SequenceEqual(new[] { "video", "docs" }))
                    throw new InvalidOperationException("Review must show both users of the edited pool and exclude other groups");
                var live = new SessionPlan(proposed);
                var stream = live.Routes.Single(route => route.Id == video.Id);
                if (stream.Servers.Single() != "fi" || initial.Pools.Single().Country != null ||
                    live.Index.Match(null, "youtube.com").Group.Id != live.Index.Match(null, "twitch.tv").Group.Id)
                    throw new InvalidOperationException("Country selection must affect both services without editing the saved pool");
            }
            using (var form = new GroupWindow(initial, initial.Groups.Single(group => group.Id == "bank"), Preview))
            {
                if (form.Body.Controls.OfType<ComboBox>().First().Enabled || form.Submit() ||
                    !proposed.Groups.Single(group => group.Id == "bank").AlwaysDirect)
                    throw new InvalidOperationException("A direct application exception cannot acquire a different destination");
            }
            using (var form = new GroupWindow(initial, initial.Rest, Preview))
            {
                if (form.Submit() || proposed.Rest.Target != "direct" || proposed.Rest.Items.Count != 0)
                    throw new InvalidOperationException("Default route must not gain any member conditions");
            }
        }

        /// <summary>
        /// Проверить скрытие ссылки и сохранение привязки при смене имени и расписания без запроса к поставщику.
        /// </summary>
        static void CheckSubscriptionEditor()
        {
            var initial = Example();
            var source = new SubscriptionRecord { Name = "Север", Url = "https://provider.example/source", SendDeviceId = true };
            initial.Subscriptions.Add(source);
            initial.Subscriptions.Add(new SubscriptionRecord { Name = "Восток", Url = "https://another.example/source" });
            UserSettings.Sample = initial;
            using (var cancelled = new SubscriptionWindow(initial, source, new CancellationToken(true)))
            {
                if (cancelled.Submit() || UserSettings.Sample.Revision != initial.Revision || source.LastAttempt != 0)
                    throw new InvalidOperationException("A cancelled request cannot update the stored provider");
            }
            using (var form = new SubscriptionWindow(initial, source, CancellationToken.None))
            {
                form.Opacity = 0;
                form.ShowInTaskbar = false;
                form.Show();
                var inputs = form.Body.Controls.OfType<Panel>().SelectMany(panel => panel.Controls.OfType<TextBox>());
                var title = inputs.Single(input => input.AccessibleName == "Название");
                var address = inputs.Single(input => input.UseSystemPasswordChar);
                if (address.Text != source.Url)
                    throw new InvalidOperationException("The saved URL must be in the masked input");

                title.Text = " восток ";
                if (form.Submit() || !form.Apply.Enabled || UserSettings.Sample.Revision != initial.Revision ||
                    !form.Body.Controls.OfType<Label>().Any(label => label.Text.Contains("другое название")))
                    throw new InvalidOperationException("Duplicate names must keep the dialog and current settings intact");

                title.Text = " Северный ";
                form.Body.Controls.OfType<CheckBox>().Single().Checked = true;
                var buttons = form.Body.Controls.OfType<TableLayoutPanel>().SelectMany(row => row.Controls.OfType<Button>());
                buttons.Single(button => button.Text == "Сохранить без обновления").PerformClick();
                var saved = UserSettings.Load().Subscriptions.Single(item => item.Id == source.Id);
                if (form.DialogResult != DialogResult.OK || saved.Name != "Северный" || !saved.Auto ||
                    saved.Url != source.Url || saved.LastAttempt != 0 || source.Name != "Север")
                    throw new InvalidOperationException("Offline editing must retain the saved URL and never refresh");
                using (var before = SubscriptionClient.Request(source, UserSettings.SubscriptionKey))
                using (var after = SubscriptionClient.Request(saved, UserSettings.SubscriptionKey))
                    if (before.Headers.GetValues("X-HWID").Single() != after.Headers.GetValues("X-HWID").Single())
                        throw new InvalidOperationException("Offline editing must preserve the subscription device ID");
            }
        }

        /// <summary>
        /// В строгом режиме живой B не подменяет удерживаемую остановку, в том числе при повторном открытии.
        /// </summary>
        static void CheckConfirmedSelection()
        {
            var data = Example();
            var video = data.Groups.Single(group => group.Id == "video");
            video.Failure = "immediate";
            var plan = new SessionPlan(data);
            var route = plan.Routes.Single(item => item.Id == video.Id);
            var decisions = new Dictionary<string, RouteDecision>();
            var checks = new Dictionary<string, ExitReading> { ["fi"] = new ExitReading(18, null) };
            foreach (int delay in new[] { 42, 0, 0, 42 })
            {
                checks["de"] = new ExitReading(delay, null);
                var readings = checks.ToDictionary(item => item.Key, item => item.Value.Milliseconds);
                var choice = plan.Choose(route, readings, "de", null, 0);
                decisions[video.Id] = choice;
                using (var form = new RouteInspector(data, video, true, checks, decisions, Array.Empty<RouteObservation>()))
                {
                    var shown = form.Body.Controls.OfType<InfoCard>().First();
                    if (!shown.AccessibleDescription.Contains(choice.Reason) ||
                        !shown.AccessibleName.Contains(plan.Describe(choice.Selected)))
                        throw new InvalidOperationException("The inspector must show the exact applied decision");
                    decisions.Clear();
                    form.RefreshDecision(video.Id);
                    if (!shown.AccessibleName.Contains("Проверка"))
                        throw new InvalidOperationException("An open inspector must clear a revoked route");
                }
            }
            decisions.Clear();
            using (var form = new RouteInspector(data, video, true, checks, decisions, Array.Empty<RouteObservation>()))
                if (!form.Body.Controls.OfType<InfoCard>().First().AccessibleName.Contains("Проверка"))
                    throw new InvalidOperationException("No live selection before confirmation");
        }

        /// <summary>
        /// Проверить выбор группы и сброс предыдущего результата при изменениях в форме прогноза.
        /// </summary>
        static void CheckRouteInspector()
        {
            var data = Example();
            TrafficStorage.Reset(new TrafficDay { Day = TrafficDates.Key(DateTime.Today) });
            var checks = new Dictionary<string, ExitReading>();
            var exits = new Dictionary<string, RouteDecision>();
            using (var form = new RouteInspector(data, null, false, checks, exits, Array.Empty<RouteObservation>()))
            {
                var fields = form.Body.Controls.OfType<Panel>().SelectMany(panel => panel.Controls.OfType<TextBox>());
                var host = fields.Single(field => field.AccessibleName.StartsWith("Сайт"));
                var app = fields.Single(field => field.AccessibleName.StartsWith("Программа"));
                host.Text = "www.youtube.com";
                if (form.Selected?.Id != "video" || !form.Apply.Enabled)
                    throw new InvalidOperationException("Video subdomain must open the video rule");
                app.Text = "bank.exe";
                if (form.Selected?.Id != "bank")
                    throw new InvalidOperationException("Direct application exception must override the domain");
                app.Clear();
                host.Text = "similar-youtube.com";
                if (form.Selected?.Id != ExitRoute.Default)
                    throw new InvalidOperationException("A similar domain must keep the default rule");
                host.Clear();
                if (form.Selected != null || form.Apply.Enabled)
                    throw new InvalidOperationException("Clearing the fields must discard the previous selection");
                host.Text = "chatgpt.com";
                host.Text = "invalid host";
                if (form.Selected != null || form.Apply.Enabled)
                    throw new InvalidOperationException("Invalid input must never reopen the previous rule");
            }
        }

        /// <summary>
        /// Добавить 2,16 ГБ прошлых дней к 240 МБ за сегодня, сохранив пороги проверяемого пакета.
        /// </summary>
        static void SeedHistory()
        {
            int[] volumes = { 80, 144, 52, 94, 89, 205, 76, 182, 146, 40, 82, 61, 190, 149, 56, 122, 85, 200, 107 };
            for (int index = 0; index < volumes.Length; index++)
            {
                var day = DateTime.Today.AddDays(index - volumes.Length);
                long total = volumes[index] * 1000000L;
                TrafficStorage.Archive.Add(new TrafficDay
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
            CheckGroupEditor();
            CheckSubscriptionEditor();
            CheckRouteInspector();
            CheckConfirmedSelection();
            string folder = args.Length == 1 ? Path.GetFullPath(args[0]) : null;
            if (folder != null)
                Directory.CreateDirectory(folder);
            CheckBudgetLabel();
            CheckRouteLabel();
            var initial = SampleToday();
            using (var wake = new ManualResetEvent(false))
            using (var log = new Journal(Path.Combine(Path.GetTempPath(), "RelativeProxy-forms-" + Guid.NewGuid().ToString("N"))))
            {
                foreach (float factor in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    CheckPoolHeight(factor);
                    TrafficStorage.Reset(initial);
                    SeedHistory();
                    var settings = Example();
                    var source = new SubscriptionRecord { Name = "Моя подписка", Url = "https://provider.example/source" };
                    settings.Subscriptions.Add(source);
                    foreach (var profile in settings.Connections.Where(item => !item.Server.IsProxy))
                        profile.Source = source.Id;
                    UserSettings.Sample = settings;
                    using (var form = new MainWindow(false, wake, log, factor))
                        form.CheckPages(folder);
                }
                if (folder != null)
                    DialogScenes.Capture(folder, Example(), log);
                TrafficStorage.Reset(new TrafficDay { Day = TrafficDates.Key(DateTime.Today) });
                UserSettings.Sample = new ClientSettings();
                using (var form = new MainWindow(false, wake, log, 1f))
                    form.CheckEmpty(folder);
            }
            Console.WriteLine("Route inspector, group and subscription editors, four sections, " +
                "shortcuts, 100/125/150/200% layout, partial failure, " +
                "resumed exits and empty state passed.");
        }

        /// <summary>
        /// Проверить, что перенос полного имени сервера не скрывает управление выбором выхода.
        /// </summary>
        /// <param name="factor">Проверяемый масштаб интерфейса.</param>
        static void CheckPoolHeight(float factor)
        {
            var settings = Example();
            settings.Connections[0].Name = "Рабочий сервер с длинным именем для потокового видео и голосовой связи";
            using (var editor = new ServerPoolEditor(factor, settings, settings.Connections.ToArray()))
            {
                editor.Width = editor.Px(385);
                editor.Edit(settings.Pools.Single(), "");
                var list = editor.Controls.OfType<TickList>().Single();
                var pin = editor.Controls.OfType<ComboBox>().Single();
                int originalHeight = editor.Height;
                list.SetItemChecked(2, true);
                if (!editor.Controls.OfType<Label>().Any(label => label.Text.Contains("автовыбор может расходовать пакет")))
                    throw new InvalidOperationException("A mixed set needs a warning before applying changes");
                list.SetItemChecked(2, false);
                list.SelectedIndex = 0;
                if (list.Width != editor.ClientSize.Width || editor.Width != editor.Px(385))
                    throw new InvalidOperationException("Nested server selectors must fill the available width");
                if (editor.Height <= originalHeight || pin.Bottom > editor.ClientSize.Height)
                    throw new InvalidOperationException("Wrapped server names must leave room for the pin selector");
                list.SelectedIndex = -1;
                if (editor.Height != originalHeight)
                    throw new InvalidOperationException("Clearing the selection must restore the compact layout");
            }
        }

        /// <summary>
        /// Проверить доступные подписи при отказе и последующем восстановлении маршрута.
        /// </summary>
        static void CheckRouteLabel()
        {
            using (var card = new OverviewCard(1, () => { }, true, true))
            {
                var active = new RouteLabel("Германия", "Франкфурт", Glyph.Play, Theme.Sky, "DE", 38);
                card.Set("Видео", "YouTube", active, "1 МБ");
                if (!card.AccessibleDescription.Contains("38 мс"))
                    throw new InvalidOperationException("The measured latency must be announced");
                card.Set("Видео", "YouTube", RouteLabel.Problem("Нет ответа", "Франкфурт"), "1 МБ");
                if (card.AccessibleDescription.Contains("38 мс") || card.AccessibleName.Contains("Германия"))
                    throw new InvalidOperationException("An unavailable route must clear its country and latency");
                card.Set("Видео", "YouTube", active, "2 МБ");
                if (!card.AccessibleName.Contains("Германия") || !card.AccessibleDescription.Contains("2 МБ"))
                    throw new InvalidOperationException("Recovery must restore the measured exit and current usage");
            }
        }

        /// <summary>
        /// Различить отсутствующие записи и измеренный ноль.
        /// </summary>
        static void CheckBudgetLabel()
        {
            var limit = Example().Limits.Single();
            var seed = new TrafficSeed { Profile = limit.Profile };
            if (!TrafficPage.Summary(limit, seed).Contains("нет данных"))
                throw new InvalidOperationException("An empty archive is not a measured zero");
            seed.Recorded = true;
            if (!TrafficPage.Summary(limit, seed).Contains("0 Б из"))
                throw new InvalidOperationException("A recorded zero must stay visible");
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
