// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <remarks>Сценарии редактирования и проверки списков предыдущих выпусков.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Проверить дубликаты, явное разрешение переноса, черновик, проверку назначения и нумерацию страниц.
    /// </summary>
    /// <param name="model">Сеанс приложения.</param>
    /// <param name="view">Окно для визуальной проверки.</param>
    /// <returns>Окончание теста.</returns>
    private static async Task Legacy(MainViewModel model, MainWindow view)
    {
        var host = model.Sheets;
        TrafficPlan saved = null;
        var editor = new LegacyLists(host, TrafficPlan.All, plan =>
        {
            saved = plan;
            return Task.FromResult(true);
        });
        var sheet = editor.Sheet;
        var result = host.Open(sheet);
        var input = sheet.Items.OfType<TextField>().First();
        var kind = sheet.Items.OfType<ChoiceField>().Last();
        var rest = sheet.Items.OfType<ChoiceField>().First();
        input.Value = "https://Example.org/path";
        await Click(view, "Через прокси");
        Require(input.Value == "", "Adding valid rule clears the field");
        input.Value = "example.org";
        await Click(view, "Через прокси");
        Require(sheet.Error == "Правило уже есть в этом списке.", "Normalized duplicate");
        await Click(view, "Напрямую");
        Require(host.Current.Title == "Перенести правило?", "Explicit cross-list confirmation");
        host.Back();
        await Layout(view);
        Require(input.Value == "example.org", "Cancelled transfer preserves draft");
        kind.Index = 1;
        await sheet.Accept(host);
        Require(input.Visible && sheet.Error.Contains("очистите") && saved == null, "Pending field blocks save");
        await Click(view, "Напрямую");
        await host.Current.Accept(host);
        await Layout(view);
        kind.Index = 1;
        sheet.Items.OfType<TextField>().Last().Value = "BROWSER.EXE";
        await Click(view, "Через прокси");
        rest.Index = 0;
        await Capture(view, "legacy");
        await Click(view, "Проверить правило");
        host.Current.Items.OfType<TextField>().First().Value = "example.org";
        Require(host.Current.Items.OfType<NoteItem>().Single().Text.StartsWith("Напрямую"), "Preview uses the draft");
        await Capture(view, "legacy-preview");
        host.Back();
        await Layout(view);
        var save = sheet.Accept(host);
        await WaitForSheet(host, "Разрешить прямой выход?");
        host.Back();
        await save;
        Require(saved == null && !result.IsCompleted, "Declining direct exit leaves the editor open");
        save = sheet.Accept(host);
        await host.Current.Accept(host);
        await save;
        Require(await result && !saved.DefaultProxy && saved.Items.Count == 2 && saved.Items[0].Name == "browser.exe" &&
            !saved.Items[1].Proxy && saved.Items[1].Name == "example.org", "Both lists share a plan");
        var plan = new TrafficPlan(true, Enumerable.Range(0, 6).Select(i => new RouteEntry(false, true, i + ".example")));
        var readOnly = new LegacyLists(host, plan, null);
        var read = host.Open(readOnly.Sheet);
        await Click(view, "Следующая страница");
        Require(readOnly.Sheet.Items.OfType<NoteItem>().Any(item => item.Text == "5.example") &&
            !readOnly.Sheet.Items.OfType<TextField>().Any() && !readOnly.Sheet.Items.OfType<ChoiceField>().Single().Enabled,
            "Read-only paging");
        host.Back();
        await read;
    }
}
