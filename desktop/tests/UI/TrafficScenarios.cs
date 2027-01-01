// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace RelativeProxy;

/// <remarks>Поиск и навигация по расшифровке расхода через шаблоны WPF.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Подготовить 28 приложений за двое суток. Тысяча отдельных сервисов одной программы даёт вместе 2 МБ.
    /// </summary>
    /// <returns>Архив с 2,4 ГБ по прокси и отдельным расходом по другим направлениям.</returns>
    private static TrafficArchive TrafficHistory()
    {
        var archive = new TrafficArchive(_ => null, (_, _) => { });
        archive.Add(SampleToday());
        var yesterday = new TrafficDay { Day = TrafficDates.Key(DateTime.Today.AddDays(-1)) };
        (string Name, int Megabytes)[] apps =
        [
            ("chrome", 684), ("Telegram", 432), ("Discord", 288), ("msedge", 180), ("Code", 132),
            ("OneDrive", 90), ("Spotify", 72), ("steam", 48), ("Zoom", 36), ("Slack", 31),
            ("msedgewebview2", 26), ("firefox", 21), ("Notion", 18), ("Figma", 16), ("GitHubDesktop", 14),
            ("Teams", 12), ("Dropbox", 10), ("obs64", 9), ("steamwebhelper", 8), ("Update", 7),
            ("idea64", 6), ("curl", 5), ("git", 4), ("pwsh", 3), ("MicrosoftEdgeUpdate", 3), ("SearchHost", 2), ("Widgets", 1)
        ];
        foreach (var (name, mb) in apps)
            yesterday.Rows.Add(new TrafficRow
            {
                Direction = "proxy", Profile = "paid", Group = "work", Label = "Работа",
                App = name + ".exe", Down = mb * 900000L, Up = mb * 100000L
            });
        for (int i = 0; i < 1000; i++)
            yesterday.Rows.Add(new TrafficRow
            {
                Direction = "proxy", Profile = "paid", Group = "work", Label = "Работа",
                App = "svchost.exe", Service = $"Service-{i:D3}", Down = 2000
            });
        archive.Add(yesterday);
        return archive;
    }

    /// <summary>
    /// Проверить реальные привязки таблицы, смену периода и обновление статистики с открытой выдачей.
    /// </summary>
    /// <param name="log">Изолированный журнал.</param>
    /// <param name="folder">Каталог тестового клиента.</param>
    /// <returns>Завершение проверки и отрисовки обеих ширин окна.</returns>
    private static async Task TrafficBreakdown(Journal log, string folder)
    {
        var archive = TrafficHistory();
        using var model = Create(ConnectedExample(), log, folder, history: archive);
        var view = Open(model);
        model.Navigate(DesktopPage.Traffic);
        await Click(view, "7 дней");
        await Click(view, "По сервисам");
        var page = (TrafficViewModel)model.Page;
        var traffic = Find<TrafficView>(view).Single();
        var chart = Find<TrafficChart>(traffic).Single();
        var scroll = Find<ScrollViewer>(traffic).First();
        var search = Find<TextBox>(traffic).Single(t => t.Name == "TrafficSearch");
        var rows = Find<ItemsControl>(traffic).Single(c => c.Name == "TrafficRows");
        // Подпись формируется из трёх Run, включая выделенную часть имени.
        string Cell(TextBlock text) => text.ToolTip is string
            ? string.Concat(text.Inlines.OfType<Run>().Select(run => run.Text))
            : text.Text;
        bool Visible(string text) => Find<TextBlock>(traffic).Any(t => t.IsVisible && Cell(t) == text);
        bool HasNext() => Find<Button>(traffic).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "Следующая страница");
        async Task Search(string query)
        {
            search.SelectAll();
            search.SelectedText = query;
            await Layout(view);
        }

        Require(rows.Items.Count == 10 && HasNext(), "Only one page of services is bound");
        await Search("SERVICE-999");
        Require(rows.Items.Count == 1 && Visible("Найдено 1 из 1001") && !HasNext(), "Find a service beyond the first page");
        await Click(view, "По приложениям");
        Require(search.Text == "" && rows.Items.Count == 10 && Visible("1–10 из 28"), "The application list has its own search");
        var directions = page.Directions;
        var limits = page.Limits;
        var sources = page.Sources;
        foreach (var (width, suffix) in new[] { (1140, ""), (664, "-narrow") })
        {
            view.Width = width;
            await Layout(view);
            Require(view.HandleKey(Key.F, ModifierKeys.Control), "Open the search from the traffic page");
            await Capture(view, "traffic-table" + suffix);
            var topRow = Find<TextBlock>(rows.ItemContainerGenerator.ContainerFromIndex(0)).Where(t => t.IsVisible).Select(Cell).ToArray();
            Require(topRow.SequenceEqual(["chrome.exe", "38,5%", "924 МБ", "825,6 МБ", "98,4 МБ"]),
                "Name, share, total, received and sent for both days: " + string.Join(" | ", topRow));
            double top = search.TranslatePoint(default, scroll).Y;
            Require(top >= 0 && top + search.ActualHeight <= scroll.ViewportHeight, "Ctrl+F brings the search into view");
            Require(rows.ActualWidth > 0 && rows.ActualWidth <= scroll.ViewportWidth + 1 &&
                Find<TextBlock>(rows).Count(t => Cell(t).EndsWith(".exe", StringComparison.Ordinal)) == 10,
                "Only ten application names rendered within the viewport");
            await Click(view, "Следующая страница");
            Require(Visible("11–20 из 28"), "Next page range");
            double offset = scroll.VerticalOffset;
            double beforeSearch = search.TranslatePoint(default, scroll).Y;
            await Search("eDge");
            await Capture(view, "traffic-search" + suffix);
            Require(rows.Items.Count == 3 && Visible("Найдено 3 из 28") && Visible("7,5%") && !HasNext(),
                "Search across all pages keeps the share of the original period");
            Require(Visible("msedge.exe") && Find<TextBlock>(rows).SelectMany(t => t.Inlines.OfType<Run>()).Count(r =>
                r.Background != null && string.Equals(r.Text, "edge", StringComparison.OrdinalIgnoreCase)) == 3,
                "Highlight matches without breaking names");
            Require(offset > 0 && Math.Abs(scroll.VerticalOffset - offset) <= 1 &&
                Math.Abs(search.TranslatePoint(default, scroll).Y - beforeSearch) <= 1, "Filtering to three rows keeps the search in place");
            double full = view.ActualWidth;
            view.Width = width == 1140 ? full - 20 : full + 20;
            await Layout(view);
            Require(Math.Abs(view.ActualWidth - full) >= 19 && Math.Abs(scroll.VerticalOffset - offset) <= 1 &&
                Math.Abs(search.TranslatePoint(default, scroll).Y - beforeSearch) <= 1,
                "Horizontal resize keeps a short filtered table at the same scroll position");
            view.Width = width;
            await Layout(view);
            await Click(view, "Очистить поиск");
        }
        await Search("missing.exe");
        Require(view.HandleKey(Key.F, ModifierKeys.Control), "Ctrl+F in traffic");
        await Layout(view);
        Require(search.SelectedText == "missing.exe" && Visible("Ничего не найдено") && !HasNext(), "Select an unmatched query for correction");
        Require(chart.Days.Sum(day => day.Total) == 2400000000L && page.Directions == directions &&
            page.Limits == limits && page.Sources == sources, "Search leaves chart, cards, limits and provider readings intact");
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        search.RaiseEvent(escape);
        await Layout(view);
        Require(escape.Handled && search.Text == "" && rows.Items.Count == 10, "Escape clears the active search");
        await Search(".Exe");
        await Click(view, "Сортировать · Всего");
        Require(page.Table.Rows[0].Label == "Widgets.exe", "Ascending total after a header click");
        await Click(view, "Страница 3");
        Require(rows.Items.Count == 8 && Visible("21–28 из 28"), "Partial last page");
        var first = rows.ItemContainerGenerator.ContainerFromIndex(0);
        double widthBefore = rows.ActualWidth;
        view.Height = 560;
        await Layout(view);
        Require(first != null && first == rows.ItemContainerGenerator.ContainerFromIndex(0) && Math.Abs(rows.ActualWidth - widthBefore) <= 1,
            "Changing height at minimum width keeps row containers and column space");
        archive.Add(SampleToday());
        page.Refresh();
        await Layout(view);
        Require(search.Text == ".Exe" && page.Table.Page == 3 && page.Table.Rows[^1].Total == TrafficDates.Format(1164000000L) &&
            chart.Days.Sum(day => day.Total) == 2640000000L, "Live refresh updates bytes while retaining query, page and sort");
        await Click(view, "По сервисам");
        Require(search.Text == "SERVICE-999" && rows.Items.Count == 1, "Restore service search");
        await Click(view, "По приложениям");
        Require(page.Table.Page == 3 && search.Text == ".Exe", "Restore application page");
        await Click(view, "Сегодня");
        Require(rows.Items.Count == 1 && page.Table.Page == 1 && !HasNext() && Visible("chrome.exe"), "Clamp the page for a shorter period");
        view.Close();
    }
}
