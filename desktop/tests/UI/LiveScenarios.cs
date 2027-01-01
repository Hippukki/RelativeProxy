// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <remarks>Получение событий рабочего процесса и проверки отложенных изменений.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Стрелка остаётся справа от текста даже при переносе предупреждения на несколько строк.
    /// </summary>
    /// <param name="view">Окно с карточкой активного сеанса.</param>
    /// <param name="wrapped">Ожидается многострочная подпись.</param>
    private static void CheckStatusArrow(MainWindow view, bool wrapped)
    {
        var home = Find<HomeView>(view.ContentArea).Single();
        var command = ((HomeViewModel)home.DataContext).StatusDetailsCommand;
        var button = Find<Button>(home.StatusPanel).Single(b => b.Command == command);
        var label = Find<TextBlock>(button).Single();
        var arrow = Find<System.Windows.Shapes.Path>(button).Single(p => p.IsVisible);
        var position = arrow.TranslatePoint(default, label);
        Require((label.ActualHeight > label.LineHeight + 1) == wrapped && label.ActualWidth > 0 &&
            arrow.Data != null && arrow.ActualWidth > 0 && position.X >= label.ActualWidth &&
            Math.Abs(position.Y + arrow.ActualHeight / 2 - label.ActualHeight / 2) <= 1 &&
            arrow.TranslatePoint(default, button).X + arrow.ActualWidth <= button.ActualWidth + 1,
            "The status arrow must stay beside the text and inside the button");
    }

    /// <summary>
    /// Выполнить переходы подтверждения, замены, блокировки и возврата основного сервера.
    /// </summary>
    /// <param name="model">Текущий клиент.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Завершение последовательности.</returns>
    private static async Task LiveScenarios(MainViewModel model, MainWindow view)
    {
        var home = (HomeViewModel)model.Page;
        RouteLabel Output(string id) => home.Rows.Single(r => r.Group.Id == id).Output;
        void Status(string tag, string detail = "Проверено") => model.Connection.Report(tag, detail);
        Require(Output("video").Detail.Contains("Франкфурт") && Output("work").Detail.Contains("Рабочий"), "Per-group selection");
        var projection = home.Frame;
        home.Refresh(true, true, null);
        Require(ReferenceEquals(home.Frame, projection), "Repeated readings reuse the globe");
        Status("ROUTE", RouteReport.Encode("video", "stale", new RouteDecision("fi", "Старая ревизия")));
        Require(model.Decisions["video"].Selected == "de", "Stale worker revision rejected");
        Status("ROUTE", "video|fi|Основной сервер недоступен");
        home.Refresh(true, true, null);
        Require(Output("video").Detail.Contains("Хельсинки") && Output("work").Detail.Contains("Рабочий") &&
            !ReferenceEquals(projection, home.Frame), "Backup changes only the affected route");
        await Capture(view, "backup");
        CheckStatusArrow(view, false);
        Status("ROUTE", "video|stopped|Все разрешённые серверы недоступны");
        Status("PARTIAL", "video");
        Require(Output("video").Title == "Остановлено" && home.Frame.Links.Length == 1 && Output("bank").Title == "Напрямую",
            "Partial failure leaves direct and paid routes");
        await Capture(view, "partial");
        double width = view.Width;
        view.Width = view.MinWidth;
        await Capture(view, "partial-narrow");
        CheckStatusArrow(view, true);
        view.Width = width;
        home.Rows.Single(row => row.Group.Id == "video").Open.Execute(null);
        await Capture(view, "recovery");
        model.Sheets.Back();
        Status("ROUTE", "video|de|Доступ восстановлен");
        Status("ONLINE");
        Require(Output("video").Country == "DE" && home.Frame.Links.Length == 2, "All exits resumed");
        await Capture(view, "recovered");
        var saved = model.Settings.Copy();
        var work = saved.Groups.Single(group => group.Id == "work");
        work.Target = "direct";
        work.Reference = null;
        saved.Limits.Single().Day = DateTime.Today.AddDays(-8).Day;
        await model.SaveAsync(saved);
        Require(model.Pending && Output("work").Country == "NL" && model.Running.Revision != model.Settings.Revision, "Save while active");
        await Capture(view, "pending");
        home.Budgets.Single().Open.Execute(null);
        await ((TrafficViewModel)model.Page).Ready;
        Require(((TrafficViewModel)model.Page).Days.Sum(p => p.Total) == 2400000000L, "Live cycle cannot change early");
        model.Navigate(DesktopPage.Routes);
        var inspect = model.VerifyRoute(work);
        string Notes() => string.Join("\n", model.Sheets.Current.Items.Select(item => item switch
        {
            NoteItem note => note.Text,
            DestinationCard { Value: { } result } => result.Label + " " + result.Title + " " + result.Detail,
            _ => ""
        }));
        await model.InspectorReady;
        Require(Notes().Contains("СЕЙЧАС") && Notes().Contains("около 1 ГБ") && Notes().Contains("ПОСЛЕ ПЕРЕПОДКЛЮЧЕНИЯ") &&
            Notes().Contains("0 ГБ"), "Live and deferred costs shown separately");
        await Capture(view, "costs");
        Status("PROBING", "work");
        Require(Notes().Contains("Ждём подтверждения выхода") && !Notes().Contains("около 1 ГБ"), "No old measurement while probing");
        Status("ROUTE", "work|paid|Снова доступен");
        Require(Notes().Contains("Снова доступен"), "Live inspector updated");
        model.Sheets.Back();
        await inspect;
        model.Navigate(DesktopPage.Connections);
        var next = model.Settings.Copy();
        next.Connections.Single(c => c.Id == "paid").Name = "Работа";
        await model.SaveAsync(next);
        var connections = (ConnectionsViewModel)model.Page;
        Require(connections.Current.Status == "71 мс", "Labels keep a compatible reading");
        next = model.Settings.Copy();
        next.Connections.Single(c => c.Id == "paid").Server = new ServerSpec("https", "paid.example", 443, "changed", "demo");
        await model.SaveAsync(next);
        Require(!connections.Current.Available && connections.Current.Address == "—", "Changed credentials retire the old reading");
        next = model.Settings.Copy();
        next.Connections.Single(c => c.Id == "paid").Server = new ServerSpec("https", "changed.example", 443, "fixture", "demo");
        await model.SaveAsync(next);
        Require(!connections.Current.Available && model.Checks["paid"].Milliseconds == 71, "Actual exit remains measured independently");
        model.Navigate(DesktopPage.Home);
        home = (HomeViewModel)model.Page;
        var today = DateTime.Today;
        var meter = new TrafficMeter(new SessionPlan(model.Running), model.Archive.Seed(model.Running.Limits, today), today);
        var flow = ConnectionTracker.Flow(new EngineApi.Connection
        {
            Inbound = "tun-in",
            Outbound = "out-paid",
            Domain = "chatgpt.com",
            ChainList = { "via-work" }
        });
        Require(meter.Add(flow, 0, 5600000000L, today), "One threshold at 80%");
        var warning = meter.Drain().Single();
        Require(warning.Alerts.Count == 1, "One alert per warning");
        model.Archive.Add(warning);
        home.Refresh(true, true, null);
        await home.UsageReady;
        Require(home.Budgets.Single().Message.Contains("80%"), "Warning visible on the overview");
        await Capture(view, "warning");
        Require(meter.Add(flow, 0, 2000000000L, today), "Stop at 100%");
        var final = meter.Drain().Single();
        Require(final.Alerts.Count == 0, "No repeated warning at 100%");
        model.Archive.Add(final);
        Status("CAPS", string.Join(",", meter.Blocked(today)));
        var blocked = new RouteDecision(ExitRoute.Block, "Исчерпан лимит подключения.", limitedProfile: "paid");
        Status("ROUTE", RouteReport.Encode("work", model.Running.Revision, blocked));
        Status("PARTIAL", "work");
        await home.UsageReady;
        Require(home.Budgets.Single().Message.Contains("Приостановлено") && model.Decisions["video"].Selected == "de" &&
            model.Decisions["bank"].Selected == ExitRoute.Direct, "Only the paid group must close");
        Require(model.Detail.Contains("Рабочий") && model.Detail.Contains("Новый период"), "Cap shows profile and renewal");
        await Capture(view, "capped");
        Status("ROUTE", RouteReport.Encode("work", model.Running.Revision, blocked.WithAccounting(model.Capped)));
        Status("PARTIAL", "work");
        Require(Output("work").Detail.Contains("Архив") && model.Detail.Contains("хранилище"), "Accounting error differs from exhaustion");
        Status("HELD", "Сетевое ядро остановлено. Защита действует.");
        Require(model.GuardTone == "Mint" && model.Checks.Count == 0 && Output("video").Title == "Остановлено" &&
            home.Frame.Links.Length == 0, "Retire all readings after held failure");
        await Capture(view, "held");
        await Offline(model);
        Require(model.Running == null && !model.Pending && model.Settings.Connections.Single(c => c.Id == "paid").Server.Host == "changed.example",
            "Session stopped, deferred snapshot applied");
    }

    /// <summary>
    /// Проверить, что при перетаскивании одной границы содержимое не прыгает в обратную сторону.
    /// </summary>
    /// <param name="model">Модель с подключениями, группами и историей трафика.</param>
    /// <param name="view">Окно с применёнными шаблонами WPF.</param>
    /// <returns>Завершение серии измерений.</returns>
    private static async Task ResizePages(MainViewModel model, MainWindow view)
    {
        view.Width = 800;
        foreach (var target in Enum.GetValues<DesktopPage>())
        {
            view.Height = 960;
            model.Navigate(target);
            await Layout(view);
            var connections = Find<ConnectionsView>(view.ContentArea).FirstOrDefault();
            FrameworkElement content = connections == null ? view.ContentArea : connections.Servers;
            var viewport = Find<ScrollContentPresenter>(content).First();
            double width = viewport.ActualWidth;
            double height = viewport.ActualHeight;
            double windowHeight = view.ActualHeight;
            foreach (int next in new[] { 780, 710, 671, 670, 669, 640, 638, 637, 636, 620, 560, 620, 670, 710, 780 })
            {
                view.Height = next;
                await Layout(view);
                // Windows может ограничить запрошенные 960 DIP рабочей областью.
                // Поэтому даже переход к 780 DIP на маленьком экране иногда увеличивает окно.
                double change = view.ActualHeight - windowHeight;
                double delta = viewport.ActualHeight - height;
                if (next == 780)
                    Console.WriteLine($"{target}: window {windowHeight} → {view.ActualHeight}, viewport {height} → {viewport.ActualHeight} DIP.");
                Require(Math.Abs(viewport.ActualWidth - width) < 1, $"Changing height moved {target} sideways at {next}");
                Require(delta >= Math.Min(change, 0) - 1 && delta <= Math.Max(change, 0) + 1,
                    $"Vertical jump on {target} at {next}: window {windowHeight} → {view.ActualHeight}, viewport {height} → {viewport.ActualHeight} DIP");
                height = viewport.ActualHeight;
                windowHeight = view.ActualHeight;
            }
        }

        model.Navigate(DesktopPage.Connections);
        view.Height = 560;
        view.Width = 664;
        await Layout(view);
        var card = Find<ConnectionsView>(view.ContentArea).Single().DetailPanel;
        Require(Grid.GetRow(card) == 1, "Narrow window keeps the selection below the list");
        bool movedRight = false;
        double pageWidth = view.ContentArea.ActualWidth;
        foreach (int next in new[] { 720, 789, 790, 828, 837, 875, 876, 920, 968, 977, 1100 })
        {
            view.Width = next;
            await Layout(view);
            if (next == 876) await Capture(view, "expanding-menu");
            Require(view.ContentArea.ActualWidth >= pageWidth - 1, $"Page narrowed while expanding at {next}");
            pageWidth = view.ContentArea.ActualWidth;
            bool onRight = Grid.GetColumn(card) == 1;
            Require(!movedRight || onRight, $"Selection returned below the list at {next}");
            movedRight = onRight;
        }
        Require(movedRight, "Wide window has room for the selection beside the list");
    }

    /// <summary>
    /// Измерить переключения и проверить крупную отрисовку, короткое и узкое окна.
    /// </summary>
    /// <param name="model">Модель.</param>
    /// <param name="view">Настоящее окно WPF.</param>
    /// <returns>Окончание теста.</returns>
    private static async Task Layouts(MainViewModel model, MainWindow view)
    {
        await ResizePages(model, view);
        var watch = Stopwatch.StartNew();
        var timings = new System.Collections.Generic.List<double>();
        var pages = Enum.GetValues<DesktopPage>();
        foreach (var (w, h) in new[] { (1140, 814), (1100, 796), (875, 640), (664, 560), (1440, 960) })
        {
            view.Width = w;
            view.Height = h;
            foreach (var target in pages)
            {
                watch.Restart();
                model.Navigate(target);
                await Layout(view);
                timings.Add(watch.Elapsed.TotalMilliseconds);
                Require((view.MenuLayout == NavigationLayout.Icons) == (w < 876), "Responsive navigation at " + w);
                var content = (FrameworkElement)view.Content;
                var screen = Find<ContentControl>(content).Single(c => c.Name == "ContentArea");
                Require(screen.ActualWidth >= 500 && screen.ActualHeight > 420, "Missing content at " + w);
                var shell = Find<DockPanel>(content).Single(p => p.Name == "Shell");
                var rail = Find<Border>(shell).Single(p => p.Name == "Rail");
                var buttons = Find<Button>(rail).OrderBy(b => b.TranslatePoint(default, rail).Y).ToList();
                Require(buttons.Count == 10 && buttons[0] == view.MenuToggle, "Menu toggle and nine navigation actions at " + w);
                CheckBrand(view);
                for (int i = 1; i < buttons.Count; i++)
                {
                    var previous = buttons[i - 1];
                    var top = buttons[i].TranslatePoint(default, rail).Y;
                    Require(top >= previous.TranslatePoint(default, rail).Y + previous.ActualHeight - 1,
                        $"Navigation overlap at {w} {target} {i}");
                }
                Require(Find<ScrollViewer>(screen).All(scroll => scroll.ComputedHorizontalScrollBarVisibility != Visibility.Visible),
                    $"Horizontal scrolling at {w} on {target}");
                if (w == 1140 || w == 664)
                {
                    foreach (var scale in new[] { 1.0, 1.25, 1.50, 2.0 })
                        await Capture(view, (w == 664 ? "small-" : "page-") + target, scale);
                }
            }
        }
        timings.Sort();
        Console.WriteLine($"WPF navigation and layout ({timings.Count} samples) median {timings[timings.Count / 2]:F1} ms, " +
            $"max {timings[^1]:F1} ms, managed memory {GC.GetTotalMemory(true) / 1048576d:F1} MiB.");
        view.MinWidth = 522;
        view.MinHeight = 394;
        view.Width = 522;
        view.Height = 394;
        foreach (var target in pages)
        {
            model.Navigate(target);
            await Capture(view, "limited-" + target, 2);
            Require(view.ActualWidth < 525 && view.ActualHeight < 397 && view.Viewport.ActualWidth >= 663 &&
                view.Viewport.ActualHeight >= 559, $"Limited workspace {target} {view.ActualWidth} x {view.ActualHeight}");
        }
        var prefs = model.Preferences();
        await Capture(view, "limited-Settings", 2);
        var submit = Find<Button>(view).Single(b => b.IsVisible && b.Content as string == "Готово");
        var bottom = submit.TranslatePoint(new Point(0, submit.ActualHeight), view).Y;
        Require(bottom <= view.ActualHeight && bottom > 0, "Panel footer must stay within the limited workspace");
        model.Sheets.Back();
        await prefs;
        view.MinWidth = 664;
        view.MinHeight = 560;
        view.Width = 1140;
        view.Height = 814;
        model.Navigate(DesktopPage.Home);
    }
}
