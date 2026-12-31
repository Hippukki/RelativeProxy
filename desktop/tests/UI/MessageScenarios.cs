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

        var details = new SheetViewModel("Подписка", "Понятно") { ShowCancel = false, IsDialog = true };
        SubscriptionEditor.AddSummary(details, new SubscriptionRecord());
        Require(details.Items.Count == 1 && details.Items.Single() is NoteItem, "One message for missing provider data");
        details.Items.Clear();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SubscriptionEditor.AddSummary(details, new SubscriptionRecord
        {
            LastSuccess = now, LastAttempt = now, Expires = now + 864000,
            Download = 0, Upload = null, Total = 10000000000L, Result = "Получено серверов · 12"
        });
        var facts = details.Items.OfType<FactItem>().ToDictionary(item => item.Label, item => item.Value);
        Require(facts["Получено"] == "0 Б" && facts["Отправлено"] == "Нет данных", "Unknown and zero remain distinct");
        Require(facts.ContainsKey("Данные обновлены") && !facts.ContainsKey("Последняя попытка"),
            "A successful refresh shows its date only once");
        var showing = host.Open(details);
        await Capture(view, "provider-details");
        host.Back();
        await showing;
        var longMessage = host.Tell("Сведения", string.Join(Environment.NewLine, Enumerable.Repeat("Строка", 100)));
        await Layout(view);
        Require(overlay.Scroll.ScrollableHeight > 0 && overlay.Confirm.IsVisible &&
            overlay.Panel.ActualHeight <= 481, "Long text scrolls separately from the action");
        host.Back();
        await longMessage;
        Require(host.IsIdle, "All message levels closed");
    }
}
