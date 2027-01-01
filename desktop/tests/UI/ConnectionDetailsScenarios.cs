// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelativeProxy;

/// <remarks>Карточки подключений и краткая справка о порядке правил.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Открыть сведения из списка, проверить состояния замера и переход в нужную форму без сетевых запросов.
    /// </summary>
    /// <param name="folder">Папка изолированного клиента.</param>
    /// <returns>Закрытие всех окон проверки.</returns>
    private static async Task ConnectionDetails(string folder)
    {
        var data = ConnectedExample();
        var vpn = data.Connections.Single(item => item.Id == "de");
        vpn.Name = "Нидерланды | Мост";
        vpn.Country = "NL";
        vpn.Server = new ServerSpec("vless-tcp", "192.0.2.10", 443, "00000000-0000-4000-8000-000000000001",
            sni: "test.example.org", publicKey: "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA",
            shortId: "0123456789abcdef", fingerprint: "chrome", flow: "xtls-rprx-vision");
        var proxy = data.Connections.Single(item => item.Id == "paid");
        proxy.Server = new ServerSpec("http", "paid.example", 8080, "private-pass", "private-login");
        const string longTitle = "Хельсинки | Резервный сервер для видеосвязи и просмотра фильмов в высоком разрешении";
        data.Connections.Single(item => item.Id == "fi").Name = longTitle;

        using var log = new Journal(Path.Combine(folder, "connection-details"));
        using var model = Create(data, log, folder);
        var view = Open(model);
        var host = model.Sheets;
        model.Navigate(DesktopPage.Connections);
        await Layout(view);
        var overlay = Find<SheetOverlay>(view).Single();
        var page = (ConnectionsViewModel)model.Page;
        bool Has(string value) => Find<TextBlock>(overlay.Body).Any(t => t.IsVisible && t.Text == value);
        Button CopyButton() => Find<Button>(overlay.Body).SingleOrDefault(b => b.IsVisible &&
            AutomationProperties.GetName(b) == "Скопировать IP");

        foreach (var (record, address, delay) in new[] { (vpn, "203.0.113.68", 845), (proxy, "198.51.100.39", 670) })
        {
            page.Current = page.Rows.Single(row => row.Id == record.Id);
            await Layout(view);
            page.Current.Update(new ExitReading(delay, ExitInfo.Decode(address + ",NL")), false);
            var pending = page.DetailsCommand.ExecuteAsync(null);
            var sheet = await WaitForSheet(host, record.Name);
            await Capture(view, record.Manual ? "details-proxy" : "details-vpn");
            Require(sheet.IsDialog && sheet.IsDetails &&
                Find<TextBlock>(overlay.Panel).Any(t => t.IsVisible && t.Text == record.Name) &&
                overlay.Panel.HorizontalAlignment == HorizontalAlignment.Center &&
                overlay.Panel.VerticalAlignment == VerticalAlignment.Center &&
                overlay.Panel.ActualWidth < overlay.ActualWidth && overlay.Panel.ActualHeight < overlay.ActualHeight,
                "Connection details use a compact centered dialog");
            Require(Has("Задержка") && Has(delay.ToString()) && Has("мс") && Has("Внешний IP") && Has(address) &&
                Has("Страна выхода") && Has("Нидерланды"), "Separate exit measurements for " + record.Name);
            var check = sheet.Items.OfType<CheckItem>().Single();
            Require(CopyButton() is { IsEnabled: true, ToolTip: "Скопировать IP", Command: not null } copy &&
                copy.Command == check.Copy && check.Address == address, "Copy action uses the measured IP");
            Require(Has("Проверено") && Has(check.CheckedAt.Date) && Has(check.CheckedAt.Time), "Separate local date and time");
            Require(Has("Протокол") && Has(record.Server.Description) && !Has("Страна профиля") &&
                Has("Группы") && Has(record.Manual ? "Работа" : "Видео"), "Protocol and direct or pool assignments");
            Require(!Find<TextBlock>(overlay.Panel).Any(t => t.Text.Contains("private-") || t.Text.Contains("provider.example")),
                "Credentials and subscription URL are absent from details");
            string action = record.Manual ? "Изменить профиль" : "Настроить подписку";
            Require(overlay.Cancel.IsVisible && overlay.Cancel.Content as string == "Закрыть" &&
                overlay.Confirm.Content as string == action, "Close or edit the selected source");
            await Click(view, action);
            var editor = await WaitForSheet(host, record.Manual ? "Изменить профиль" : "Управление подпиской");
            await Layout(view);
            Require(!editor.IsDialog && overlay.Panel.HorizontalAlignment == HorizontalAlignment.Right &&
                editor.Items.OfType<TextField>().First().Value == (record.Manual ? proxy.Name : data.Subscriptions.Single().Name),
                "The original editor opens with the correct source");
            host.Back();
            await pending;
            Require(host.IsIdle, "Closing the editor returns to the list");
        }

        foreach (var (reading, expired, message) in new[]
        {
            ((ExitReading)null, false, "Подключение ещё не проверяли"),
            (new ExitReading(), false, "Выход не ответил"),
            (new ExitReading(110), false, "Нет данных"),
            (new ExitReading(670, ExitInfo.Decode("198.51.100.39,NL")), true, "Истёк доступ")
        })
        {
            page.Current.Update(reading, expired);
            var pending = page.DetailsCommand.ExecuteAsync(null);
            await Layout(view);
            var check = host.Current.Items.OfType<CheckItem>().Single();
            Require(Has(message) && CopyButton() == null && check.Address == null && check.Copy == null && !Has("198.51.100.39"),
                "No stale IP for " + message);
            Require(Has("Последняя проверка") == (reading is { Available: false }) &&
                Has("Проверено") == (!expired && reading is { Available: true }), "Correct timestamp for " + message);
            if (!expired && reading is { Available: true })
                Require(Has("110") && Has("мс") && Has("Страна профиля") && check.Code == null,
                    "A known profile country does not substitute for an unknown exit");
            Require(view.HandleKey(Key.Escape, ModifierKeys.None), "Escape closes details");
            await pending;
            Require(host.IsIdle, "Cancellation skips the editor");
        }

        model.Navigate(DesktopPage.Routes);
        var rules = ((RoutesViewModel)model.Page).PriorityCommand.ExecuteAsync(null);
        var help = await WaitForSheet(host, "Порядок правил");
        await Capture(view, "details-priority");
        string[] order = ["«Всегда напрямую» для программы", "Самый точный домен", "Правило программы",
            "Общий маршрут для остального трафика"];
        var lines = Find<TextBlock>(overlay.Body).Where(t => t.IsVisible).Select(t => t.Text);
        Require(help.IsDialog && !overlay.Cancel.IsVisible && overlay.Confirm.Content as string == "Понятно" &&
            lines.Where(text => order.Contains(text)).SequenceEqual(order) &&
            lines.Any(text => text.StartsWith("Если программа не распознана")),
            "Routing priorities appear in order on separate lines with a warning");
        await Click(view, "Понятно");
        await rules;
        Require(host.IsIdle, "Priority help returns to routes");

        view.Width = view.MinWidth;
        view.Height = view.MinHeight;
        model.Navigate(DesktopPage.Connections);
        await Layout(view);
        page = (ConnectionsViewModel)model.Page;
        page.Current = page.Rows.Single(row => row.Id == "fi");
        await Layout(view);
        const string ipv6 = "2001:db8:31a2:1400:6a5d:f4ca:abcd:2001";
        page.Current.Update(new ExitReading(115, ExitInfo.Decode(ipv6 + ",FI")), false);
        var narrow = page.DetailsCommand.ExecuteAsync(null);
        await Capture(view, "details-narrow");
        Require(host.Current.Title == longTitle && Has(ipv6) && CopyButton()?.IsEnabled == true && overlay.Scroll.ScrollableWidth == 0 &&
            overlay.Panel.ActualHeight <= overlay.ActualHeight && overlay.Confirm.IsVisible && overlay.Cancel.IsVisible,
            "Long title and IPv6 fit the smallest window with accessible actions");
        await Click(view, "Закрыть");
        await narrow;
        Require(host.IsIdle, "Close returns to connections");
        view.Close();
    }
}
