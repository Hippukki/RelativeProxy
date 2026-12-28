// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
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
        Require(profiles.Current.Favorite && !active.Active.Favorite && !model.Pending,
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
        await model.Connection.EndAsync();
        Require(!model.Pending && model.Settings.Groups.Any(group => group.Id == "added"), "Apply on stop");

        var one = ConnectedExample();
        one.Single = true;
        using var single = Create(one, log, folder);
        single.Connection.Begin(new SessionPlan(single.Settings.Copy()), false);
        single.Connection.Report("ROUTE", "bank|direct|Исключение");
        single.Navigate(DesktopPage.Routes);
        routes = (RoutesViewModel)single.Page;
        Require(Detail("video").Contains("Группа выключена") && !Detail("work").Contains("Проверка"),
            "Single connection mode excludes disabled groups");
        Require(routes.Exceptions.Single().Output.Detail.Contains("Сейчас: Напрямую"),
            "Always-direct rules still have an effective exit");
        await single.EditAsync(data => data.Single = false);
        Require(Detail("video").Contains("После переподключения"), "Leaving single mode is deferred");
        await single.Connection.EndAsync();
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
        var area = new Size(420, 192);
        foreach (var routes in new[]
        {
            new Globe.Routes(null, [("DE", false), ("NL", true)]),
            new Globe.Routes("NL", [("NL", true)]),
            new Globe.Routes("US", [("NL", true), ("NL", false)]),
            new Globe.Routes()
        })
        {
            map.Frame = globe.Project(routes);
            map.Measure(area);
            map.Arrange(new Rect(area));
            map.UpdateLayout();
            var drawing = VisualTreeHelper.GetDrawing(map);
            var waves = drawing.Children.OfType<GeometryDrawing>()
                .Where(item => item.Brush == null && item.Geometry is EllipseGeometry).ToArray();
            Require(waves.Length == map.Frame.Pins.Length, "One wave per country, independent of arcs");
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
