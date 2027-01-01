// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Linq;
using System.Threading.Tasks;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace RelativeProxy;

/// <remarks>Проверки общего списка подключений и черновика группы серверов.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить настоящие кнопки и отметки в редакторе, открытом из маршрута.
    /// </summary>
    /// <param name="view">Окно приложения.</param>
    /// <param name="sheet">Открытый черновик общей группы.</param>
    /// <returns>Возврат к исходному набору выходов.</returns>
    private static async Task ServerPoolSelection(MainWindow view, SheetViewModel sheet)
    {
        var servers = sheet.Items.OfType<ConnectionSelectionField>().Single();
        var pin = sheet.Items.OfType<ChoiceField>().Single();
        var name = sheet.Items.OfType<TextField>().Single();
        Require(sheet.CanApply && servers.TotalCount == 3 && servers.SelectedCount == 2, "Initial pool memberships");
        await Capture(view, "server-pool");
        var list = Find<ItemsControl>(view).Single(c => c.Name == "Servers" && c.DataContext == servers);
        var height = list.ActualHeight;
        Require(height > 0 && Find<CheckBox>(list).Any(c => c.IsChecked == true && c.ActualWidth > 200), "Full-row marks");
        servers.Query = "paid";
        Require(servers.Matches.Length == 0, "Connection search ignores hidden IDs");
        servers.Query = "   ФИНЛЯНДИЯ ";
        await Click(view, "Выбрано · 2");
        Require(servers.SelectedOnly && servers.Matches.Single() is { Id: "fi", Country: "FI", Name: "Хельсинки" } &&
            servers.Chosen.Length == 2 && servers.Values.Contains("de"), "Search and selected-only filters intersect");
        Require(list.ActualHeight == height, "Search results keep the same viewport");
        pin.Index = pin.Options.ToList().IndexOf("Только Финляндия");
        var mark = Find<CheckBox>(list).Single(c => c.DataContext == servers.Matches.Single());
        var peer = new CheckBoxAutomationPeer(mark);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        await Layout(view);
        Require(!sheet.CanApply && servers.Matches.Length == 0 && servers.Values.SequenceEqual(["de"]) &&
            pin.Options[pin.Index].Contains("недоступно") && sheet.Items.OfType<HintItem>().Single().Warning,
            "Unchecking the pinned country never silently switches the exit");
        await Click(view, "Показать все");
        Require(!servers.SelectedOnly && servers.Query == "" && servers.Matches.Length == 3 &&
            servers.SelectedCount == 1, "Reset clears both filters only");
        servers.Query = "моя подписка";
        Require(servers.Matches.Length == 2 && servers.Matches.All(s => s.Detail.Contains("Моя подписка")), "Source search");
        servers.Matches.Single(s => s.Id == "fi").Selected = true;
        Require(sheet.CanApply && pin.Options[pin.Index] == "Только Финляндия", "Re-adding restores the original pin");
        await Click(view, "Очистить поиск подключений");
        Require(servers.Query == "" && servers.Matches.Length == 3, "Clear search");
        var proxy = servers.Matches.Single(s => s.Id == "paid");
        proxy.Selected = true;
        Require(!sheet.Items.OfType<HintItem>().Single().Warning, "An excluded proxy cannot consume traffic");
        pin.Index = 0;
        Require(sheet.Items.OfType<HintItem>().Single() is { Warning: true } hint && hint.Text.Contains(proxy.Name),
            "Automatic selection warns about the paid proxy");
        proxy.Selected = false;
        var savedName = name.Value;
        name.Value = " ";
        Require(!sheet.CanApply, "Unnamed pool is not ready");
        name.Value = savedName;
        Require(sheet.CanApply && servers.Values.SequenceEqual(["de", "fi"]), "Original selection restored");
    }
}
