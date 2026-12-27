// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RelativeProxy;

/// <summary>
/// Просмотр последних событий с независимым экспортом всех доступных записей.
/// </summary>
internal sealed class JournalViewModel(SheetHost host, Journal journal)
{
    /// <summary>
    /// Число событий на странице.
    /// </summary>
    private const int PageSize = 6;

    /// <summary>
    /// Фильтры соответствуют уровням журнала.
    /// </summary>
    private static readonly string[] Levels = ["", "INFO", "WARNING", "ERROR"];

    /// <summary>
    /// Названия фильтров со счётчиками.
    /// </summary>
    private static readonly string[] Labels = ["Все", "Информация", "Предупреждения", "Ошибки"];

    /// <summary>
    /// Основная панель журнала.
    /// </summary>
    private readonly SheetViewModel sheet = new("Журнал подключений", "Закрыть", true) { ShowCancel = false };

    /// <summary>
    /// Позиция чтения в пределах текущей сессии.
    /// </summary>
    private long cursor;

    /// <summary>
    /// Содержимое прочитанных страниц.
    /// </summary>
    private JournalEntry[] entries = [];

    /// <summary>
    /// Выбранная страница, первая получает события автоматически.
    /// </summary>
    private int page;

    /// <summary>
    /// Текущий фильтр.
    /// </summary>
    private int filter;

    /// <summary>
    /// Последний отображённый статус записи.
    /// </summary>
    private bool failed;

    /// <summary>
    /// Начать обновления только на время просмотра.
    /// </summary>
    /// <returns>Закрытие журнала.</returns>
    public Task Show()
    {
        Refresh(true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        timer.Tick += (_, _) => { if (page == 0 && host.Current == sheet) Refresh(false); };
        sheet.Closing += timer.Stop;
        timer.Start();
        return host.Open(sheet);
    }

    /// <summary>
    /// Прочитать добавленные строки и отразить изменение фильтра или номера страницы.
    /// </summary>
    /// <param name="force">Принудительный пересчёт.</param>
    private void Refresh(bool force)
    {
        var added = page == 0 ? journal.Entries(ref cursor) : Array.Empty<string>();
        if (!force && added.Length == 0 && failed == journal.Failed) return;
        failed = journal.Failed;
        entries = added.Reverse().Select(line => new JournalEntry(line)).Concat(entries).Take(Journal.DisplayCount).ToArray();
        var filtered = entries.Where(entry => filter == 0 || entry.Level == Levels[filter]).ToArray();
        sheet.Items.Clear();
        sheet.Note("До " + Journal.DisplayCount + " последних событий · Время в UTC · " +
            (failed ? "Сбой записи" : page == 0 ? "Обновляется" : "На паузе"), failed ? "Rose" : "Muted");
        var choice = sheet.Add(new ChoiceField("Уровень", Labels.Select((label, i) => label + " · " +
            (i == 0 ? entries.Length : entries.Count(entry => entry.Level == Levels[i]))).ToArray(), filter));
        choice.Changed = () =>
        {
            if (filter == choice.Index) return;
            filter = choice.Index;
            page = 0;
            Refresh(true);
        };
        if (filtered.Length == 0) sheet.Note("Нет событий этого уровня");
        foreach (var entry in filtered.Skip(page * PageSize).Take(PageSize))
        {
            string tone = entry.Level == "ERROR" ? "Rose" : entry.Level == "WARNING" ? "Gold" : "Mint";
            sheet.Add(host.Action(entry.Title, "ScrollText", () => Details(entry), entry.Time + " · " + entry.Level +
                (string.IsNullOrEmpty(entry.Detail) ? "" : " · " + entry.Detail), tone));
        }
        int count = Math.Max(1, (filtered.Length + PageSize - 1) / PageSize);
        sheet.Note("Страница " + (page + 1) + " из " + count + " · Нажмите на событие для подробностей");
        if (page > 0) sheet.Add(host.Action("Новые события", "ArrowLeft", () => Move(-1)));
        if (page + 1 < count) sheet.Add(host.Action("Предыдущие события", "ArrowRight", () => Move(1)));
        sheet.Note(failed ? "Запись неполная. Проверьте диск." : "Файл содержит домены и IP.", failed ? "Rose" : "Gold");
        sheet.Add(host.Action("Показать файл", "FolderOpen", ShowFile));
        sheet.Add(host.Action("Сохранить журнал", "Download", Export, "Все доступные события, независимо от фильтра"));
    }

    /// <summary>
    /// Перелистнуть журнал.
    /// </summary>
    /// <param name="step">Направление.</param>
    /// <returns>Страница обновлена.</returns>
    private Task Move(int step)
    {
        page += step;
        Refresh(true);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Показать точную запись и разрешить копирование.
    /// </summary>
    /// <param name="entry">Событие.</param>
    /// <returns>Возврат к просмотру.</returns>
    private Task Details(JournalEntry entry)
    {
        var details = new SheetViewModel(entry.Title, "Закрыть", true) { ShowCancel = false };
        var text = entry.Raw.Length < 25 ? entry.Raw : entry.Raw[..24] + "\n" + entry.Raw[25..].Replace(" ", "\n");
        details.Add(new TextField("Запись журнала", text, lines: 14) { ReadOnly = true, MaxLength = 0 });
        details.Add(host.Action("Скопировать запись", "Copy", () =>
        {
            try { Clipboard.SetText(entry.Raw); }
            catch (Exception) { throw new DisplayError("Буфер обмена занят. Повторите копирование."); }
            details.Note("Скопировано", "Mint");
            return Task.CompletedTask;
        }));
        return host.Open(details);
    }

    /// <summary>
    /// Выделить лог в проводнике Windows.
    /// </summary>
    /// <returns>Окончание запуска проводника.</returns>
    private Task ShowFile()
    {
        if (!File.Exists(journal.FilePath)) throw new DisplayError(@"Проверьте папку %LOCALAPPDATA%\RelativeProxy\Logs.");
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, "/select,\"" + journal.FilePath + "\"") { UseShellExecute = false })?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Экспортировать полную историю в выбранный файл.
    /// </summary>
    /// <returns>Окончание экспорта.</returns>
    private async Task Export()
    {
        var dialog = new SaveFileDialog
        {
            FileName = "RelativeProxy-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".log",
            Title = "Сохранить все события журнала", Filter = "Журнал (*.log)|*.log", RestoreDirectory = true
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await journal.ExportAsync(dialog.FileName);
            if (!sheet.Closed) await host.Tell("Журнал сохранён", "Все доступные события сохранены в одном файле.", "Mint");
        }
        catch (Exception) { throw new DisplayError("Не удалось сохранить. Выберите другой файл и проверьте доступ к папке."); }
    }
}
