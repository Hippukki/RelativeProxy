// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <remarks>Проверки привязок, панелей DesignLab и сценариев работы пользователя.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Нажать именно видимую кнопку через её механизм автоматизации.
    /// </summary>
    /// <param name="view">Окно.</param>
    /// <param name="name">Название или текст.</param>
    /// <returns>Обработка команды.</returns>
    private static async Task Click(MainWindow view, string name)
    {
        await Layout(view);
        var button = Find<Button>(view).FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
            (AutomationProperties.GetName(b) == name || b.Content as string == name));
        Require(button != null, "Missing button " + name);
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Layout(view);
    }

    /// <summary>
    /// Дождаться смены панели с ограничением времени.
    /// </summary>
    /// <param name="host">Контекст форм.</param>
    /// <param name="name">Ожидаемая форма.</param>
    /// <returns>Открытая панель.</returns>
    private static async Task<SheetViewModel> WaitForSheet(SheetHost host, string name)
    {
        var clock = Stopwatch.StartNew();
        while (host.Current?.Title != name && clock.ElapsedMilliseconds < 5000)
            await Task.Delay(20);
        Require(host.Current?.Title == name, $"Expected {name}, current {host.Current?.Title}, error {host.Current?.Error}");
        return host.Current;
    }

    /// <summary>
    /// Проверить ширину списка при сжатии и восстановлении окна, включая вложенные списки.
    /// </summary>
    /// <param name="window">Окно приложения или журнала.</param>
    /// <param name="area">Панель с прокручиваемым содержимым.</param>
    /// <returns>Восстановление исходной высоты.</returns>
    private static async Task ResizeLists(Window window, FrameworkElement area)
    {
        var lists = Find<ScrollContentPresenter>(area)
            .Where(item => item.IsVisible && item.TemplatedParent is ScrollViewer { Name: not "PART_ContentHost" })
            .Select(item => (View: item, Width: item.ActualWidth)).ToArray();
        Require(lists.Length > 0, "Expected a scrollable area in " + window.Title);
        foreach (double height in new[] { window.MinHeight, window.Height })
        {
            window.Height = height;
            await Layout(window);
            foreach (var list in lists)
                Require(list.Width > 0 && Math.Abs(list.View.ActualWidth - list.Width) < 1,
                    $"Resizing {window.Title} changed the width of a list at {height}");
        }
    }

    /// <summary>
    /// Проверить команды строк, навигацию мышью и раздельное состояние групп.
    /// </summary>
    /// <param name="model">Сеанс.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task Interaction(MainViewModel model, MainWindow view)
    {
        await Click(view, "Подключения");
        var connections = (ConnectionsViewModel)model.Page;
        Require(connections.Current?.Id == "paid" && connections.Current.Status == "71 мс", "Selected paid reading");
        await Click(view, "Избранное");
        Require(connections.Rows.Single().Favorite && model.Settings.ActiveId == null && model.Settings.Rest.Target == "direct", "Filtering changes selection only");
        await Click(view, "Избранное");
        Require(connections.Rows.Length == 3, "Restore all connections");
        connections.Query = "Финляндия";
        Require(connections.Rows.Single().Id == "fi", "Search by country");
        connections.Query = "Моя подписка";
        Require(connections.Rows.Length == 2, "Search by source");
        connections.Query = "";
        connections.Current = connections.Rows.Single(r => r.Id == "paid");
        await Click(view, "Другие действия");
        await Capture(view, "connection-menu");
        var surface = Find<Border>(view).Single(border => border.Name == "ListSurface");
        Require(!surface.IsEnabled && surface.Background is SolidColorBrush { Color.A: 0 },
            "Disabled connection list stays transparent under the panel");
        model.Sheets.Back();
        await Click(view, "Назначить группе");
        var assignment = model.Sheets.Current;
        var choices = assignment.Items.OfType<ChoiceField>().Single();
        Require(!assignment.CanApply && choices.Index < 0 && !choices.Options.Contains("Банк"),
            "The user picks a route explicitly, always-direct exceptions are protected");
        await Capture(view, "select");
        choices.Index = 0;
        await assignment.Accept(model.Sheets);
        var draft = await WaitForSheet(model.Sheets, "Остальной трафик");
        var output = draft.Items.OfType<ServerSelection>().Single();
        Require(output.Selected?.Id == "paid" && output.Connection.Options[output.Connection.Index] == "Свои подключения",
            "The route editor suggests a concrete server");
        model.Sheets.Back();
        Require(model.Settings.Rest.Target == "direct", "Cancelling assignment preserves routing");
        await Click(view, "Подключения");
        await Click(view, "Добавить");
        await Capture(view, "add");
        await Click(view, "Прокси вручную");
        Require(model.Sheets.Current.Title == "Новый профиль", "Manual editor opened from XAML");
        await Capture(view, "manual");
        model.Sheets.Back();
        await Click(view, "Маршруты");
        var routes = (RoutesViewModel)model.Page;
        Require(Find<Button>(view).Count(b => b.IsVisible && AutomationProperties.GetName(b) == "Действия группы") == 3,
            "Each editable group has a menu, default has none");
        await Click(view, "Действия группы");
        await Capture(view, "group-menu");
        var actions = model.Sheets.Current.Items.OfType<ActionItem>().Select(item => item.Label).ToArray();
        Require(actions.Contains("Отключить группу") && actions.Contains("Заблокировать трафик"),
            "The group menu separates skipping a rule from blocking its traffic");
        model.Sheets.Back();
        model.Connection.Report("ROUTE", "video|fi|Новый выход");
        Require(routes.Groups.Single(r => r.Name == "Видео").Output.Detail.Contains("Хельсинки"), "Live route update");
        model.Connection.Report("ROUTE", "video|de|Выход восстановлен");
        Require(routes.Groups.Single(r => r.Name == "Видео").Output.Detail.Contains("Франкфурт"), "Recovery");
        await Click(view, "Каталог");
        await WaitForSheet(model.Sheets, "Каталог сервисов");
        await Capture(view, "catalog");
        var search = model.Sheets.Current.Items.OfType<TextField>().First();
        search.Value = "YouTube";
        Require(model.Sheets.Current.Items.OfType<ChoiceField>().Single().Options.Count > 0, "Catalog search");
        await Click(view, "Состав набора");
        await Capture(view, "catalog-details");
        model.Sheets.Back();
        await Layout(view);
        Require(search.Value == "YouTube", "Search draft restored after nested details");
        model.Sheets.Back();
        await Click(view, "Трафик");
        var graph = Find<TrafficChart>(view).Single();
        Require(graph.Days.Sum(day => day.Total) == 2400000000L, "Billing period total");
        Require(graph.DayAt(new Point(21, 100)) == 0 && graph.DayAt(new Point(graph.ActualWidth - 21, 100)) == graph.Days.Length - 1,
            "First and last day hit test");
        void KeyPress(Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(graph), 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent };
            graph.RaiseEvent(args);
            Require(args.Handled, "Chart handles " + key);
        }
        KeyPress(Key.End);
        Require(graph.Selected == graph.Days.Length - 1, "Last day");
        KeyPress(Key.Left);
        Require(graph.Selected == graph.Days.Length - 2, "Previous day");
        KeyPress(Key.Home);
        KeyPress(Key.Right);
        Require(graph.Selected == 1, "Next day");
        KeyPress(Key.Escape);
        Require(graph.Selected == -1, "Return to full period");
        await Click(view, "7 дней");
        Require(graph.Days.Length == 7, "Seven days");
        await Click(view, "Сегодня");
        Require(graph.Days.Length == 1, "One day");
        await Capture(view, "today");
        var traffic = (TrafficViewModel)model.Page;
        traffic.Limits[0].Command.Execute(null);
        await Capture(view, "limit");
        model.Sheets.Back();
        await Click(view, "Журнал");
        var log = view.OwnedWindows.OfType<JournalWindow>().Single();
        await Capture(log, "journal");
        await ResizeLists(log, log.Rows);
        var journal = (JournalViewModel)log.DataContext;
        journal.Filter = 3;
        Require(journal.Events.Cast<JournalEntry>().All(entry => entry.Level == "ERROR") &&
            journal.Levels.All(label => !label.Any(char.IsDigit)), "Counts are separate from level names");
        model.LogsCommand.Execute(null);
        Require(view.OwnedWindows.OfType<JournalWindow>().Single() == log && journal.Filter == 3, "Reuse journal window");
        journal.Filter = 0;
        Require(journal.Selected != null && !string.IsNullOrEmpty(journal.Selected.Raw), "Journal event details");
        log.Close();
        await Click(view, "Регион Chrome");
        await Capture(view, "chrome");
        model.Sheets.Back();
        await Click(view, "Защита при обрыве");
        Require(!model.Sheets.Current.Items.OfType<ActionItem>().Any(item => item.Label == "Восстановить сеть"),
            "No recovery while connected");
        model.Sheets.Back();
        await Click(view, "Обзор");
    }

    /// <summary>
    /// Проверить повторное открытие и отмену редактора с изменениями общего пула.
    /// </summary>
    /// <param name="model">Сеанс.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Завершение проверок.</returns>
    private static async Task Editors(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        var data = model.Settings;
        var before = data.Copy();
        before.Groups.Add(new RouteGroup
        {
            Id = "docs",
            Name = "Документы",
            Target = "pool",
            Reference = "europe",
            Items = { new RouteMember("domain", "documentation.example") }
        });
        await model.SaveAsync(before);
        var edit = new GroupEditor(model, before.Groups.First(g => g.Id == "video"), async (next, key) =>
        {
            Require(next.Groups.Single(g => g.Id == key).GroupColor == "mint", "Style retained when editing server pool");
            var changes = RouteReview.ChangedGroups(before, next, key, null).Select(group => group.Id);
            Require(changes.SequenceEqual(["video", "docs"]), "Preview includes both users of the shared pool");
            var plan = new SessionPlan(next);
            Require(plan.Index.Match(null, "youtube.com").Group.Id == "video", "Cancelled membership edit is discarded");
            Require(plan.Routes.Single(r => r.Id == key).Servers.Single() == "fi", "Country pin restricts exits");
            return await RouteReview.Confirm(model, before, next, key);
        });
        var pending = host.Open(edit.Sheet);
        await Capture(view, "group");
        var appearance = edit.Sheet.Items.OfType<GroupAppearance>().Single();
        await Click(view, "Оформление группы");
        var styleSheet = await WaitForSheet(host, "Оформление группы");
        var picker = styleSheet.Items.OfType<GroupStylePicker>().Single();
        Require(picker.Icons.Count() == 64 && picker.Colors.Length == 12, "All group symbols and colors");
        await Capture(view, "group-style");
        picker.Query = "ракет";
        Require(picker.Icons.Single().Id == "rocket", "Symbol lookup");
        await Click(view, "Ракета");
        await Click(view, "Мятный");
        Require(picker.Preview.Icon.Id == "rocket" && picker.Preview.Color.Id == "mint", "Live style preview");
        await Click(view, "Подбирать цвет автоматически");
        Require(picker.Preview.Color.Id == "red" && picker.Icon == "rocket", "Reset just the color");
        host.Back();
        await Layout(view);
        Require(appearance.Icon == null && appearance.Color == null, "Discard local style changes");
        await Click(view, "Оформление группы");
        await WaitForSheet(host, "Оформление группы");
        await Click(view, "Мятный");
        await Click(view, "Готово");
        await Layout(view);
        Require(appearance.Color == "mint" && before.Groups.Single(g => g.Id == "video").GroupColor == null,
            "Accepted group style is local to the unsaved route");
        var composition = edit.Sheet.Items.OfType<ActionItem>().Single(item => item.Label == "Сервисы, домены и программы");
        var choose = ((IAsyncRelayCommand)composition.Command).ExecuteAsync(null);
        var members = await WaitForSheet(host, "Состав группы");
        var services = members.Items.OfType<SelectionField>().Single();
        services.Query = "youTube";
        Require(services.Matches.Any(item => item.Id == "youtube") && services.Values.Contains("twitch"),
            "Search preserves selected services outside the results");
        services.Matches.First(item => item.Id == "youtube").Selected = false;
        host.Back();
        await choose;
        var command = edit.Sheet.Items.OfType<ActionItem>().Single(item => item.Label == "Изменить группу серверов");
        var changePool = ((IAsyncRelayCommand)command.Command).ExecuteAsync(null);
        var pool = await WaitForSheet(host, "Группа серверов");
        await ServerPoolSelection(view, pool);
        var field = pool.Items.OfType<ChoiceField>().Single(f => f.Label == "Выбор выхода");
        field.Index = field.Options.ToList().IndexOf("Только Финляндия");
        Require(field.Index >= 0, "Country option");
        await pool.Accept(host);
        await changePool;
        var recovery = edit.Sheet.Items.OfType<ChoiceField>().Single(f => f.Label == "Если сервер недоступен");
        recovery.Index = recovery.Options.ToList().IndexOf("Перейти на резервный сервер");
        Require(!edit.Sheet.Items.OfType<ServerSelection>().Any(), "Backup respects the pinned country");
        recovery.Index = 0;
        var submit = edit.Sheet.Accept(host);
        await WaitForSheet(host, "Перед применением");
        await Capture(view, "review");
        host.Back();
        await submit;
        await Layout(view);
        Require(host.Current == edit.Sheet && field.Options[field.Index] == "Только Финляндия" && before.Pools.Single().Country == null,
            "Cancelled review preserves unsaved draft and original pool");
        host.Back();
        Require(!await pending, "Dismiss editor");
        var direct = new GroupEditor(model, before.Groups.Single(g => g.Id == "bank"), (_, _) => Task.FromResult(false));
        Require(!direct.Sheet.Items.OfType<RouteModeField>().Any(), "Existing application exception stays direct");
        var assignment = new GroupEditor(model, before.Groups.Single(g => g.Id == "work"), (_, _) => Task.FromResult(false));
        var mode = assignment.Sheet.Items.OfType<RouteModeField>().Single();
        var primary = assignment.Sheet.Items.OfType<ServerSelection>().Single();
        Require(primary.Selected?.Id == "paid" && primary.Server.Options.Count == 1, "Manual connection selected");
        primary.Connection.Index = 1;
        Require(primary.Selected == null && primary.Server.Options.Count == 2, "Source change clears the old server");
        primary.Server.Index = 0;
        var failure = assignment.Sheet.Items.OfType<ChoiceField>().Single();
        failure.Index = failure.Options.ToList().IndexOf("Перейти на резервный сервер");
        var backup = assignment.Sheet.Items.OfType<ServerSelection>().Last();
        backup.Connection.Index = 1;
        Require(backup.Server.Options.Count == 1 && backup.Server.Options[0].Contains("Хельсинки"),
            "Primary server is not offered as backup");
        mode.Selected = mode.Options.Single(option => option.Key == "direct");
        Require(!assignment.Sheet.Items.OfType<ServerSelection>().Any() && !assignment.Sheet.Items.Contains(failure),
            "Direct routing hides both server choices and recovery options");
        var fallback = new GroupEditor(model, before.Rest, (_, _) => Task.FromResult(false));
        Require(!fallback.Sheet.Items.OfType<SelectionField>().Any(), "No conditions on default route");
        var inspector = new RouteInspector(model, []);
        var selection = inspector.Show(null);
        var fields = host.Current.Items.OfType<TextField>().ToArray();
        fields[0].Value = "www.youtube.com";
        Require(inspector.Selected?.Id == "video" && host.Current.CanApply, "Subdomain match");
        await Capture(view, "inspector");
        fields[1].Value = "bank.exe";
        Require(inspector.Selected?.Id == "bank", "Direct application priority");
        fields[1].Value = "";
        fields[0].Value = "similar-youtube.com";
        Require(inspector.Selected?.Id == ExitRoute.Default, "Domain boundary");
        fields[0].Value = "";
        Require(inspector.Selected == null && !host.Current.CanApply, "Cleared match");
        fields[0].Value = "chatgpt.com";
        fields[0].Value = "invalid host";
        Require(inspector.Selected == null && !host.Current.CanApply, "Invalid input clears match");
        host.Back();
        Require(await selection == null, "No edit after cancel");
        var subscription = before.Subscriptions.Single();
        var editor = new SubscriptionEditor(model, subscription);
        var panel = editor.Sheet;
        var open = host.Open(panel);
        await Capture(view, "subscription");
        var password = Find<PasswordBox>(view).Single(f => f.IsVisible);
        Require(password.Password == subscription.Url && !Find<TextBox>(view).Any(f => f.Text == subscription.Url),
            "Only the masked field may present the provider URL");
        panel.Items.OfType<TextField>().First().Value = " Северный ";
        panel.Items.OfType<ToggleField>().Single().Value = true;
        await Click(view, "Сохранить без обновления");
        Require(await open.WaitAsync(TimeSpan.FromSeconds(5)), "Offline subscription editing");
        var saved = model.Settings.Subscriptions.Single();
        Require(saved.Name == "Северный" && subscription.Name == "Моя подписка" && saved.Url == subscription.Url &&
            saved.Auto && saved.LastAttempt == 0 && saved.SendDeviceId, "Offline change retains HWID consent and original URL");
        var profile = new ProfileEditor(model, model.Settings.Connections.Single(c => c.Id == "paid"));
        var manual = profile.Show();
        await Capture(view, "manual-saved");
        Require(Find<PasswordBox>(view).Count(p => p.IsVisible) == 2, "Login and password masked");
        host.Back();
        await manual;
        var transfer = new TransferEditor(host, model.Settings, [new PairNetwork("Loopback", IPAddress.Loopback, IPAddress.Loopback)]);
        var transferTask = transfer.Show(() => model.Settings.Copy());
        await Capture(view, "transfer");
        await ResizeLists(view, Find<SheetOverlay>(view).Single().Scroll);
        var transferSheet = host.Current;
        Require(transferSheet.Items.OfType<ChoiceField>().Count() == 1, "Only the network needs a choice");
        var profiles = transferSheet.Items.OfType<SelectionField>().First();
        Require(profiles.Values.Length == 0, "Transfer requires an explicit selection");
        profiles.Matches.First().Selected = true;
        var review = transferSheet.Accept(host);
        await WaitForSheet(host, "Состав переноса");
        await Capture(view, "transfer-review");
        host.Back();
        await review;
        host.Back();
        await transferTask;
        var qr = TransferEditor.MakeQr("RP2:test-only");
        Require(qr.IsFrozen && qr.PixelWidth == 604, "WPF QR render");
    }
}
