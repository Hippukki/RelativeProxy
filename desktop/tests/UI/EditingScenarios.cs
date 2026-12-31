// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace RelativeProxy;

/// <remarks>Полная проверка от нажатия кнопок до сохранённой ревизии без внешних реквизитов.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Сравнить разные выпуски справочника и убедиться, что видны последствия для программы и общего выхода.
    /// </summary>
    /// <param name="model">Приложение с тестовым каталогом.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Проверка обоих уровней сравнения.</returns>
    private static async Task CatalogChanges(MainViewModel model, MainWindow view)
    {
        var current = Example();
        current.Rest = RouteGroup.Default(false);
        current.Groups.Single(g => g.Id == "work").Items.Add(new RouteMember("windows", "chrome.exe"));
        using var stream = typeof(ClientScenarios).Assembly.GetManifestResourceStream("v2fly-a.yml");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        var older = new CatalogDirectory(new V2FlyRelease("20261224120000", bytes, V2FlyRelease.Digest(bytes)));
        current.Catalog = older.Propose(current).Build();
        var next = current.Copy();
        next.Catalog = CatalogDirectory.Seed.Value.Propose(current).Build();
        var host = model.Sheets;
        var review = RouteReview.Confirm(model, current, next, null);
        var form = await WaitForSheet(host, "Перед применением");
        string summary = string.Join("\n", form.Items.OfType<NoteItem>().Select(item => item.Text));
        Require(summary.Contains("old.delivery.test") && summary.Contains("chrome.exe") &&
            summary.Contains("платный прокси") && summary.Contains("напрямую"), "Impact on application and default destinations");
        await Capture(view, "catalog-review");
        await Click(view, "Все изменения");
        var details = host.Current.Items.OfType<TextField>().Single();
        Require(details.ReadOnly && details.Value.Contains("old.delivery.test") && details.Value.Contains("chrome.exe") &&
            details.Value.Contains("Twitch"), "Complete catalog impact");
        await Capture(view, "catalog-impact");
        host.Back();
        host.Back();
        Require(!await review, "Cancel update");
    }

    /// <summary>
    /// Проверить состав подписки без запроса к сети и отменить открытый редактор.
    /// </summary>
    /// <param name="model">Приложение.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Закрытие предпросмотра.</returns>
    private static async Task Import(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        var settings = model.Settings;
        var source = new SubscriptionRecord { Name = "Север", Url = "https://provider.example/source" };
        var preview = new SubscriptionPreview();
        foreach (var server in settings.Connections.Where(profile => !profile.Server.IsProxy))
            preview.Items.Add(new ImportItem(server.Name, server.Country, server.Id, server.Server));
        preview.Items.Add(new ImportItem("Париж", "FR", null, null, "XHTTP не поддерживается"));
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var change = new SubscriptionChange(settings, source, preview, now);
        var result = SubscriptionEditor.Preview(host, change, preview, now);
        await Capture(view, "import");
        var records = host.Current.Items.OfType<ImportList>().Single();
        Require(records.Entries[0] is { Name: "Франкфурт", Available: true } && !records.Entries[2].Available &&
            records.Entries[2].Detail.Contains("XHTTP"),
            "Import distinguishes supported and skipped servers");
        host.Back();
        Require(await result == null && settings == model.Settings, "Cancelled preview must not persist source");
        var add = new SubscriptionEditor(model, null).Sheet;
        var pending = host.Open(add);
        add.Items.OfType<TextField>().First().Value = "Север";
        add.Items.OfType<TextField>().Last().Value = "http://insecure.example/source";
        await add.Accept(host);
        Require(host.Current == add && !add.Busy && !add.Closed && add.Items.OfType<NoteItem>().Any(item => item.Text.Contains("HTTPS")),
            "Invalid URL rejected locally");
        host.Back();
        Require(!await pending && add.Token.IsCancellationRequested, "Cancellation invalidates the request token");
    }

    /// <summary>
    /// Сохранить профиль через настоящее подтверждение, проверить отмену редактирования и явную замену.
    /// </summary>
    /// <param name="model">Приложение.</param>
    /// <param name="view">Окно для команд.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task Profiles(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        model.Navigate(DesktopPage.Connections);
        var form = new ProfileEditor(model, null);
        var task = form.Show();
        await Layout(view);
        var fields = form.Sheet.Items.OfType<TextField>().ToArray();
        fields[0].Value = "Резерв";
        fields[1].Value = "reserve.example";
        fields[2].Value = "443";
        var passwords = Find<PasswordBox>(view).Where(c => c.IsVisible).ToArray();
        passwords[0].Password = "demo";
        passwords[1].Password = "test-only";
        await Click(view, "Показать или скрыть пароль");
        Require(Find<TextBox>(view).Any(f => f.IsVisible && f.Text == "test-only"), "Explicit password reveal");
        await Click(view, "Показать или скрыть пароль");
        Require(!Find<TextBox>(view).Any(f => f.Text == "test-only"), "Revealed value cleared");
        var submit = form.Sheet.Accept(host);
        var review = await WaitForSheet(host, "Перед применением");
        await review.Accept(host);
        await submit;
        Require(task.IsCompleted || form.Sheet.Closed, "Profile stored after confirmation");
        await task;
        var created = model.Settings.Connections.Single(c => c.Name == "Резерв");
        Require(created.Name == "Резерв" && created.Server.Host == "reserve.example" && created.Server.Password == "test-only" &&
            model.Running == null && model.Settings.ActiveId == null && !new SessionPlan(model.Settings).Servers.ContainsKey(created.Id),
            "Saving a profile does not assign it to any route");
        Require(fields[3].Value == "" && fields[4].Value == "", "Secrets cleared when leaving editor");
        var revision = model.Settings.Revision;
        var edit = new ProfileEditor(model, created);
        var editing = edit.Show();
        edit.Sheet.Items.OfType<TextField>().First().Value = "Новое имя";
        var pending = edit.Sheet.Accept(host);
        await WaitForSheet(host, "Перед применением");
        host.Back();
        await pending;
        host.Back();
        await editing;
        Require(model.Settings.Revision == revision && model.Settings.Connections.Single(c => c.Id == created.Id).Name == "Резерв", "Cancellation preserves profile");
        var page = (ConnectionsViewModel)model.Page;
        page.Current = page.Rows.Single(item => item.Id == created.Id);
        var menu = page.MoreCommand.ExecuteAsync(null);
        await Click(view, "Удалить");
        await menu;
        var remove = await WaitForSheet(host, "Удалить подключение?");
        remove.Items.OfType<ChoiceField>().Single().Index = 1;
        await remove.Accept(host);
        Require(!model.Settings.Connections.Any(c => c.Id == created.Id) && model.Settings.Rest.Target == "direct", "Deleting an unused profile preserves assignments");
    }

    /// <summary>
    /// Сопоставить пустой архив и нулевой расход, проверить подтверждение и снятие лимита без потери истории.
    /// </summary>
    /// <param name="model">Приложение.</param>
    /// <param name="view">Скрытое окно.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task Limits(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        model.Navigate(DesktopPage.Traffic);
        var page = (TrafficViewModel)model.Page;
        var before = model.Settings.Limits.Single();
        var zero = new TrafficSeed { Profile = before.Profile };
        Require(TrafficViewModel.Summary(before, zero).Contains("нет данных"), "Unknown usage");
        zero.Recorded = true;
        Require(TrafficViewModel.Summary(before, zero).Contains("0 Б из"), "Measured zero");
        var work = model.Settings.Connections.Single(c => c.Id == "paid");
        var task = page.EditLimit(work, before);
        var editor = host.Current;
        var field = editor.Items.OfType<TextField>().First();
        field.Value = "-1";
        await editor.Accept(host);
        Require(!string.IsNullOrEmpty(editor.Error) && host.Current == editor, "Invalid limit keeps form open");
        field.Value = "12";
        var cancel = editor.Accept(host);
        await WaitForSheet(host, "Применить лимит?");
        host.Back();
        await cancel;
        Require(model.Settings.Limits.Single().Bytes == before.Bytes && field.Value == "12", "Cancel preserves limit draft");
        var confirm = editor.Accept(host);
        var confirmation = await WaitForSheet(host, "Применить лимит?");
        await confirmation.Accept(host);
        await confirm;
        await task;
        Require(model.Settings.Limits.Single().Bytes == 12000000000L, "Limit committed after confirmation");
        task = page.EditLimit(work, model.Settings.Limits.Single());
        editor = host.Current;
        editor.Items.OfType<ToggleField>().Last().Value = true;
        var remove = editor.Accept(host);
        var deletion = await WaitForSheet(host, "Применить лимит?");
        await deletion.Accept(host);
        await remove;
        await task;
        Require(model.Settings.Limits.Count == 0 && model.Archive.Read(DateTime.Today, DateTime.Today).Single().Rows.Count > 0,
            "Removing limit preserves traffic");
        await Layout(view);
    }

    /// <summary>
    /// Проверить завершение реального сеанса передачи на loopback без разрешения выдачи данных.
    /// </summary>
    /// <param name="model">Сеанс приложения.</param>
    /// <returns>Закрытие слушающего сокета.</returns>
    private static async Task CancelTransfer(MainViewModel model)
    {
        var network = new PairNetwork("Loopback", IPAddress.Loopback, IPAddress.Parse("255.0.0.0"));
        var host = model.Sheets;
        bool sent = false;
        var transfer = new TransferEditor(host, model.Settings, [network]).Show(() => { sent = true; return model.Settings; });
        host.Current.Items.OfType<SelectionField>().First().Matches.First().Selected = true;
        var review = host.Current.Accept(host);
        var confirm = await WaitForSheet(host, "Состав переноса");
        await confirm.Accept(host);
        await review;
        var pair = await WaitForSheet(host, "Перенос на Android");
        for (int i = 0; i < 250 && !pair.Items.OfType<PairImage>().Any(); i++)
            await Task.Delay(20);
        Require(pair.Items.OfType<PairImage>().Any() && !pair.CanApply && !sent, "QR generated, no credentials sent");
        host.Back();
        await transfer.WaitAsync(TimeSpan.FromSeconds(5));
        Require(!sent && host.IsIdle, "Cancel stops the pending server");
    }
}
