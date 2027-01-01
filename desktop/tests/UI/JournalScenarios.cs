// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <remarks>Просмотр расшифровок и технических полей в настоящем окне журнала.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить старые события, авторизацию локального входа и ошибки конкретных соединений.
    /// </summary>
    /// <param name="folder">Изолированное хранилище тестового клиента.</param>
    /// <returns>Закрытие окна после проверки обеих ширин.</returns>
    private static async Task JournalDetails(string folder)
    {
        using var source = new Journal(Path.Combine(folder, "diagnostics"));
        source.Add(EventId.StartManaged);
        source.Add(EventId.TunnelReady);
        source.Add(EventId.Online);
        const string stamp = "2026-01-02 12:00:";
        source.AddNetwork(stamp + "01.000Z ERROR event=Failed id=10 age=0ms phase=setup component=inbound");
        source.AddNetwork(stamp + "02.000Z INFO event=ProbeChallenge count=12");
        source.ExitCheck(ExitReading.Decode(0, "http,503"), true, "Резервный выход");
        source.AddNetwork(stamp + "03.000Z ERROR event=Timeout id=11 age=2m7s phase=handshake component=connection " +
            "app=chrome network=tcp route=direct inbound=192.0.2.1:443 target=video.example:443 input=tun");
        var model = new JournalViewModel(source);
        var window = new JournalWindow(model)
        {
            ShowInTaskbar = false, Opacity = 0, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000
        };
        window.Show();
        await Capture(window, "journal-network");
        var current = model.Selected;
        bool Shows(string text) => Find<TextBlock>(window.Details).Any(t => t.IsVisible && t.Text.Contains(text));
        Require(window.Details.IsVisible && !window.Record.IsVisible && Shows("Chrome") && Shows("Напрямую") &&
            Shows("video.example:443") && Shows("TCP") && Shows("Возраст соединения 2 мин 7 с") &&
            Shows("подтвердить подключение") && !Shows(current.Session), "Explain the operation, not just its ID");
        window.Technical.IsChecked = true;
        await Layout(window);
        Require(window.Record.IsVisible && !window.Details.IsVisible && window.Record.Text == current.Raw &&
            current.Raw.Contains("session=") && current.Raw.Contains("id=11"), "Full technical record is available on request");
        window.Technical.IsChecked = false;
        model.Filter = 2;
        await Layout(window);
        Require(Shows("Резервный выход") && Shows("Прокси") && Shows("503") && Shows("ошибку HTTP") &&
            !model.Selected.Raw.Contains("Резервный"), "Local profile names stay out of copies");
        model.Filter = 1;
        await Layout(window);
        Require(Shows("Количество 12") && Shows("штатный этап"), "Routine challenges are distinct from refusals");
        model.Filter = 3;
        model.Selected = (JournalEntry)model.Events.GetItemAt(1);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Capture(window, "journal-narrow");
        Require(Shows("Вход сетевого ядра") && Shows("причину распознать не удалось") &&
            !Shows("Chrome") && !Shows("video.example") && !Shows("Прокси") &&
            window.Rows.ActualHeight >= 31 && window.Details.ViewportHeight > 0,
            "Legacy failures have an honest fallback and remain readable at minimum size");
        window.Close();
    }
}
