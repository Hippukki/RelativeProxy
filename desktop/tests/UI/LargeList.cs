// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <remarks>Верхняя граница модели не должна становиться числом созданных элементов WPF.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить виртуализацию, поиск и выбор, не создавая тысячи визуальных деревьев.
    /// </summary>
    /// <param name="log">Тестовый журнал.</param>
    /// <param name="folder">Папка тестового каталога.</param>
    /// <returns>Завершение проверки.</returns>
    private static async Task LargeList(Journal log, string folder)
    {
        var settings = ConnectedExample();
        var sample = settings.Connections.Single(item => item.Id == "de");
        for (int i = settings.Connections.Count; i < ClientSettings.MaxConnections; i++)
            settings.Connections.Add(new ConnectionRecord
            {
                Id = "srv-" + i, Name = "Подключение " + i, Source = sample.Source,
                Country = "DE", Server = sample.Server
            });
        var watch = Stopwatch.StartNew();
        using var model = Create(settings, log, folder);
        var window = Open(model);
        await Layout(window);
        double loadMs = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        model.Navigate(DesktopPage.Connections);
        await Layout(window);
        var page = (ConnectionsViewModel)model.Page;
        double listMs = watch.Elapsed.TotalMilliseconds;
        int realized = Find<ListBoxItem>(window).Count();
        Require(page.Rows.Length == ClientSettings.MaxConnections && realized is > 0 and < 100,
            $"List virtualization is required, actual visual rows {realized}");
        watch.Restart();
        page.Query = "Подключение 4095";
        await Layout(window);
        Require(page.Rows.Length == 1 && page.Current.Id == "srv-4095", "Filter the full list and expose last row");
        Console.WriteLine($"WPF — {ClientSettings.MaxConnections} servers, {realized} visual rows. " +
            $"In-memory storage + layout {loadMs:F1} ms, connections {listMs:F1} ms, filter {watch.Elapsed.TotalMilliseconds:F1} ms.");
        watch.Restart();
        var write = ((IAsyncRelayCommand)page.Current.Star).ExecuteAsync(null);
        double busyMs = watch.Elapsed.TotalMilliseconds;
        Require(model.Saving && !model.CanSwitch, "The dispatcher is available while committing a snapshot");
        await write;
        await Layout(window);
        Require(page.Current is { Favorite: true, Id: "srv-4095" }, "Persist favorite without losing the filtered server");
        Console.WriteLine($"Save favorite — dispatcher available after {busyMs:F1} ms, total {watch.Elapsed.TotalMilliseconds:F1} ms.");
        window.Close();
    }
}
