// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <remarks>Просмотр группы и общего маршрута из обзора.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить одинаковые значки типов на двух страницах и компактный режим узкого обзора.
    /// </summary>
    /// <param name="view">Окно с тестовым снимком.</param>
    /// <param name="model">Модель без запущенного туннеля.</param>
    /// <returns>Возврат к исходному размеру и обзору.</returns>
    private static async Task MemberPreviews(MainWindow view, MainViewModel model)
    {
        RouteLine Line(string id) => Find<RouteLine>(view.ContentArea)
            .Single(line => line.DataContext is RouteRow row && row.Group.Id == id);
        void Check(string id, params string[] icons)
        {
            var line = Line(id);
            var drawn = Find<System.Windows.Shapes.Path>(line)
                .Where(path => path.IsVisible && path.Data != null && path.DataContext is MemberSection)
                .Select(path => ((MemberSection)path.DataContext).Icon);
            Require(drawn.SequenceEqual(icons), $"Rule icons for {id} on {model.Page.GetType().Name}");
            var dividers = Find<Border>(line).Where(b => b.Name == "Divider" && b.IsVisible).ToArray();
            Require(dividers.Length == Math.Max(0, icons.Length - 1) &&
                dividers.All(b => b.Margin.Left >= 4 && b.Margin.Right >= 4 && b.ActualHeight > 8),
                $"Separate adjacent rule types for {id} on {model.Page.GetType().Name}");
        }

        double width = view.Width;
        await Capture(view, "members-home");
        Check("work", "LayoutGrid", "Globe", "Monitor");
        Check("video", "LayoutGrid");
        Check("bank", "Monitor");
        Check(ExitRoute.Default);
        var work = (RouteRow)Line("work").DataContext;
        Require(work.Members.Sections[0].More == "+1" &&
            work.Members.Sections.Select(section => section.Count).SequenceEqual(new[] { 2, 1, 2 }) &&
            work.Group.Items.Any(item => item.Kind == "android") && !work.Description.Contains("org.example.mobile"),
            "Independent service, host and Windows counts, Android retained only in data");
        Require(Find<TextBlock>(Line("video")).Any(t => t.IsVisible && t.Text.Contains("YouTube") && t.Text.Contains("Twitch")) &&
            Find<TextBlock>(Line("bank")).Any(t => t.IsVisible && t.Text == "bank.exe"),
            "Names remain visible beside icons for a single type");
        view.Width = 664;
        await Capture(view, "members-narrow");
        Check("work", "LayoutGrid", "Globe", "Monitor");
        Require(Find<MemberStrip>(Line("work")).Single().Compact &&
            Find<TextBlock>(Line("work")).Count(t => t.IsVisible && t.Name == "Count") == 3,
            "The narrow overview keeps one count per type");
        view.Width = width;
        model.Navigate(DesktopPage.Routes);
        await Capture(view, "members-routes");
        Check("work", "LayoutGrid", "Globe", "Monitor");
        Check("video", "LayoutGrid");
        Check("bank", "Monitor");
        Require(Find<TextBlock>(Line("work")).Any(t => t.IsVisible && t.Text == "+1"),
            "Wide routes display the first service and remaining service count");
        var catalog = ServiceCatalog.Read(model.Settings.Catalog);
        var mobile = new RouteGroup { Items = { new RouteMember("android", "org.example.mobile") } };
        var summary = GroupMembersItem.Create(catalog, mobile);
        Require(!summary.HasSections && summary.Description == "Только для Android", "Android-only rule is not an empty rule");
        mobile.Items.Add(new RouteMember("full", "test.example"));
        mobile.Items.Add(new RouteMember("tld", "org"));
        var domains = GroupMembersItem.Create(catalog, mobile).Sections.Single();
        Require(domains.Icon == "Globe" && domains.Count == 2 && domains.Preview == "full:test.example, tld:org",
            "The domain icon covers precise hosts and top-level domains without losing rule type");
        model.Navigate(DesktopPage.Home);
        await Layout(view);
    }

    /// <summary>
    /// Проверить разделение фактического выхода, текущего расхода, условий и отложенных изменений.
    /// </summary>
    /// <param name="folder">Папка изолированного клиента.</param>
    /// <returns>Закрытие сведений, редактора и тестового окна.</returns>
    private static async Task GroupDetails(string folder)
    {
        var data = ConnectedExample();
        var work = data.Groups.Single(group => group.Id == "work");
        work.Name = "Нейросети";
        work.Failure = "immediate";
        work.Items.Add(new RouteMember("windows", "workbench.exe"));
        work.Items.Add(new RouteMember("windows", "code-helper.exe"));
        work.Items.Add(new RouteMember("domain", "models.example"));
        work.Items.Add(new RouteMember("android", "org.example.mobile"));
        var video = data.Groups.Single(group => group.Id == "video");
        video.Failure = "backup";
        video.Backup = "paid";

        using var log = new Journal(Path.Combine(folder, "group-details"));
        using var model = Create(data, log, folder);
        var view = Open(model);
        var host = model.Sheets;
        var overlay = Find<SheetOverlay>(view).Single();
        bool Has(string value) => Find<TextBlock>(overlay.Body).Any(t => t.IsVisible && t.Text == value);
        Task Show(string id) => ((IAsyncRelayCommand)((HomeViewModel)model.Page).Rows.Single(r => r.Group.Id == id).Open)
            .ExecuteAsync(null);
        await Layout(view);
        await MemberPreviews(view, model);
        var idle = Show("work");
        await Layout(view);
        Require(Has("Подключение ещё не проверяли") && !Has("Внешний IP"), "No invented live exit before connecting");
        host.Back();
        await idle;

        Online(model);
        await Layout(view);
        var current = Show("work");
        await Capture(view, "details-group");
        Require(host.Current.IsDetails && overlay.Panel.HorizontalAlignment == HorizontalAlignment.Center &&
            host.Current.Header.Badge == GroupStyle.For(work) && host.Current.Header.Subtitle == "Прокси Рабочий · Свой профиль",
            "Group uses its overview badge and one profile caption");
        Require(Has("203.0.113.8") && Has("71") && Has("мс") && Has("Трафик сегодня") && Has("Сразу остановить трафик") &&
            Has("2 сервиса, 1 домен и 2 программы") && !Has("Программы"), "Only group counts shown by default");
        var toggle = Find<ToggleButton>(overlay.Body).Single(b => b.Name == "Members");
        var peer = new ToggleButtonAutomationPeer(toggle);
        var provider = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle);
        provider.Toggle();
        await Capture(view, "details-members");
        Require(Has("Сервисы") && Has("Программы") && Has("Домены") && Has("models.example") &&
            Has("workbench.exe" + Environment.NewLine + "code-helper.exe"), "Rule types and individual applications are separate");
        provider.Toggle();
        await Layout(view);
        Require(!Has("Программы") && overlay.Confirm.IsVisible, "Members collapse without closing the details");
        host.Back();
        await current;

        var direct = Show(ExitRoute.Default);
        await Capture(view, "details-direct");
        Require(host.Current.Header.Subtitle == "Напрямую" && Has("198.51.100.12") && Has("12") && Has("мс") &&
            Has("При прямом подключении сайт видит ваш IP.") && !Has("Состав группы"), "Direct route has its own reading and IP notice");
        await Click(view, "Настроить маршрут");
        await WaitForSheet(host, "Остальной трафик");
        await Layout(view);
        Require(!host.Current.IsDialog && overlay.Panel.HorizontalAlignment == HorizontalAlignment.Right,
            "The original default route editor stays docked");
        host.Back();
        await direct;
        model.Navigate(DesktopPage.Home);
        await Layout(view);

        model.Connection.Report("ROUTE", "video|paid|Основной выход недоступен");
        var reserve = Show("video");
        await Capture(view, "details-backup");
        Require(host.Current.Header.Subtitle == "Активен резервный выход" && Has("Основной выход") &&
            Has("Сейчас") && Has("203.0.113.8") && !Has("192.0.2.41") && Has("Расходуется пакет резервного прокси."),
            "Paid fallback shows its own reading and a package warning");
        host.Back();
        await reserve;

        model.Connection.Report("PROBING", "work");
        var waiting = Show("work");
        await Layout(view);
        Require(Has("Ждём подтверждения выхода.") && !Has("203.0.113.8"), "Probing does not borrow a cached reading");
        host.Back();
        await waiting;
        model.Connection.Report("ROUTE", "work|paid|Проверено");
        var saved = model.Settings.Copy();
        saved.Groups.Single(group => group.Id == "work").Name = "Новое название";
        await model.SaveAsync(saved);
        var pending = Show("work");
        await Layout(view);
        Require(host.Current.Title == work.Name && host.Current.Items.OfType<HintItem>().Any(h => h.Warning) &&
            Has("203.0.113.8"), "Live group details retain the original snapshot");
        await Click(view, "Настроить группу");
        var editor = await WaitForSheet(host, "Изменить группу");
        Require(!editor.IsDialog && editor.Items.OfType<TextField>().First().Value == "Новое название",
            "Opening the editor uses the saved snapshot");
        host.Back();
        await pending;
        model.Navigate(DesktopPage.Home);
        await Layout(view);

        var stop = new RouteDecision(ExitRoute.Block, "Лимит", limitedProfile: "paid");
        model.Connection.Report("ROUTE", RouteReport.Encode("work", model.Running.Revision, stop));
        var limited = Show("work");
        await Layout(view);
        Require(Has("Остановлено") && Has(stop.StopReason(model.Running)) && !Has("203.0.113.8"),
            "No stale measurement after a hard limit");
        await Click(view, "Расход и лимиты");
        await limited;
        Require(model.Page is TrafficViewModel && host.IsIdle, "Limit action opens traffic instead of editing the route");
        await Offline(model);
        view.Close();
    }
}
