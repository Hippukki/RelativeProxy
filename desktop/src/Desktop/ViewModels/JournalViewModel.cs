// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace RelativeProxy;

/// <summary>
/// Последние события текущего запуска. Фильтр влияет только на просмотр, экспорт включает обе части файла.
/// </summary>
internal sealed partial class JournalViewModel : ObservableObject
{
    /// <summary>
    /// Источник событий и файлового экспорта.
    /// </summary>
    private readonly Journal journal;

    /// <summary>
    /// Буфер новых записей в обратном хронологическом порядке.
    /// </summary>
    private readonly ObservableCollection<JournalEntry> entries = [];

    /// <summary>
    /// Номер последнего полученного события.
    /// </summary>
    private long cursor;

    /// <summary>
    /// Представление для списка с выбором строки.
    /// </summary>
    public ListCollectionView Events { get; }

    /// <summary>
    /// Названия уровней в том же порядке, что и у фильтра.
    /// </summary>
    public string[] Levels { get; } = ["Все уровни", "Информация", "Предупреждения", "Ошибки"];

    /// <summary>
    /// Индекс выбранного уровня.
    /// </summary>
    [ObservableProperty] private int filter;

    /// <summary>
    /// Выделенная строка остаётся доступной при поступлении новых событий.
    /// </summary>
    [ObservableProperty] private JournalEntry selected;

    /// <summary>
    /// Одно сообщение для последнего действия пользователя.
    /// </summary>
    [ObservableProperty] private string feedback;

    /// <summary>
    /// Состояние записи на диск.
    /// </summary>
    [ObservableProperty] private bool failed;

    /// <summary>
    /// Количество событий по всему буферу, независимо от фильтра.
    /// </summary>
    [ObservableProperty] private string totals;

    /// <summary>
    /// Сообщение с обзора, если журнал открыт из предупреждения.
    /// </summary>
    [ObservableProperty] private string issue;

    /// <summary>
    /// Привязать фильтр к буферу, который пополняется на потоке окна.
    /// </summary>
    /// <param name="source">Журнал приложения.</param>
    public JournalViewModel(Journal source)
    {
        journal = source;
        Events = new ListCollectionView(entries)
        {
            Filter = value => Filter == 0 || ((JournalEntry)value).Level == (Filter switch
            {
                1 => "INFO", 2 => "WARNING", _ => "ERROR"
            })
        };
        Refresh();
    }

    /// <summary>
    /// Выбрать первую видимую запись нового уровня.
    /// </summary>
    /// <param name="value">Индекс фильтра.</param>
    partial void OnFilterChanged(int value)
    {
        Events.Refresh();
        Selected = Events.IsEmpty ? null : (JournalEntry)Events.GetItemAt(0);
    }

    /// <summary>
    /// Убрать подтверждение копирования прежней строки.
    /// </summary>
    /// <param name="value">Новая запись.</param>
    partial void OnSelectedChanged(JournalEntry value) => Feedback = null;

    /// <summary>
    /// Получить только новые строки, сохраняя выделение при автоматическом обновлении.
    /// </summary>
    internal void Refresh()
    {
        Failed = journal.Failed;
        var added = journal.Entries(ref cursor);
        if (added.Length == 0) return;
        foreach (var line in added)
        {
            if (entries.Count == Journal.DisplayCount) entries.RemoveAt(entries.Count - 1);
            entries.Insert(0, new JournalEntry(line));
        }
        if (Selected == null && !Events.IsEmpty) Selected = (JournalEntry)Events.GetItemAt(0);
        int Count(string level) => entries.Count(entry => entry.Level == level);
        Totals = $"Всего {entries.Count}   ·   Информация {Count("INFO")}   ·   Предупреждения {Count("WARNING")}   ·   Ошибки {Count("ERROR")}";
    }

    /// <summary>
    /// Найти свежую ошибку последнего сеанса, не подставляя события прежнего подключения.
    /// </summary>
    /// <param name="message">Текст с обзора.</param>
    internal void ShowIssue(string message)
    {
        Refresh();
        Issue = message;
        Filter = 0;
        var session = entries.FirstOrDefault()?.Session;
        Selected = entries.FirstOrDefault(entry => entry.Session == session && entry.Level is "WARNING" or "ERROR");
    }

    /// <summary>
    /// Скопировать одну строку без локальных пояснений, добавленных интерфейсом.
    /// </summary>
    [RelayCommand]
    private void Copy()
    {
        if (Selected == null) return;
        try { Clipboard.SetText(Selected.Raw); Feedback = "Скопировано"; }
        catch (Exception) { Feedback = "Буфер обмена занят. Повторите копирование."; }
    }

    /// <summary>
    /// Выделить локальный файл в проводнике Windows.
    /// </summary>
    [RelayCommand]
    private void ShowFile()
    {
        try
        {
            if (!File.Exists(journal.FilePath)) throw new FileNotFoundException();
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, "/select,\"" + journal.FilePath + "\"") { UseShellExecute = false })?.Dispose();
            Feedback = null;
        }
        catch (Exception) { Feedback = @"Проверьте папку %LOCALAPPDATA%\RelativeProxy\Logs."; }
    }

    /// <summary>
    /// Сохранить журнал в выбранное пользователем место.
    /// </summary>
    /// <returns>Окончание записи или отмена выбора файла.</returns>
    [RelayCommand]
    private async Task Export()
    {
        var dialog = new SaveFileDialog
        {
            FileName = "RelativeProxy-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".log",
            Title = "Сохранить все события журнала", Filter = "Журнал (*.log)|*.log", RestoreDirectory = true
        };
        try
        {
            if (dialog.ShowDialog() != true) return;
            await journal.ExportAsync(dialog.FileName);
            Feedback = "Журнал сохранён целиком";
        }
        catch (Exception) { Feedback = "Не удалось сохранить журнал. Проверьте доступ к папке."; }
    }
}
