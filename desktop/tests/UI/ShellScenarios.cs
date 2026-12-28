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
        var profiles = (MenuItem)menu.Items[1];
        var connect = (MenuItem)menu.Items[2];
        Require(menu.Items.Count == 5 && profiles.IsEnabled == !active, "Tray profile availability");
        Require((string)connect.Header == (active ? "Отключить" : "Подключить") && connect.IsEnabled, "Tray action");
        Require(profiles.Items.OfType<MenuItem>().Single(item => item.IsChecked).Header.ToString() == "Рабочий",
            "Active manual profile shown in the tray");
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
        model.Sheets.Back();
        await Layout(view);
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
}
