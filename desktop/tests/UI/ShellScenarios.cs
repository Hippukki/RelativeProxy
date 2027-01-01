// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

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
    /// Проверить строку логотипа после компоновки при разных размерах окна.
    /// </summary>
    /// <param name="view">Окно после завершения изменения ширины.</param>
    private static void CheckBrand(MainWindow view)
    {
        var button = view.MenuToggle;
        var arrow = view.MenuArrow;
        double Center(FrameworkElement element) =>
            element.TranslatePoint(new Point(element.ActualWidth / 2, 0), view.Rail).X;
        Require(button.IsEnabled && button.IsAncestorOf(view.BrandMark) && button.IsAncestorOf(view.Brand) &&
            button.IsAncestorOf(arrow), "The entire brand is one button");
        Require(arrow.IsVisible && arrow.ActualHeight is >= 11 and <= 16 &&
            arrow.Stroke == view.FindResource("Mint"), "Compact mint arrow inside the button");
        if (view.MenuLayout == NavigationLayout.Icons)
        {
            Require(view.BrandViewport.Visibility == Visibility.Collapsed &&
                !view.BrandMark.IsVisible && !view.Brand.IsVisible, "No strip of the logo can remain under the arrow");
            Require(Math.Abs(Center(arrow) - Center(button)) <= 1, "Arrow centered in the collapsed button");
            foreach (var item in Find<Button>(view.Navigation))
            {
                var icon = Find<System.Windows.Shapes.Path>(item).Single(path => path.IsVisible);
                Require(Math.Abs(Center(icon) - Center(arrow)) <= 1 && Math.Abs(Center(item) - Center(icon)) <= 1 &&
                    Math.Abs(item.ActualWidth - button.ActualWidth) <= 1,
                    $"Alignment at {view.Rail.ActualWidth}: arrow {Center(arrow)}, {item.Content} icon {Center(icon)}, " +
                    $"button {Center(item)} width {item.ActualWidth}, toggle width {button.ActualWidth}");
            }
        }
        else
        {
            double left = Center(arrow) - arrow.ActualWidth / 2;
            Require(view.BrandMark.IsVisible && view.BrandMark.ActualWidth == 32 && view.BrandMark.ActualHeight == 32 &&
                Center(view.BrandMark) + 16 <= left, "Full logo beside the menu toggle");
            Require(view.Brand.IsVisible == (view.MenuLayout == NavigationLayout.Expanded), "Brand only in full menu");
            if (view.Brand.IsVisible)
                Require(Center(view.Brand) + view.Brand.ActualWidth / 2 <= left &&
                    view.Brand.TranslatePoint(default, view.BrandViewport).X + view.Brand.ActualWidth <= view.BrandViewport.ActualWidth + 1,
                    "Full name visible before the arrow");
        }
        Require(view.PageFrame.TranslatePoint(default, view.Shell).X >= view.Rail.ActualWidth - 1,
            "The menu has its own column");
    }

    /// <summary>
    /// Проверить ручной режим, возврат к адаптивному меню и доступность подписей в самом узком окне.
    /// </summary>
    /// <param name="model">Сеанс с настройками в памяти.</param>
    /// <param name="view">Главное окно клиента.</param>
    /// <returns>Восстановление исходного размера и страницы обзора.</returns>
    private static async Task ToggleNavigation(MainViewModel model, MainWindow view)
    {
        double original = view.Width;
        var page = model.Page;
        view.Width = 1000;
        await Layout(view);
        double contentWidth = view.ContentArea.ActualWidth;
        await Click(view, "Свернуть меню");
        await WaitForMenu(view, 68);
        Require(model.Local.MenuCollapsed && view.MenuLayout == NavigationLayout.Icons &&
            view.Rail.ActualWidth == 68 && view.ContentArea.ActualWidth >= contentWidth + 139 &&
            model.Page == page, "Manual collapse expands the current page without replacing it");
        CheckBrand(view);
        await Capture(view, "menu-collapsed");
        view.Width = 920;
        await Layout(view);
        CheckBrand(view);
        Require(view.MenuLayout == NavigationLayout.Icons && view.ArrowDirection.ScaleX < 0,
            "Resize keeps manual collapse and the expand arrow");
        view.Width = 664;
        await Layout(view);
        await Click(view, "Развернуть меню");
        await WaitForMenu(view, 116);
        Require(!model.Local.MenuCollapsed && view.MenuLayout == NavigationLayout.Stacked &&
            view.Rail.ActualWidth == 116, "Manual expansion in a narrow window uses stacked labels");
        model.Navigate(DesktopPage.Traffic);
        CheckBrand(view);
        await Capture(view, "menu-narrow-labels");
        var columns = Find<TrafficColumns>(view.ContentArea).First();
        Require(columns.ActualWidth + 1 >= columns.ColumnDefinitions.Sum(column => column.MinWidth),
            "The minimum window with labels still fits all traffic columns");
        view.Width = 1000;
        await Layout(view);
        CheckBrand(view);
        Require(view.MenuLayout == NavigationLayout.Expanded && view.ArrowDirection.ScaleX > 0,
            "Expansion restores the automatic full menu");
        view.Width = 664;
        await Layout(view);
        Require(view.MenuLayout == NavigationLayout.Icons && !model.Local.MenuCollapsed,
            "Automatic collapse does not change the stored preference");
        view.Width = original;
        model.Navigate(DesktopPage.Home);
        await Layout(view);
    }

    /// <summary>
    /// Запросить у настоящего окна ограничения ручной смены размера и границы разворачивания.
    /// </summary>
    /// <param name="window">Главное окно или журнал в обычном режиме.</param>
    private static void CheckWindowBounds(Window window)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var limits = new int[10];
        // MINMAXINFO содержит пять пар координат. WPF запоминает системные пределы в пикселях.
        limits[6] = (int)Math.Round(SystemParameters.MinimumWindowTrackWidth * dpi.DpiScaleX);
        limits[7] = (int)Math.Round(SystemParameters.MinimumWindowTrackHeight * dpi.DpiScaleY);
        limits[8] = (int)Math.Round(SystemParameters.MaximumWindowTrackWidth * dpi.DpiScaleX);
        limits[9] = (int)Math.Round(SystemParameters.MaximumWindowTrackHeight * dpi.DpiScaleY);
        SendMessage(new WindowInteropHelper(window).Handle, 0x0024, IntPtr.Zero, limits); // WM_GETMINMAXINFO
        Require(Math.Abs(limits[6] - window.MinWidth * dpi.DpiScaleX) <= 1 &&
            Math.Abs(limits[7] - window.MinHeight * dpi.DpiScaleY) <= 1,
            $"{window.Title} minimum tracking size: {limits[6]} × {limits[7]}");
        Require(limits[2] > 0 && limits[3] > 0, $"{window.Title} maximized size");
        if (SystemParameters.VirtualScreenWidth == SystemParameters.PrimaryScreenWidth &&
            SystemParameters.VirtualScreenHeight == SystemParameters.PrimaryScreenHeight)
        {
            var work = SystemParameters.WorkArea;
            Require(Math.Abs(limits[2] - work.Width * dpi.DpiScaleX) <= 1 &&
                Math.Abs(limits[3] - work.Height * dpi.DpiScaleY) <= 1 &&
                Math.Abs(limits[4] - work.Left * dpi.DpiScaleX) <= 1 &&
                Math.Abs(limits[5] - work.Top * dpi.DpiScaleY) <= 1, $"{window.Title} maximized work area");
        }
        CheckResizeMessages(window);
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
        CheckWindowBounds(journal);
        ApplicationCommands.Close.Execute(null, journal);
        view.HandleKey(Key.D1, ModifierKeys.Control);
        await Layout(view);
        await ToggleNavigation(model, view);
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
        CheckWindowBounds(view);
        Require(view.HandleKey(Key.F11, ModifierKeys.None) && view.WindowState == WindowState.Maximized, "Fullscreen");
        Require(view.HandleKey(Key.Escape, ModifierKeys.None) && view.WindowState == WindowState.Normal, "Restore after F11");
        CheckWindowBounds(view);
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
