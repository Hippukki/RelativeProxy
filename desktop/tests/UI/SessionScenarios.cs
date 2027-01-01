// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RelativeProxy;

/// <remarks>Согласованность привязок работающего клиента и сохранённых настроек.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Избранное не меняет сеть. Только группы плана могут ждать решения сетевого процесса.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Каталог тестового клиента.</param>
    /// <returns>Проверка команд страницы и подписей текущих выходов.</returns>
    private static async Task FavoriteAndGroups(Journal log, string folder)
    {
        using var model = Create(ConnectedExample(), log, folder);
        Online(model);
        var active = model.Running;
        model.Navigate(DesktopPage.Connections);
        var profiles = (ConnectionsViewModel)model.Page;
        await profiles.StarCommand.ExecuteAsync(null);
        Require(profiles.Current.Favorite && !active.Connections.Single(c => c.Id == "paid").Favorite && !model.Pending,
            "A star changes only the saved list");
        Require(model.Connection.Active.Settings == active && model.Decisions["work"].Selected == "paid",
            "A favorite does not replace the live plan or its decisions");
        await model.EditAsync(data => data.Groups.Add(new RouteGroup
        {
            Id = "added",
            Name = "Новая",
            Target = "direct",
            Items = { new RouteMember("domain", "new.example") }
        }));
        await profiles.StarCommand.ExecuteAsync(null);
        Require(!profiles.Current.Favorite && model.Pending && model.Running == active &&
            model.Settings.Groups.Any(group => group.Id == "added"), "A second star preserves pending rules");
        model.Navigate(DesktopPage.Routes);
        var routes = (RoutesViewModel)model.Page;
        string Detail(string id) => routes.Groups.Single(row => row.Group.Id == id).Output.Detail;
        Require(Detail("added").Contains("После переподключения") && !Detail("added").Contains("Проверка"),
            "A new group is deferred");
        model.Connection.Report("ROUTE", "added|direct|Чужая группа");
        Require(!model.Decisions.ContainsKey("added"), "The running plan does not accept a newly saved group");
        model.Connection.Report("PROBING", "work");
        Require(Detail("work").Contains("Проверка"), "An active route may wait for a fresh measurement");
        model.Connection.Report("ROUTE", RouteReport.Encode("work", active.Revision, new RouteDecision("paid", "Проверено")));
        Require(Detail("work").Contains("Рабочий"), "Original revision remains valid after editing favorites");
        await Offline(model);
        Require(!model.Pending && model.Settings.Groups.Any(group => group.Id == "added"), "Apply on stop");

        var one = ConnectedExample();
        one.Single = true;
        using var single = Create(one, log, folder);
        single.Connection.Begin(new SessionPlan(single.Settings.Copy()));
        single.Connection.Report("ROUTE", "bank|direct|Исключение");
        single.Navigate(DesktopPage.Routes);
        routes = (RoutesViewModel)single.Page;
        Require(Detail("video").Contains("Группа выключена") && !Detail("work").Contains("Проверка"),
            "Single connection mode excludes disabled groups");
        Require(routes.Exceptions.Single().Output.Detail.Contains("Сейчас: Напрямую"),
            "Always-direct rules still have an effective exit");
        Require(single.Settings.ActiveId == null && !single.Settings.Single && single.Settings.Rest.Reference == "paid",
            "The previous selection becomes the concrete default route");
        await single.EditAsync(data => data.Groups.Single(group => group.Id == "video").Disabled = false);
        Require(Detail("video").Contains("После переподключения"), "Leaving single mode is deferred");
        await Offline(single);
    }

    /// <summary>
    /// Перенос сервиса между существующими группами не переносит подтверждение старого сеанса.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Каталог тестового клиента.</param>
    /// <returns>Проверка строк WPF до сохранения, при отложенных правилах и после переподключения.</returns>
    private static async Task MovedService(Journal log, string folder)
    {
        using var model = Create(ConnectedExample(), log, folder);
        var window = Open(model);
        Online(model);
        model.Navigate(DesktopPage.Routes);
        await Layout(window);

        RouteRow Row(string id)
        {
            var line = Find<RouteLine>(window).Single(item => item.DataContext is RouteRow row && row.Group.Id == id);
            var row = (RouteRow)line.DataContext;
            Require(Find<TextBlock>(line).Any(text => text.Text == row.Output.Detail), "Bound route detail for " + id);
            return row;
        }

        const string host = "www.youtube.com";
        var original = model.Connection.Active;
        Require(original.Index.Match(null, host).Group.Id == "video" && Row("video").Detail.Contains("YouTube") &&
            Row("video").Output.Detail.Contains("Сейчас: Франкфурт") && Row("work").Output.Detail.Contains("Сейчас: Рабочий"),
            "The original VPN and proxy exits are confirmed");

        Task MoveYouTube(string from, string to) => model.EditAsync(settings =>
        {
            var source = settings.Groups.Single(group => group.Id == from);
            var target = settings.Groups.Single(group => group.Id == to);
            var youtube = source.Items.Single(item => item.Kind == "service" && item.Name == "youtube");
            source.Items.Remove(youtube);
            target.Items.Add(youtube);
        });
        await MoveYouTube("video", "work");
        await Capture(window, "routes-moved");
        window.Width = 664;
        await Capture(window, "routes-moved-compact");
        Require(model.Pending && model.Connection.Active == original && original.Index.Match(null, host).Group.Id == "video",
            "Saving a move keeps YouTube on the running VPN");
        Require(!Row("video").Detail.Contains("YouTube") && Row("work").Detail.Contains("YouTube"),
            "The editor displays the saved membership");
        foreach (string id in new[] { "video", "work" })
        {
            string detail = Row(id).Output.Detail;
            Require(detail.StartsWith("После переподключения", StringComparison.Ordinal) && !detail.Contains("Сейчас"),
                $"Moved service must defer {id}: {detail}");
        }
        window.Width = 1140;
        await Layout(window);
        Require(Row("bank").Output.Detail.Contains("Сейчас: Напрямую") &&
            Row(ExitRoute.Default).Output.Detail.Contains("Сейчас: Напрямую"), "Unaffected groups stay live");

        model.Connection.Report("PROBING", "work");
        model.Connection.Report("ROUTE", "video|fi|Резерв");
        model.Connection.Report("PROBING", ExitRoute.Default);
        await Layout(window);
        Require(Row("work").Output.Detail.Contains("После переподключения") &&
            Row("video").Output.Detail.Contains("После переподключения") &&
            Row(ExitRoute.Default).Output.Detail.Contains("Проверка…"), "Only unchanged groups display live updates");

        // Возвращаем YouTube после Twitch. Состав снова совпадает, хотя порядок и ревизия другие.
        await MoveYouTube("work", "video");
        await Layout(window);
        Require(Row("video").Output.Detail.Contains("Сейчас: Хельсинки") &&
            Row("work").Output.Detail.Contains("Сейчас: Проверка…"), "Restoring membership reveals the latest live state");
        await MoveYouTube("video", "work");
        await Offline(model);
        model.Navigate(DesktopPage.Home);
        Online(model);
        model.Navigate(DesktopPage.Routes);
        model.Connection.Report("ROUTE", RouteReport.Encode("work", original.Settings.Revision,
            new RouteDecision(ExitRoute.Block, "Старый сеанс")));
        await Capture(window, "routes-reconnected");
        var current = model.Connection.Active;
        Require(!model.Pending && current.Settings.Revision == model.Settings.Revision &&
            current.Index.Match(null, host).Group.Id == "work" && current.Index.Match(null, "www.twitch.tv").Group.Id == "video" &&
            Row("work").Output.Detail.Contains("Сейчас: Рабочий") && Row("video").Output.Detail.Contains("Сейчас: Франкфурт"),
            "Reconnection confirms the saved proxy route for YouTube and the remaining VPN group");
        await Offline(model);
        window.Close();
    }

    /// <summary>
    /// Удерживать загрузку за прошлые сутки. Выбор сегодняшнего дня должен завершиться независимо.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Каталог тестового клиента.</param>
    /// <returns>Проверка неблокирующего чтения, навигации и отбрасывания запоздалого результата.</returns>
    private static async Task SlowHistory(Journal log, string folder)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var today = TrafficDates.Key(DateTime.Today);
        int onUi = 0;
        var archive = new TrafficArchive(day =>
        {
            if (dispatcher.CheckAccess())
                Interlocked.Increment(ref onUi);
            if (day == today)
                return SettingsCodec.Write(SampleToday());
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            return null;
        }, (_, _) => throw new InvalidOperationException());
        var settings = ConnectedExample();
        settings.Limits.Clear();
        using var model = Create(settings, log, folder, history: archive);
        var home = (HomeViewModel)model.Page;
        await home.UsageReady;
        model.Navigate(DesktopPage.Traffic);
        var page = (TrafficViewModel)model.Page;
        page.Periods[1].Select.Execute(null);
        var week = page.Ready;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Periods[0].Select.Execute(null);
            await page.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            Require(onUi == 0 && !week.IsCompleted && page.Days.Length == 1, "The dispatcher can select today during a cold read");
        }
        finally { release.Set(); }
        await week;
        Require(page.Days.Length == 1 && page.Periods[0].Selected, "The first result cannot overwrite the last selection");
    }

    /// <summary>
    /// Сопоставить круги с видимыми странами и проверить снятие часов WPF без изменения карты.
    /// </summary>
    /// <returns>Завершение проверки геометрии и отключения анимации.</returns>
    private static async Task PinWaves()
    {
        var globe = new Globe();
        var map = new GlobeView();
        static IEnumerable<GeometryDrawing> Geometry(Drawing drawing)
        {
            if (drawing is GeometryDrawing item)
                yield return item;
            else if (drawing is DrawingGroup group)
                foreach (var child in group.Children)
                    foreach (var part in Geometry(child))
                        yield return part;
        }

        GeometryDrawing[] Draw(Size size)
        {
            map.Measure(size);
            map.Arrange(new Rect(size));
            map.UpdateLayout();
            return Geometry(VisualTreeHelper.GetDrawing(map)).ToArray();
        }

        foreach (var routes in new[]
        {
            new Globe.Routes(null, [("DE", false), ("NL", true)]),
            new Globe.Routes("NL", [("NL", true)]),
            new Globe.Routes("US", [("NL", true), ("NL", false)]),
            new Globe.Routes()
        })
        {
            map.Frame = globe.Project(routes);
            var drawing = Draw(new Size(420, 192));
            var waves = drawing.Where(item => item.Brush == null && item.Geometry is EllipseGeometry).ToArray();
            Require(waves.Length == map.Frame.Pins.Length, "One wave per country, independent of arcs");
            var resized = Draw(new Size(510, 210));
            Require(drawing.Length > 0 && drawing.Select(item => item.Geometry).SequenceEqual(resized.Select(item => item.Geometry)),
                "Resizing reuses the map, arcs and wave geometries");
        }
        var shape = new EllipseGeometry();
        var brush = new SolidColorBrush(Colors.Aquamarine) { Opacity = 0 };
        GlobeView.Pulse(shape, brush, 200, false, true);
        await Task.Delay(100);
        Require(shape.HasAnimatedProperties && brush.HasAnimatedProperties && shape.RadiusX == shape.RadiusY &&
            shape.RadiusX is >= 5 and <= 18 && brush.Opacity is > 0 and < .75, "The ring expands and fades");
        GlobeView.Pulse(shape, brush, 200, false, false);
        Require(!shape.HasAnimatedProperties && !brush.HasAnimatedProperties && brush.Opacity == 0,
            "No remaining clocks or ring in the background");
    }
}
