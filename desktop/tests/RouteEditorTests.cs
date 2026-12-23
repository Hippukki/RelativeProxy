// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System.Linq;

/// <remarks>Проверки редактора охватывают черновик и независимую навигацию в списках.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить изменение черновика и переходы между страницами.
    /// </summary>
    static void CheckRouteEditor()
    {
        var entries = Enumerable.Range(0, 12).Select(i => new RouteEntry(false, i % 2 == 0, i + ".example"));
        var original = new TrafficPlan(true, entries);
        var editor = new RouteEditor(original);

        Check(editor.BuildPlan().Encode().SequenceEqual(original.Encode()), "Opening a plan preserves its bytes");
        Check(editor.Proxy.Count == 6 && editor.Direct.Count == 6, "Independent list counts");
        Check(editor.Proxy.HasNext && !editor.Proxy.HasPrevious, "Initial page");
        editor.Proxy.SelectPage(1);
        editor.Direct.SelectPage(1);
        Check(editor.Proxy.EntryAt(0).Name == "10.example" && editor.Proxy.EntryAt(1) == null, "Partial last page");
        Check(editor.Direct.EntryAt(0).Name == "11.example", "Independent pages");

        var duplicate = new RouteEntry(false, true, "https://10.Example/path");
        Check(Rejected(() => editor.TryAdd(duplicate, () => true)), "Duplicate in the same list");
        Check(!editor.TryAdd(duplicate.Move(), () => false), "Declined move");
        Check(editor.BuildPlan().Encode().SequenceEqual(original.Encode()), "Rejected edits preserve order");
        Check(editor.Proxy.PageIndex == 1 && editor.Direct.PageIndex == 1, "Rejected edits preserve both pages");

        editor.Move(editor.Proxy.EntryAt(0));
        Check(editor.Proxy.PageIndex == 0 && !editor.Proxy.HasNext, "Empty source page removed");
        Check(editor.Direct.PageIndex == 0 && editor.Direct.EntryAt(0).Name == "10.example", "Destination reset");
        var snapshot = editor.BuildPlan();
        editor.Direct.SelectPage(1);
        editor.Remove(editor.Direct.EntryAt(0));
        editor.Remove(editor.Direct.EntryAt(0));
        Check(editor.Direct.PageIndex == 0 && editor.Direct.PageCount == 1, "Deletion clamps the page");
        Check(editor.BuildPlan().Items.Count == 10 && snapshot.Items.Count == 12, "Preview snapshots stay immutable");
        Check(original.Items[10].Proxy, "Cancel leaves the original unchanged");

        var empty = new RouteEditor(TrafficPlan.All) { DefaultProxy = false };
        Check(empty.Proxy.PageCount == 0 && empty.Proxy.EntryAt(0) == null, "Empty list");
        Check(Rejected(() => empty.BuildPlan()), "No proxy rule in inclusion mode");
        empty.TryAdd(new RouteEntry(true, true, "Browser.exe"), () => true);
        Check(empty.BuildPlan().Match("browser.exe", null).Proxy, "Adding an app makes the draft valid");

        var full = new RouteEditor(new TrafficPlan(true, Enumerable.Range(0, TrafficPlan.Limit)
            .Select(i => new RouteEntry(false, true, i + ".example"))));
        Check(Rejected(() => full.TryAdd(new RouteEntry(true, true, "new.exe"), () => true)),
            "Applications and domains share one limit");
        var moved = new RouteEntry(false, false, "https://0.example/path");
        Check(full.TryAdd(moved, () => true) && full.BuildPlan().Items.Count == TrafficPlan.Limit,
            "Moving a normalized rule at capacity does not need a free slot");
        Check(!full.BuildPlan().Match(null, "sub.0.example").Proxy, "A new preview sees the moved domain");
    }
}
