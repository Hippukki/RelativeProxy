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
        var first = model.SetFavorite(old.ActiveId, true);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(model.Saving && model.Settings == old && !old.Active.Favorite, "Uncommitted edits must stay private");
            try
            {
                await model.EditAsync(next => next.Active.Name = "Старый снимок");
                throw new Exception("Second save must be rejected");
            }
            catch (DisplayError) { Require(model.Settings == old, "Reject overlap"); }
            model.Connection.Report("HELD", "Сеть остановлена");
            Require(!((ConnectionsViewModel)model.Page).Current.Available, "Held session resets the open server card");
            await model.Connection.EndAsync();
            Require(model.Running == null && !active.Active.Favorite && model.Saving, "Worker exit does not mutate its snapshot");
        }
        finally { release.Set(); }
        await first;
        Require(!model.Saving && model.Settings.Active.Favorite && !model.Pending && model.Settings != old, "Commit wins after stop");
        string revision = model.Settings.Revision;
        fail = true;
        try
        {
            await model.SetFavorite(old.ActiveId, false);
            throw new Exception("Failed replace must propagate");
        }
        catch (IOException)
        {
            Require(model.Settings.Revision == revision && model.Settings.Active.Favorite && !model.Saving,
                "Rollback restores commands and leaves the screen unchanged");
        }
        delay = fail = false;
        await model.SetFavorite(old.ActiveId, false);
        Require(!model.Settings.Active.Favorite && model.Settings.Revision != revision, "Next edit works after rollback");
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
        var editor = await WaitForSheet(client.Sheets, "Изменить маршрут");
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
