// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <remarks>Явный выбор данных для телефона до создания сеанса обмена.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить независимость согласий, возврат к черновику и состав при скрытых поиском отметках.
    /// </summary>
    /// <param name="view">Окно с тестовыми данными.</param>
    /// <param name="host">Стек открытых панелей.</param>
    /// <param name="sheet">Редактор выбора.</param>
    /// <param name="source">Сохранённая подписка с двумя серверами.</param>
    /// <returns>Возврат к исходному редактору без показа QR.</returns>
    private static async Task TransferOptions(MainWindow view, SheetHost host, SheetViewModel sheet, SubscriptionRecord source)
    {
        var profiles = sheet.Items.OfType<ConnectionSelectionField>().Single();
        var options = sheet.Items.OfType<TransferChecks>().Single();
        var rules = options.Choices.Single(item => item.Label == "Правила и маршруты");
        var limits = options.Choices.Single(item => item.Label == "Настройки лимитов");
        var links = (IAsyncRelayCommand)options.ChooseLinks;
        var overlay = Find<SheetOverlay>(view).Single();
        Require(profiles.Values.Length == 0 && !sheet.CanApply && !overlay.Confirm.IsEnabled &&
            !rules.Value && !limits.Value && options.LinkStatus == "Не передавать", "Explicit opt-ins by default");
        Require(Find<CheckBox>(overlay.Body).Count(box => box.IsVisible && box.DataContext is ToggleField) == 2,
            "Rules and limits have separate checkboxes");
        limits.Value = true;
        Require(!sheet.CanApply, "Limits alone cannot be sent");
        double height = view.Height;
        view.Height = view.MinHeight;
        await Layout(view);
        var list = Find<ConnectionScrollViewer>(overlay.Body).Single();
        list.ScrollToEnd();
        await Layout(view);
        double offset = list.VerticalOffset;
        Require(offset > 0, "Compact transfer has a scrollable connection list");
        await Click(view, "Ссылки на подписки");
        var panel = await WaitForSheet(host, "Ссылки на подписки");
        Require(!panel.Items.OfType<TransferChecks>().Single().Choices.Single().Enabled, "An unrelated link is disabled");
        host.Back();
        await links.ExecutionTask;
        await Layout(view);
        Require(Find<ConnectionScrollViewer>(overlay.Body).Single().VerticalOffset == offset,
            "Returning from link permissions restores the inner list position");
        view.Height = height;
        await Layout(view);

        var server = profiles.Matches.Single(option => option.Id == "de");
        var paid = profiles.Matches.Single(option => option.Id == "paid");
        server.Selected = true;
        var cancel = links.ExecuteAsync(null);
        var draft = host.Current.Items.OfType<TransferChecks>().Single().Choices.Single();
        Require(draft.Enabled && !draft.Value && draft.Label == source.Name, "Selecting a server never grants access to the subscription");
        draft.Value = true;
        host.Back();
        await cancel;
        Require(options.LinkStatus == "Не передавать", "Back discards unconfirmed link access");

        var allow = links.ExecuteAsync(null);
        host.Current.Items.OfType<TransferChecks>().Single().Choices.Single().Value = true;
        await Capture(view, "transfer-consent");
        Require(!Find<TextBlock>(overlay.Body).Any(block => block.Text.Contains(source.Url)), "No URL in the consent panel");
        await host.Current.Accept(host);
        await allow;
        Require(options.LinkStatus == source.Name, "Only the approved source is listed");
        paid.Selected = true;
        rules.Value = true;
        await Capture(view, "transfer-selected");
        profiles.Query = "Финляндия";
        Require(profiles.Matches.All(option => !option.Selected) && sheet.CanApply, "Hidden selection remains transferable");
        var review = sheet.Accept(host);
        var preview = await WaitForSheet(host, "Состав переноса");
        var summary = preview.Items.OfType<TransferReview>().Single();
        await Capture(view, "transfer-review");
        Require(summary.Profiles.Select(item => item.Id).ToHashSet().SetEquals(["de", "paid"]) &&
            summary.Details.Single(item => item.Label == "Лимиты").Value.Contains(paid.Name) &&
            summary.Details.Single(item => item.Label == "Ссылки на подписки").Value == source.Name,
            "Review includes hidden profiles and only the applicable limits and sources");
        var labels = Find<TextBlock>(overlay.Body).Where(block => block.IsVisible).Select(block => block.Text).ToHashSet();
        Require(labels.Contains(server.Name) && labels.Contains(paid.Name) && labels.Contains("Ссылки на подписки") &&
            labels.Contains(source.Name), "Both selected profiles and approved source are rendered in the review");
        Require(preview.Items.OfType<HintItem>().Any(hint => hint.Warning && hint.Text.Contains("Хельсинки")) &&
            !Find<TextBlock>(overlay.Body).Any(block => block.Text.Contains(source.Url)), "Unselected route target warning, no URL");
        await Click(view, "Назад");
        await review;
        Require(host.Current == sheet && profiles.Query == "Финляндия" && profiles.Values.Length == 2,
            "Back preserves the query and all checked servers");
        server.Selected = false;
        server.Selected = true;
        Require(options.LinkStatus == "Не передавать", "Re-selecting a source cannot restore revoked link access");
        server.Selected = paid.Selected = false;
        Require(sheet.CanApply && sheet.FooterHint.Contains("только правила"), "Rules can travel alone");
        var rulesOnly = sheet.Accept(host);
        var rulesPreview = await WaitForSheet(host, "Состав переноса");
        await Layout(view);
        Require(rulesPreview.Items.OfType<TransferReview>().Single().Profiles.Length == 0 &&
            Find<TextBlock>(overlay.Body).Any(block => block.IsVisible && block.Text == "Без профилей и паролей"),
            "Rules-only review shows no credentials");
        host.Back();
        await rulesOnly;
    }
}
