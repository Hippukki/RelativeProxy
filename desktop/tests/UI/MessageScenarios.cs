// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelativeProxy;

/// <remarks>Формы, короткие вопросы и результаты действий в одном сеансе.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить размеры сообщений, возврат к черновику и работу уведомлений без доступа к сети.
    /// </summary>
    /// <param name="model">Клиент с тестовыми данными.</param>
    /// <param name="view">Окно с применёнными шаблонами.</param>
    /// <returns>Отмена черновика и возврат к исходной странице.</returns>
    private static async Task Messages(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        var overlay = Find<SheetOverlay>(view).Single();
        var editor = new ProfileEditor(model, null);
        var pending = editor.Show();
        var name = editor.Sheet.Items.OfType<TextField>().First();
        name.Value = "Черновик";
        await Layout(view);
        Require(overlay.Panel.HorizontalAlignment == HorizontalAlignment.Right &&
            overlay.Panel.VerticalAlignment == VerticalAlignment.Stretch, "Editor stays docked");
        await Click(view, "Как выбрать протокол");
        await WaitForSheet(host, "HTTP или HTTPS?");
        await Capture(view, "protocol-help");
        Require(overlay.Panel.HorizontalAlignment == HorizontalAlignment.Center &&
            overlay.Panel.VerticalAlignment == VerticalAlignment.Center &&
            !overlay.Cancel.IsVisible && overlay.Confirm.IsVisible, "Help is a centered single-action dialog");
        await Click(view, "Понятно");
        Require(host.Current == editor.Sheet && name.Value == "Черновик" && !pending.IsCompleted,
            "Help preserves the original draft and does not submit it");

        host.Notify("Прокси отвечает · 71 мс");
        await Layout(view);
        Require(view.Feedback.IsVisible && !view.Feedback.IsHitTestVisible && host.Current == editor.Sheet &&
            overlay.Panel.HorizontalAlignment == HorizontalAlignment.Right, "Result doesn't create a new panel");
        await Capture(view, "proxy-notice");
        double original = view.Width;
        view.Width = 664;
        await Layout(view);
        Require(view.Feedback.IsVisible && view.Feedback.TranslatePoint(default, overlay).X + view.Feedback.ActualWidth <=
            overlay.Panel.TranslatePoint(default, overlay).X + 1, "Narrow notice stays clear of the editor");
        view.Width = original;
        var answer = host.Ask("Переподключиться?", "Текущие соединения прервутся.", "Переподключить");
        await Layout(view);
        Require(!view.Feedback.IsVisible && overlay.Cancel.IsVisible && overlay.Panel.ActualHeight < 300,
            "Short questions use only the space needed and supersede the notification");
        Require(view.HandleKey(Key.Escape, ModifierKeys.None) && !await answer &&
            host.Current == editor.Sheet && name.Value == "Черновик", "Esc cancels just the question");
        host.Back();
        await pending;

        var writing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var choice = HttpWarning.Ask(host, ["Рабочий · http://proxy.example:8080"], "Проверить", () => writing.Task);
        var dialog = host.Current;
        dialog.Items.OfType<ToggleField>().Single().Value = true;
        await Capture(view, "http-warning");
        var accepted = dialog.Accept(host);
        host.Back();
        Require(host.Current == dialog && !choice.IsCompleted, "Cannot cancel an already confirmed write");
        writing.SetResult(true);
        await accepted;
        Require(await choice && host.IsIdle, "The confirmed choice is applied once");

        var guard = model.GuardInfo();
        await Capture(view, "guard-info");
        host.Back();
        await guard;

        await ProviderDetails(model, view, overlay);
        var longMessage = host.Tell("Сведения", string.Join(Environment.NewLine, Enumerable.Repeat("Строка", 100)));
        await Layout(view);
        Require(overlay.Scroll.ScrollableHeight > 0 && overlay.Confirm.IsVisible &&
            overlay.Panel.ActualHeight <= 481, "Long text scrolls separately from the action");
        host.Back();
        await longMessage;
        Require(host.IsIdle, "All message levels closed");
    }

    /// <summary>
    /// Разделить показания поставщика, даты и состав подписки, сохранив предупреждения после обновления.
    /// </summary>
    /// <param name="model">Клиент с тестовыми данными.</param>
    /// <param name="view">Окно приложения.</param>
    /// <param name="overlay">Отображение текущего окна сведений.</param>
    /// <returns>Закрытие сведений без изменений настроек.</returns>
    private static async Task ProviderDetails(MainViewModel model, MainWindow view, SheetOverlay overlay)
    {
        var host = model.Sheets;
        var empty = SubscriptionEditor.Details(new SubscriptionRecord { Name = "Подписка" });
        Require(empty.Items.Count == 1 && empty.Items.Single() is NoteItem, "One message for missing provider data");
        var now = new DateTimeOffset(2026, 12, 31, 20, 57, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var editor = new SubscriptionEditor(model, new SubscriptionRecord
        {
            Name = "Подписка", LastSuccess = now, LastAttempt = now, Expires = now + 864000,
            Download = 0, Upload = null, Total = 10000000000L, Result = "Получено серверов · 12"
        }).Sheet;
        var usage = editor.Items.OfType<ProviderUsage>().Single();
        Require(usage.Download == new ProviderVolume("0", "Б") && usage.Upload == new ProviderVolume("Нет данных", null) &&
            usage.Limit == "10 ГБ", "Unknown and zero remain distinct");
        Require(!editor.IsDialog && editor.Items.OfType<LocalDateItem>().Select(d => d.Label).SequenceEqual(["Обновлено", "Действует до"]),
            "A successful refresh shows its date only once");
        Require(editor.Items.OfType<NoteItem>().Any(item => item.Text == "Получено серверов · 12"), "Other status formats remain intact");
        var failed = SubscriptionEditor.Details(new SubscriptionRecord
        {
            Name = "Подписка", LastSuccess = now, LastAttempt = now + 60, Result = "Сервер не ответил"
        });
        Require(failed.Items.OfType<LocalDateItem>().Last().Label == "Последняя попытка" &&
            failed.Items.OfType<NoteItem>().Last() is { Tone: "Gold", Text: "Сервер не ответил" },
            "The failed attempt and its warning are separate from the last successful refresh");
        const string warning = "Ответ неполный, прежние серверы сохранены.";
        var partial = SubscriptionEditor.Details(new SubscriptionRecord { Name = "Подписка", Result = "Получено 9 из 11. " + warning });
        Require(partial.Items.OfType<ProviderServers>().Single().OfTotal == "из 11 записей" &&
            partial.Items.OfType<HintItem>().Single() == new HintItem(warning, true), "Server counts do not hide update warnings");
        var details = SubscriptionEditor.Details(new SubscriptionRecord
        {
            Name = "Облако", LastSuccess = now, LastAttempt = now,
            Expires = new DateTimeOffset(2027, 6, 28, 17, 8, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            Download = 28129000000L, Upload = 0, Result = "Получено 18 из 21"
        });
        var showing = host.Open(details);
        await Capture(view, "provider-details");
        var labels = Find<TextBlock>(overlay.Body).Where(t => t.IsVisible).Select(t => t.Text).ToHashSet();
        Require(details.IsDialog && !overlay.Cancel.IsVisible && overlay.Confirm.IsVisible &&
            labels.Contains("28,129") && labels.Contains("ГБ") && labels.Contains("0") && labels.Contains("Нет данных") &&
            labels.Contains("Совместимые серверы") && labels.Contains("18") && labels.Contains("из 21 записи"),
            "Provider volumes, unknown limit and compatible server count are visible");
        host.Back();
        await showing;
    }
}
