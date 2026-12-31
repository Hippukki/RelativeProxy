// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <remarks>Подтверждения HTTP на изолированных профилях, без запуска сети.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить охват резервных серверов, явное согласие, отказ, перезапуск, отзыв и ошибки записи.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Папка тестового каталога.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task HttpConfirmations(Journal log, string folder)
    {
        var data = ConnectedExample();
        data.Connections.Single(record => record.Id == "paid").Server =
            new ServerSpec("http", "paid.example", 8080, "private-pass", "private-login");
        data.Connections.Add(new ConnectionRecord
        {
            Id = "spare", Name = "Резерв", Slot = 2,
            Server = new ServerSpec("http", "spare.example", 3128, "backup-pass", "backup-login")
        });
        var route = data.Groups.Single(group => group.Id == "work");
        route.Failure = "backup";
        route.Backup = "spare";
        bool fail = false;
        byte[] file = null;
        var local = new DesktopPreferences(() => file, bytes =>
        {
            if (fail)
                throw new IOException();
            file = bytes.ToArray();
        });
        using var model = Create(data, log, folder, local: local);
        var host = model.Sheets;
        var primary = model.Settings.Connections.Single(record => record.Id == "paid");
        var spare = model.Settings.Connections.Single(record => record.Id == "spare");
        var start = model.Connect();
        var dialog = await WaitForSheet(host, "HTTP без шифрования");
        var text = string.Join("\n", dialog.Items.OfType<NoteItem>().Select(item => item.Text));
        var toggle = dialog.Items.OfType<ToggleField>().Single();
        Require(dialog.IsDialog && !toggle.Value && text.Contains("paid.example:8080") && text.Contains("spare.example:3128")
            && !text.Contains("private-") && !text.Contains("backup-"), "Show all HTTP routes without credentials");
        toggle.Value = true;
        host.Back();
        await start;
        Require(!local.HasHttpConfirmations && file == null && model.Running == null, "Cancel before starting a tunnel");

        var answer = HttpWarning.Confirm(model, [primary], "Подключить");
        await host.Current.Accept(host);
        Require(await answer && !local.HasHttpConfirmations, "One-time confirmation by default");
        answer = HttpWarning.Confirm(model, [primary], "Проверить");
        host.Current.Items.OfType<ToggleField>().Single().Value = true;
        fail = true;
        await host.Current.Accept(host);
        Require(!answer.IsCompleted && host.Current.Error != null && !local.HasHttpConfirmations, "Failed consent is not cached");
        fail = false;
        await host.Current.Accept(host);
        Require(await answer && local.Confirmed(primary) && !local.Confirmed(spare), "Consent applies only to the listed proxy");
        await local.SetMenuCollapsed(true);
        var restored = new DesktopPreferences(() => file);
        Require(restored.Confirmed(primary) && restored.MenuCollapsed && !Encoding.UTF8.GetString(file).Contains("private-"),
            "Restart restores both preferences without storing credentials");
        Require(!new DesktopPreferences(() => [1, 2, 3]).HasHttpConfirmations, "Unreadable preferences never suppress a warning");

        model.Navigate(DesktopPage.Connections);
        var compare = ((ConnectionsViewModel)model.Page).CompareCommand.ExecuteAsync(null);
        dialog = await WaitForSheet(host, "HTTP без шифрования");
        text = string.Join("\n", dialog.Items.OfType<NoteItem>().Select(item => item.Text));
        Require(!text.Contains("paid.example") && text.Contains("spare.example"), "Bulk check asks only for new proxies");
        host.Back();
        await compare;
        Require(!local.Confirmed(spare), "Bulk cancellation does not grant consent");

        await model.EditAsync(copy => copy.Connections.Single(record => record.Id == "paid").Name = "Новое имя");
        Require(local.Confirmed(primary), "Renaming a profile retains consent");
        var changed = model.Settings.Copy();
        changed.Connections.Single(record => record.Id == "paid").Server =
            new ServerSpec("http", "paid.example", 8080, "changed", "private-login");
        var oldFile = file;
        var unreadable = new DesktopPreferences(() => throw new IOException(), bytes => oldFile = bytes.ToArray());
        unreadable.ForgetChanged(data, model.Settings);
        Require(!unreadable.HasHttpConfirmations && oldFile == file, "Do not overwrite unreadable preferences on rename");
        unreadable.ForgetChanged(model.Settings, changed);
        Require(!new DesktopPreferences(() => oldFile).HasHttpConfirmations,
            "After a temporary read failure, changed credentials cannot inherit old consent on restart");
        fail = true;
        try { await local.ResetHttpConfirmations(); throw new Exception("Reset must report a failed write"); }
        catch (DisplayError) { Require(local.Confirmed(primary), "Failed reset does not claim success"); }
        try { await model.SaveAsync(changed); throw new Exception("Cannot apply credentials with stale consent"); }
        catch (DisplayError) { Require(model.Settings.Revision == changed.Revision, "Do not apply changed credentials after a failed reset"); }
        fail = false;
        await model.SaveAsync(changed);
        Require(!local.HasHttpConfirmations && !new DesktopPreferences(() => file).HasHttpConfirmations,
            "Changing a password revokes the approval on disk");
        await HttpDraft(model);
        await local.ResetHttpConfirmations();
        restored = new DesktopPreferences(() => file);
        Require(!restored.HasHttpConfirmations && restored.MenuCollapsed, "Reset HTTP keeps menu preference");
    }

    /// <summary>
    /// Запомнить проверенный черновик только при сохранении его точных параметров.
    /// </summary>
    /// <param name="model">Клиент с тестовыми профилями.</param>
    /// <returns>Завершение сохранения и проверки согласия.</returns>
    private static async Task HttpDraft(MainViewModel model)
    {
        var host = model.Sheets;
        var editor = new ProfileEditor(model, null);
        var editing = editor.Show();
        var profile = new Profile("http", "draft.example", "8000", "demo", "fixture");
        var answer = editor.ConfirmHttp(profile);
        host.Current.Items.OfType<ToggleField>().Single().Value = true;
        await host.Current.Accept(host);
        Require(await answer && !model.Local.HasHttpConfirmations && host.Current == editor.Sheet,
            "Draft approval remains in the editor until save");
        var repeat = editor.ConfirmHttp(profile);
        Require(repeat.IsCompletedSuccessfully && await repeat, "Identical draft does not ask twice");
        var different = editor.ConfirmHttp(new Profile("http", "draft.example", "8080", "demo", "fixture"));
        Require(host.Current != editor.Sheet, "Different endpoint prompts again");
        host.Back();
        Require(!await different, "Cancel approval for the changed endpoint");
        var fields = editor.Sheet.Items.OfType<TextField>().ToArray();
        fields[0].Value = "Дополнительный";
        fields[1].Value = profile.Host;
        fields[2].Value = "8000";
        fields[3].Value = profile.User;
        fields[4].Value = profile.Password;
        editor.Sheet.Items.OfType<ChoiceField>().Single().Index = 0;
        var save = editor.Sheet.Accept(host);
        var review = await WaitForSheet(host, "Перед применением");
        await review.Accept(host);
        await save;
        Require(editor.Sheet.Closed, "Saved draft closes the editor");
        await editing;
        var record = model.Settings.Connections.Single(item => item.Server.Host == "draft.example");
        Require(model.Local.Confirmed(record), "Saved draft binds approval to the new stable identity");
        var known = HttpWarning.Confirm(model, [record], "Подключить");
        Require(known.IsCompletedSuccessfully && await known && host.IsIdle, "Connection reuses the saved draft choice");
    }
}
