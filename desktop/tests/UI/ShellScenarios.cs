// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelativeProxy;

/// <remarks>Команды оболочки и признаки защиты без регистрации в трее или запроса UAC.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Контекстное меню должно отражать состояние сеанса на момент открытия.
    /// </summary>
    /// <param name="window">Окно клиента.</param>
    /// <param name="active">Ожидается работающий туннель.</param>
    private static void Menu(MainWindow window, bool active)
    {
        var menu = window.CreateMenu();
        var routes = (MenuItem)menu.Items[1];
        var connect = (MenuItem)menu.Items[2];
        Require(menu.Items.Count == 5 && routes.IsEnabled && routes.Items.Count == 0 &&
            (string)routes.Header == "Настроить маршруты…", "Tray opens routes without a profile switch");
        Require((string)connect.Header == (active ? "Отключить" : "Подключить") && connect.IsEnabled, "Tray action");
        menu.Measure(new Size(400, 500));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        Require(menu.ActualWidth > 100 && menu.ActualHeight > 90, "Tray template rendered");
    }

    /// <summary>
    /// Пройти горячие клавиши и отменить подтверждение отключения.
    /// </summary>
    /// <param name="model">Клиент в памяти.</param>
    /// <param name="view">Окно приложения.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task ShellCommands(MainViewModel model, MainWindow view)
    {
        Menu(view, true);
        foreach (var target in Enum.GetValues<DesktopPage>())
        {
            Require(view.HandleKey(Key.D1 + (int)target, ModifierKeys.Control) && model.Section == target, "Ctrl navigation " + target);
            await Layout(view);
        }
        Require(view.HandleKey(Key.K, ModifierKeys.Control), "Open inspector");
        var inspector = await WaitForSheet(model.Sheets, "Проверить маршрут");
        Require(!view.HandleKey(Key.D1, ModifierKeys.Control) && model.Section == DesktopPage.Traffic, "Block background shortcut");
        Require(view.HandleKey(Key.Escape, ModifierKeys.None) && inspector.Closed, "Escape closes active panel");
        await Layout(view);
        Require(model.OpenFromChrome("www.youtube.com"), "Explicit Chrome navigation");
        var browser = await WaitForSheet(model.Sheets, "Проверить маршрут");
        Require(browser.Items.OfType<TextField>().Select(field => field.Value)
            .SequenceEqual(new[] { "www.youtube.com", "chrome.exe" }), "Chrome host and application prefilled");
        Require(!model.OpenFromChrome("example.org") && model.Sheets.Current == browser, "Preserve current editor");
        Require(browser.Items.OfType<ActionItem>().Any(item => item.Label == "Домены программы"), "App domains belong in Ctrl+K");
        var preview = new DomainQuery("www.youtube.com", ["js.stripe.com"], true, null);
        var busy = await model.InspectDomains(preview, default);
        Require(busy.Contains("busy") && model.Sheets.Current == browser, "Never replace an open editor");
        model.Sheets.Back();
        await Layout(view);
        await DomainEditor(model);
        Require(view.HandleKey(Key.L, ModifierKeys.Control), "Journal shortcut");
        var journal = view.OwnedWindows.OfType<JournalWindow>().Single();
        Require(journal.IsVisible && model.Sheets.IsIdle, "Journal opens in a separate window");
        ApplicationCommands.Close.Execute(null, journal);
        view.HandleKey(Key.D1, ModifierKeys.Control);
        await Layout(view);
        var button = Find<Button>(view).First(b => AutomationProperties.GetName(b) == "Видео");
        string help = AutomationProperties.GetHelpText(button);
        Require(help.Contains("Германия") && help.Contains("34 мс") && help.Contains("8,7 ГБ"), "Accessible route details");
        var confirm = model.Connect();
        await WaitForSheet(model.Sheets, "Отключить все маршруты?");
        await Capture(view, "disconnect");
        model.Sheets.Back();
        await confirm;
        Require(model.Connected && model.CanConnect && model.ConnectionAction == "Отключить", "Cancellation keeps session active");
        var exit = model.Exit();
        await WaitForSheet(model.Sheets, "Выйти из Relative Proxy?");
        model.Sheets.Back();
        await exit;
        Require(model.Running != null && model.ConnectionAction == "Отключить", "Cancellation prevents exit");
        model.Connection.Report("PROBING", "default");
        Require(model.Detail == "Проверка общего маршрута…", "Probing retires previously confirmed route");
        model.Connection.Report("ROUTE", "default|direct|Проверено");
        Require(model.Detail.Contains("Напрямую"), "Default route restored on confirmation");
        Require(view.HandleKey(Key.F11, ModifierKeys.None) && view.WindowState == WindowState.Maximized, "Fullscreen");
        Require(view.HandleKey(Key.Escape, ModifierKeys.None) && view.WindowState == WindowState.Normal, "Restore after F11");
        view.WindowState = WindowState.Maximized;
        await Layout(view);
        var work = SystemParameters.WorkArea;
        if (SystemParameters.VirtualScreenWidth == SystemParameters.PrimaryScreenWidth &&
            SystemParameters.VirtualScreenHeight == SystemParameters.PrimaryScreenHeight)
            Require(view.ActualHeight <= work.Height + 1 && view.ActualWidth <= work.Width + 1,
                "Maximized window stays inside the work area");
        view.HandleKey(Key.F11, ModifierKeys.None);
        view.HandleKey(Key.Escape, ModifierKeys.None);
        Require(view.WindowState == WindowState.Maximized, "Restore maximized window after F11");
        view.WindowState = WindowState.Normal;
        await Layout(view);
        var notice = new TrayNotice("Часть маршрутов недоступна", "Видео · нет разрешённых серверов", () => { });
        Require(!notice.ShowInTaskbar && !notice.ShowActivated && notice.Topmost, "Background warning must not activate");
        notice.Close();
    }

    /// <summary>
    /// Пройти переход из расширения и отменить черновик, не меняя маршрут и настройки.
    /// </summary>
    /// <param name="model">Клиент с тестовыми группами и локальным каталогом.</param>
    /// <returns>Закрытие вложенных панелей.</returns>
    private static async Task DomainEditor(MainViewModel model)
    {
        var host = model.Sheets;
        var original = model.Settings;
        var query = new DomainQuery("www.youtube.com", ["js.stripe.com"], false, null);
        string reply = await model.InspectDomains(query, default);
        Require(reply.Contains("\"id\":\"stripe\"") && !reply.Contains("youtube") && host.IsIdle,
            "Lookup returns only catalog hints without opening Windows UI");
        var changed = await model.InspectDomains(query with { Preview = true, Service = "youtube" }, default);
        Require(changed.Contains("changed") && host.IsIdle, "Revalidate the selected service");
        var opened = await model.InspectDomains(query with { Preview = true }, default);
        Require(opened.Contains("opened"), "Explicit draft from Chrome");
        var target = await WaitForSheet(host, "Добавить в группу");
        var group = target.Items.OfType<ChoiceField>().Single();
        Require(group.Options[group.Index].Contains("Видео"), "Suggest the saved group of the top-level site");
        var edit = target.Accept(host);
        var editor = await WaitForSheet(host, "Изменить группу");
        Require(editor.Items.OfType<ActionItem>().Any(item => item.Detail?.Contains("js.stripe.com") == true),
            "Draft includes only the selected host");
        host.Back();
        await edit;
        host.Back();
        Require(host.IsIdle && model.Settings == original &&
            original.Groups.All(entry => entry.Items.All(item => item.Name != "js.stripe.com")),
            "Cancellation leaves the stored rules untouched");

        static RouteObservation Seen(string app, string domain) => new(new TrafficFlow(
            [ExitRoute.RoutePrefix + "video"], ExitRoute.OutboundPrefix + "de", "tun-in", domain, "", app));
        var program = new ProgramDomains(model, model.Connection.Active, [
            Seen("player.exe", "js.stripe.com"), Seen("player.exe", "m.stripe.network"), Seen("other.exe", "other.test")
        ]);
        var inspection = program.Show("player.exe");
        var list = await WaitForSheet(host, "Домены программы");
        var row = list.Items.OfType<ActionItem>().Single();
        Require(row.Label.EndsWith(" · 2", StringComparison.Ordinal) && row.Detail.Contains("Видео"),
            "One service and its actual route, excluding other applications");
        row.Command.Execute(null);
        var addresses = host.Current.Items.OfType<SelectionField>().Single();
        Require(addresses.Values.Length == 0, "Several observed hosts require explicit selection");
        host.Dismiss(list);
        await inspection;
    }
}
