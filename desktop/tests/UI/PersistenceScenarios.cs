// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <remarks>Последовательность изменения ревизий в работающем окне.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить границы сброса на временных файлах и моделях без доступа на запись к настройкам Windows.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Временный каталог сценария.</param>
    /// <returns>Отмена и отдельное подтверждение удаления завершены.</returns>
    private static async Task ResetConfirmation(Journal log, string folder)
    {
        var sampleLog = new Journal(Path.Combine(folder, "ResetJournal"));
        using (sampleLog) sampleLog.Add(EventId.AppExit);
        Require(sampleLog.Closed, "File writer has stopped before deletion");
        string root = Path.Combine(folder, "Reset");
        string[] owned = ["client.v2.dpapi", "subscriptions.key.dpapi", "preferences.dpapi", @"Traffic\20260101.dpapi",
            @"Logs\relative-proxy.log", @"Logs\relative-proxy.previous.log", @"catalog\state.json",
            @"catalog\20261228120000-" + new string('b', 64) + ".yml", "client.v2.dpapi." + new string('a', 32) + ".new"];
        string[] other = [@"Logs\export.log", @"Traffic\notes.dpapi", @"catalog\custom.yml", "other.txt"];
        foreach (var name in owned.Concat(other))
        {
            var file = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "sample");
        }
        var files = DesktopReset.Files(root).ToList();
        Require(files.ToHashSet().SetEquals(owned.Select(name => Path.Combine(root, name))), "Only Desktop files selected");
        var snapshot = Path.Combine(root, "client.v2.dpapi");
        int removed = 0;
        using (File.OpenRead(snapshot))
        {
            try { DesktopReset.ClearProfiles(files, ["1"], _ => removed++); throw new Exception("Open settings file"); }
            catch (IOException) { Require(removed == 0 && files.All(File.Exists), "Keep passwords while settings are locked"); }
        }
        DesktopReset.ClearProfiles(files, ["1"], _ => removed++);
        Require(removed == 1 && !File.Exists(snapshot) && !files.Contains(snapshot), "Delete settings before credentials");
        foreach (var file in files) File.Delete(file);
        Require(!DesktopReset.Files(root).Any() && other.All(name => File.Exists(Path.Combine(root, name))),
            "Reset retains exports and is repeatable");
        var key = "v2-" + new string('a', 32);
        Require(Credentials.OwnedKey(ProfileSlot.Prefix + "1") == "1" &&
            Credentials.OwnedKey(ProfileSlot.Prefix + key) == key && Credentials.OwnedKey("Other/" + key) == null &&
            Credentials.OwnedKey(ProfileSlot.Prefix + key + "-extra") == null, "Recognize current and legacy credentials");

        using var model = Create(ConnectedExample(), log, folder);
        Online(model);
        try { await model.ResetDesktop(); throw new Exception("Reset while connected"); }
        catch (DisplayError) { Require(!model.ResetOnExit && model.Sheets.IsIdle, "Preserve the live tunnel"); }
        await Offline(model);
        bool exit = false;
        model.ExitReady += () => exit = true;
        var window = Open(model);
        var cancelled = model.ResetDesktop();
        var sheet = await WaitForSheet(model.Sheets, "Сбросить все данные?");
        await Capture(window, "reset");
        await sheet.Accept(model.Sheets);
        Require(!sheet.Closed && !exit, "Default action cannot erase data");
        sheet.Items.OfType<ToggleField>().Single().Value = true;
        model.Sheets.Back();
        await cancelled;
        Require(!exit && !model.ResetOnExit, "Cancel reset");
        var confirmed = model.ResetDesktop();
        sheet = await WaitForSheet(model.Sheets, "Сбросить все данные?");
        sheet.Items.OfType<ToggleField>().Single().Value = true;
        await sheet.Accept(model.Sheets);
        await confirmed;
        Require(exit && model.ResetOnExit, "Cleanup requested only after explicit confirmation");
        window.Close();
    }

    /// <summary>
    /// Приостановить реальную запись на границе фиктивной файловой системы и завершить сеанс в этот момент.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Место тестового каталога.</param>
    /// <returns>Завершение проверки отката и повторной попытки.</returns>
    private static async Task DelayedSave(Journal log, string folder)
    {
        bool fail = false, delay = false;
        using var release = new ManualResetEventSlim(false);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Write()
        {
            if (fail)
                throw new IOException("Full disk");
            if (!delay)
                return;
            started.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
        }
        using var model = Create(ConnectedExample(), log, folder, Write);
        Online(model);
        model.Navigate(DesktopPage.Connections);
        var old = model.Settings;
        var active = model.Running;
        delay = true;
        var first = model.SetFavorite("paid", true);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(model.Saving && model.Settings == old && !old.Connections.Single(c => c.Id == "paid").Favorite, "Uncommitted edits must stay private");
            try
            {
                await model.EditAsync(next => next.Connections.Single(c => c.Id == "paid").Name = "Старый снимок");
                throw new Exception("Second save must be rejected");
            }
            catch (DisplayError) { Require(model.Settings == old, "Reject overlap"); }
            model.Connection.Report("HELD", "Сеть остановлена");
            Require(!((ConnectionsViewModel)model.Page).Current.Available, "Held session resets the open server card");
            await Offline(model);
            Require(model.Running == null && !active.Connections.Single(c => c.Id == "paid").Favorite && model.Saving, "Worker exit does not mutate its snapshot");
        }
        finally { release.Set(); }
        await first;
        Require(!model.Saving && model.Settings.Connections.Single(c => c.Id == "paid").Favorite && !model.Pending && model.Settings != old, "Commit wins after stop");
        string revision = model.Settings.Revision;
        fail = true;
        try
        {
            await model.SetFavorite("paid", false);
            throw new Exception("Failed replace must propagate");
        }
        catch (IOException)
        {
            Require(model.Settings.Revision == revision && model.Settings.Connections.Single(c => c.Id == "paid").Favorite && !model.Saving,
                "Rollback restores commands and leaves the screen unchanged");
        }
        delay = fail = false;
        await model.SetFavorite("paid", false);
        Require(!model.Settings.Connections.Single(c => c.Id == "paid").Favorite && model.Settings.Revision != revision, "Next edit works after rollback");
    }

    /// <summary>
    /// Пройти изменение группы, проверку sing-box и возврат предыдущей редакции.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Папка тестового каталога.</param>
    /// <returns>Завершение применения и отмены.</returns>
    private static async Task ApplyRoutes(Journal log, string folder)
    {
        if (!File.Exists(Engine.PathToExe))
        {
            Console.WriteLine("Route commit with sing-box skipped, provide desktop/engine/sing-box.exe before the build.");
            return;
        }
        using var client = Create(ConnectedExample(), log, folder);
        client.Navigate(DesktopPage.Routes);
        var routes = (RoutesViewModel)client.Page;
        var previous = client.Settings;
        var change = routes.Open("video");
        var editor = await WaitForSheet(client.Sheets, "Изменить группу");
        editor.Items.OfType<TextField>().First().Value = "Кино";
        var apply = editor.Accept(client.Sheets);
        var review = await WaitForSheet(client.Sheets, "Перед применением");
        await review.Accept(client.Sheets);
        await apply.WaitAsync(TimeSpan.FromSeconds(30));
        Require(editor.Closed, "Engine validation failed: " + editor.Error);
        await change;
        Require(routes.CanUndo && client.Settings.Groups.First(g => g.Id == "video").Name == "Кино" &&
            previous.Groups.Single(g => g.Id == "video").Name == "Видео", "Commit validated group");
        var undo = routes.UndoCommand.ExecuteAsync(null);
        review = await WaitForSheet(client.Sheets, "Перед применением");
        await review.Accept(client.Sheets);
        await undo.WaitAsync(TimeSpan.FromSeconds(30));
        Require(client.Sheets.IsIdle && client.Settings.Groups.Single(g => g.Id == "video").Name == "Видео",
            "Undo revalidates the old group against a fresh revision");
        Console.WriteLine("Route commit and undo passed sing-box check.");
    }
}
