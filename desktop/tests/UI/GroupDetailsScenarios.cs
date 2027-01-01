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
            Has("2 сервиса, 2 программы и 1 домен") && !Has("Программы"), "Only group counts shown by default");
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
