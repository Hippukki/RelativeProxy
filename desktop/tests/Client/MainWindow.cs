// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <remarks>Вспомогательные проверки доступны только в отдельной тестовой сборке.</remarks>
    internal sealed partial class MainWindow
    {
        /// <summary>
        /// Проверить состояние без запуска диалога при ошибке.
        /// </summary>
        /// <param name="value">Результат проверки.</param>
        /// <param name="description">Описание ожидаемого поведения.</param>
        static void Require(bool value, string description)
        {
            if (!value)
                throw new InvalidOperationException(description);
        }

        /// <summary>
        /// Подготовить невидимую форму с заданной клиентской областью.
        /// </summary>
        void PrepareWindow()
        {
            Opacity = 0;
            ShowInTaskbar = false;
            Show();
            ClientSize = new Size(Px(1100), Px(796));
            PerformLayout();
            Application.DoEvents();
        }

        /// <summary>
        /// Отрисовать через WinForms. Снимки сохраняются только по явной команде.
        /// </summary>
        /// <param name="folder">Необязательное место сохранения.</param>
        /// <param name="label">Метка проверяемого состояния.</param>
        void CaptureFrame(string folder, string label)
        {
            PerformLayout();
            page.PerformLayout();
            Application.DoEvents();
            Require(page.Visible && page.Left > divider && page.Right <= ClientSize.Width && page.Bottom <= ClientSize.Height,
                "The page must fit inside the content area: " + label);
            Require(!page.HorizontalScroll.Visible, "Unexpected horizontal scrolling: " + label);
            Require(navigation.All(button => button.Right < divider && button.Top > 0) && navigation.Last().Bottom + Px(14) < logs.Top,
                "Navigation overlaps secondary actions at " + label + ", divider=" + divider +
                ", menu=" + string.Join(" / ", navigation.Select(button => button.Bounds.ToString())) + ", logs=" + logs.Bounds);
            Require(headEnd > contentLeft && (!verify.Visible || verify.Right <= WindowButtonLeft) &&
                (!create.Visible || create.Right <= WindowButtonLeft && (!verify.Visible || verify.Right < create.Left)),
                "The title actions must be outside of the caption and window controls");
            Require(!tray.Visible, "No tray registration during the test");
            if (page == overview)
                Require(connect.Visible && connect.Parent == banner && banner.ClientRectangle.Contains(connect.Bounds) &&
                    (connect.Top > Px(90) || connect.Left >= banner.Width / 2) && banner.Bottom < overview.Top,
                    "The action must fit inside the fixed session card");
            using (var bitmap = new Bitmap(Width, Height))
            {
                DrawToBitmap(bitmap, ClientRectangle);
                if (folder != null)
                    bitmap.Save(Path.Combine(folder, label + "-" + Px(100) + ".png"), ImageFormat.Png);
            }
        }

        /// <summary>
        /// Проверить пустой список и возможность добраться до добавления подключения.
        /// </summary>
        /// <param name="folder">Необязательное место сохранения.</param>
        internal void CheckEmpty(string folder)
        {
            PrepareWindow();
            CaptureFrame(folder, "empty");
            ConnectClicked();
            Require(section == DesktopPage.Connections && session == null, "First launch must not request elevation");
            Require(!page.Controls.OfType<TableLayoutPanel>().Where(row => row.Visible).SelectMany(row => row.Controls.OfType<AppButton>())
                .Any(action => action.Text == "Удалить" || action.Text == "Выбрать"), "Empty list has no destructive commands");
            CaptureFrame(folder, "empty-list");
        }

        /// <summary>
        /// Проверить реальные переходы по сочетаниям клавиш и изменения одного выхода при работающих соседних.
        /// </summary>
        /// <param name="folder">Необязательное место сохранения.</param>
        internal void CheckPages(string folder)
        {
            PrepareWindow();
            CaptureFrame(folder, "idle");
            CheckLiveGroups(folder);
            CheckPendingSettings();
            CheckReadingIdentity();
            CheckBudgetDisplay(folder);
            CheckHeldSession();
            CheckNavigation(folder);
        }

        /// <summary>
        /// Прочитать доступную подпись карточки по имени группы.
        /// </summary>
        /// <param name="prefix">Имя группы в примере.</param>
        /// <returns>Текст карточки для экранного диктора.</returns>
        string Selected(string prefix) => overview.Controls.OfType<OverviewCard>()
            .Single(card => card.AccessibleName.StartsWith(prefix + " ·", StringComparison.Ordinal)).AccessibleName;

        /// <summary>
        /// Проверить фильтр подтверждений, ориентацию карты и дуги у линии перемены дат.
        /// </summary>
        void CheckGlobe()
        {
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
        /// Проверить независимость групп при смене сервера, отказе и восстановлении.
        /// </summary>
        /// <param name="folder">Необязательный каталог для снимков с вымышленными данными.</param>
        void CheckLiveGroups(string folder)
        {
            session = new Session();
            runningSettings = settings.Copy();
            isBusy = true;
            UpdateSession("READING", "de|34|192.0.2.41,DE");
            UpdateSession("READING", "fi|52|192.0.2.42,FI");
            UpdateSession("READING", "paid|71|203.0.113.8,NL");
            UpdateSession("READING", "direct|12|198.51.100.12,US");
            foreach (var route in new[] { "video|de", "work|paid", "bank|direct", "default|direct" })
                UpdateSession("ROUTE", route + "|Проверено");
            UpdateSession("ONLINE", "Выбранные подключения проверены.");
            RefreshButtons();
            CheckGlobe();
            CaptureFrame(folder, "online");
            if (overview.Width >= Px(660) && Height >= Px(585))
                Require(overview.Controls.OfType<BudgetCard>().Single().Bottom <= overview.ClientSize.Height,
                    "The first package must be readable below four routes at this height");
            if (scale == 1f)
            {
                CheckInteractions(folder);
                CheckInspectionCommands(folder);
            }
            Require(Selected("Видео").Contains("Франкфурт") && Selected("Работа").Contains("Рабочий"),
                "Each group needs its own exit");
            UpdateSession("ROUTE", "video|fi|Основной сервер недоступен");
            RefreshOverview(true);
            Require(Selected("Видео").Contains("Хельсинки") && Selected("Работа").Contains("Рабочий"),
                "Only the affected group may change");
            Require(new Globe().Active(runningSettings, decisions.Values, checks, capped, null).Exits
                .Select(exit => exit.Country).SequenceEqual(new[] { "FI", "NL" }),
                "The globe follows the confirmed backup");
            CaptureFrame(folder, "backup");
            UpdateSession("ROUTE", "video|stopped|Все разрешённые серверы недоступны");
            UpdateSession("PARTIAL", "video");
            RefreshOverview(true);
            Require(connection.IsWarning && Selected("Видео").Contains("Остановлено") && Selected("Банк").Contains("Напрямую"),
                "Partial failure leaves direct routes working");
            Require(new Globe().Active(runningSettings, decisions.Values, checks, capped, null).Exits
                .Select(exit => exit.Country).SequenceEqual(new[] { "NL" }),
                "Stopped groups and the direct exit are hidden");
            CaptureFrame(folder, "partial");
            if (folder != null && scale == 1f)
                DialogScenes.Modal(this, folder, "recovery", overview.Controls.OfType<OverviewCard>().First().PerformClick);
            UpdateSession("ROUTE", "video|de|Доступ восстановлен");
            UpdateSession("ONLINE", "Выбранные подключения проверены.");
            RefreshOverview(true);
            Require(!connection.IsWarning && Selected("Видео").Contains("Франкфурт"), "Recovery must clear the warning");
            CaptureFrame(folder, "recovered");
        }

        /// <summary>
        /// Проверить, что прежнее имя или отметка не влияют на замер, а смена адреса и доступа его скрывает.
        /// </summary>
        void CheckReadingIdentity()
        {
            var findReading = SessionReadings();
            var profile = runningSettings.Copy().Connections.Single(item => item.Id == "paid");
            profile.Favorite = !profile.Favorite;
            profile.Name = "Работа";
            Require(findReading(profile)?.Milliseconds == 71, "Labels must not discard an active measurement");
            profile.Server = new ServerSpec("https", "changed.example", 443, "fixture", "demo");
            Require(findReading(profile) == null, "A new endpoint cannot inherit the prior measurement");
            profile.Server = new ServerSpec("https", "paid.example", 443, "changed", "demo");
            Require(findReading(profile) == null, "Changed credentials invalidate measurements on the same host");
            Require(findReading(runningSettings.Active)?.Milliseconds == 71, "The running server remains measured");
        }

        /// <summary>
        /// Сопоставить результаты клавиатурной команды и меню группы при отложенной смене прокси.
        /// </summary>
        /// <param name="folder">Каталог снимков либо отсутствие записи.</param>
        void CheckInspectionCommands(string folder)
        {
            var next = runningSettings.Copy();
            var work = next.Groups.Single(group => group.Id == "work");
            work.Target = "direct";
            work.Reference = null;
            next.Revision = ClientSettings.NewId();
            next.Limits.Single().Day = DateTime.Today.AddDays(-8).Day;
            OnSettingsSaved(next);
            var card = overview.Controls.OfType<BudgetCard>().Single();
            card.PerformClick();
            var chart = page.Controls.OfType<TrafficChart>().Single();
            Require(chart.AccessibleName.Contains("2,4 ГБ"), "An edited cycle cannot change selected usage until reconnect");
            Navigate(DesktopPage.Routes);
            var rule = page.Controls.OfType<OverviewCard>().First(item => item.AccessibleName.StartsWith("Работа"));
            var menu = rule.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Проверить маршрут");
            string row = InspectWork(folder, "from-rule", menu.PerformClick);
            string hotkey = InspectWork(folder, "from-shortcut", () =>
            {
                var message = new Message();
                ProcessCmdKey(ref message, Keys.Control | Keys.K);
            });
            Require(row == hotkey && row.Contains("СЕЙЧАС") && row.Contains("около 1 ГБ") &&
                row.Contains("ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ") && row.Contains("0 ГБ"), "Both commands must separate live and saved usage");
            Navigate(DesktopPage.Home);
            settings = runningSettings.Copy();
            pendingSettings = false;
            RefreshButtons();
        }

        /// <summary>
        /// Прочитать видимые карточки для одного домена в штатном инспекторе.
        /// </summary>
        /// <param name="folder">Необязательный каталог снимков.</param>
        /// <param name="name">Название кадра.</param>
        /// <param name="open">Действие открытия.</param>
        /// <returns>Показанные заголовки и пояснения.</returns>
        string InspectWork(string folder, string name, Action open)
        {
            string result = null;
            DialogScenes.Modal(this, folder, name, open, form =>
            {
                var body = ((RouteInspector)form).Body;
                var host = body.Controls.OfType<Panel>().SelectMany(panel => panel.Controls.OfType<TextBox>())
                    .Single(field => field.AccessibleName.StartsWith("Сайт"));
                host.Text = "chatgpt.com";
                result = string.Join(" / ", body.Controls.OfType<InfoCard>().Where(item => item.Visible)
                    .Select(item => item.AccessibleName + " " + item.AccessibleDescription));
            });
            return result;
        }

        /// <summary>
        /// Сохранить отложенный режим и убедиться, что активные назначения не изменились.
        /// </summary>
        void CheckPendingSettings()
        {
            var changed = settings.Copy();
            changed.Single = true;
            OnSettingsSaved(changed);
            Require(pendingSettings && Selected("Видео").Contains("Франкфурт") && !runningSettings.Single,
                "Saving a draft cannot replace the running group");
            settings = runningSettings.Copy();
            pendingSettings = false;
            RefreshButtons();
        }

        /// <summary>
        /// Проверить переход от одного пакета к его графику и открыть меню без изменения профиля.
        /// </summary>
        /// <param name="folder">Каталог иллюстраций.</param>
        void CheckInteractions(string folder)
        {
            var cards = overview.Controls.OfType<OverviewCard>().ToArray();
            Require(cards.First().AccessibleDescription.Contains("34 мс") && cards.First().AccessibleDescription.Contains("8,7 ГБ"),
                "Latency and daily bytes must stay separate for the selected group");
            UpdateSession("PROBING", "default");
            Require(banner.AccessibleDescription == "Проверка общего маршрута…", "Probing must hide a previously confirmed output");
            UpdateSession("ROUTE", "default|direct|Проверено");
            Require(banner.AccessibleDescription.Contains("Напрямую"), "Restore the confirmed default on receipt");
            if (folder != null)
                DialogScenes.Modal(this, folder, "details", cards.First().PerformClick);
            overview.Controls.OfType<BudgetCard>().Single().PerformClick();
            Require(page is TrafficPage && page.Controls.OfType<TrafficChart>().Single().AccessibleName.Contains("Рабочий"),
                "Opening the budget selects its own profile");
            CaptureFrame(folder, "traffic");
            if (folder != null)
            {
                var limit = page.Controls.OfType<EntryCard>().First();
                DialogScenes.Modal(this, folder, "limit-editor", limit.PerformClick);
            }
            CheckProfileCommands(folder);
            Navigate(DesktopPage.Routes);
            CaptureFrame(folder, "routes");
            var rule = page.Controls.OfType<OverviewCard>().First(card => card.ContextMenuStrip != null);
            if (folder != null)
            {
                var catalog = page.Controls.OfType<Panel>().SelectMany(row => row.Controls.OfType<AppButton>())
                    .Single(button => button.Text == "Каталог");
                DialogScenes.Modal(this, folder, "catalog", catalog.PerformClick);
                DialogScenes.Menu(rule, folder, "group-menu");
            }
            UpdateSession("ROUTE", "video|fi|Новый выход");
            Require(rule.AccessibleDescription.Contains("Хельсинки"), "Open route list must show a change of exit");
            UpdateSession("ROUTE", "video|de|Выход восстановлен");
            Require(rule.AccessibleDescription.Contains("Франкфурт"), "Route list must follow recovery");
            Navigate(DesktopPage.Home);
            FillProfiles();
            if (folder != null)
                DialogScenes.Menu(tray.ContextMenuStrip, folder, "tray");
            Require(session != null && !pendingSettings, "Opening details or cancelling an editor cannot change the active session");
        }

        /// <summary>
        /// Проверить фильтр и команды над выделенным сервером без записи личных данных.
        /// </summary>
        /// <param name="folder">Необязательный каталог снимков.</param>
        void CheckProfileCommands(string folder)
        {
            Navigate(DesktopPage.Connections);
            if (folder != null)
                DialogScenes.Modal(this, folder, "add", create.PerformClick);
            CaptureFrame(folder, "connections");
            var list = page.Controls.OfType<ConnectionList>().Single();
            var actions = page.Controls.OfType<TableLayoutPanel>().SelectMany(row => row.Controls.OfType<AppButton>()).ToArray();
            if (folder != null)
            {
                DialogScenes.Menu(list, folder, "connection-menu");
                DialogScenes.Modal(this, folder, "select", actions.Single(button => button.Text == "Выбрать").PerformClick);
            }
            var filter = page.Controls.OfType<Panel>().SelectMany(row => row.Controls.OfType<AppButton>())
                .Single(button => button.Text == "Избранное");
            filter.PerformClick();
            Require(list.Items.Count == 1 && ((ConnectionRecord)list.SelectedItem).Favorite,
                "Filtering must retain just the favourite without changing the active connection");
            filter.PerformClick();
            Require(list.Items.Count == 3 && settings.ActiveId == "paid", "Profile and subscription rows survive filtering");
        }

        /// <summary>
        /// Проверить состояние при отказе ядра и подготовить отключённое окно для навигации.
        /// </summary>
        void CheckHeldSession()
        {
            UpdateSession("HELD", "Сетевое ядро остановлено. Защита действует.");
            Require(connection.GuardActive && checks.Count == 0 && Selected("Видео").Contains("Остановлено"),
                "No stale successful check after an engine failure");
            session = null;
            runningSettings = null;
            isBusy = false;
            checks.Clear();
            decisions.Clear();
            capped.Clear();
            SetStatus("OFF", "Отключено", "Действует обычная сеть.");
            RefreshButtons();
        }

        /// <summary>
        /// Открыть все разделы с клавиатуры на обычном и ограниченном рабочем столе.
        /// </summary>
        /// <param name="folder">Необязательный каталог для снимков с вымышленными данными.</param>
        void CheckNavigation(string folder)
        {
            var msg = new Message();
            foreach (bool compact in new[] { false, true })
            {
                if (compact)
                {
                    ClientSize = MinimumSize;
                    settings.Groups[0].Name = new string('Я', 78);
                    OnSettingsSaved(settings.Copy());
                }
                foreach (DesktopPage target in Enum.GetValues(typeof(DesktopPage)))
                {
                    var key = Keys.Control | (Keys.D1 + (int)target);
                    Require(ProcessCmdKey(ref msg, key) && section == target && page != null, "Keyboard navigation " + target);
                    CaptureFrame(folder, (compact ? "small-" : "page-") + target);
                }
            }
            if (scale == 2f)
            {
                MinimumSize = Size.Empty;
                ClientSize = new Size(1044, 788);
                Navigate(DesktopPage.Home);
                CaptureFrame(folder, "limited-desktop");
                foreach (var target in new[] { DesktopPage.Connections, DesktopPage.Routes, DesktopPage.Traffic })
                {
                    Navigate(target);
                    CaptureFrame(folder, "limited-" + target);
                }
            }
        }

        /// <summary>
        /// Передать пороговые значения через штатный счётчик и сверить отображение всех групп.
        /// </summary>
        /// <param name="folder">Необязательный каталог для снимков.</param>
        void CheckBudgetDisplay(string folder)
        {
            var today = DateTime.Today;
            var plan = new SessionPlan(runningSettings);
            var archive = TrafficStorage.Archive;
            var meter = new TrafficMeter(plan, archive.Seed(settings.Limits, today), today);
            var flow = new TrafficFlow(new EngineApi.Connection
            {
                Inbound = "tun-in",
                Outbound = "out-paid",
                Domain = "chatgpt.com",
                ChainList = { "via-work" }
            });
            Require(meter.Add(flow, 0, 5600000000L, today), "One threshold at 80%");
            var warning = meter.Drain().Single();
            Require(warning.Alerts.Count == 1, "The warning must appear only once");
            archive.Add(warning);
            RefreshOverview(true);
            var budget = overview.Controls.OfType<BudgetCard>().Single();
            Require(overview.Controls.OfType<OverviewCard>().All(row => row.Bottom <= budget.Top),
                "Daily group totals must appear above the period meter");
            Require(budget.AccessibleDescription.Contains("80%"), "Warning visible on the overview");
            CaptureFrame(folder, "warning");

            Require(meter.Add(flow, 0, 2000000000L, today), "Stop at 100%");
            var final = meter.Drain().Single();
            Require(final.Alerts.Count == 0, "No repeated warning at 100%");
            archive.Add(final);
            UpdateSession("CAPS", string.Join(",", meter.Blocked(today)));
            UpdateSession("ROUTE", RouteReport.Encode("work", runningSettings.Revision,
                new RouteDecision(ExitRoute.Block, "Исчерпан лимит подключения.", limitedProfile: "paid")));
            UpdateSession("PARTIAL", "work");
            RefreshOverview(true);
            Require(budget.AccessibleName.Contains("Приостановлено") && decisions["video"].Selected == "de" &&
                decisions["bank"].Selected == ExitRoute.Direct, "Only the paid group must close");
            Require(banner.AccessibleDescription.Contains("Рабочий") && banner.AccessibleDescription.Contains("Новый период"),
                "A cap identifies the package and renewal date");
            CaptureFrame(folder, "capped");
            var unavailable = decisions["work"].WithAccounting(capped);
            UpdateSession("ROUTE", RouteReport.Encode("work", runningSettings.Revision, unavailable));
            UpdateSession("PARTIAL", "work");
            RefreshOverview(true);
            Require(Selected("Работа").Contains("Архив") && banner.AccessibleDescription.Contains("хранилище"),
                "Accounting failure must not look like exhaustion");
        }
    }
}
