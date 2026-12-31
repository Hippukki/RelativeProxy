// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Итог одной строки выбранной разбивки в байтах, до округления для вывода.
/// </summary>
internal sealed record TrafficTotal(string Label, long Total, long Down, long Up);

/// <summary>
/// Форматированные значения и части подписи для подсветки на видимой странице.
/// </summary>
internal sealed record TrafficLine(string Label, string Before, string Match, string After,
    string Total, string Down, string Up, double Share, string Percent);

/// <summary>
/// Заголовок с короткой подписью для узкого окна и направлением текущей сортировки.
/// </summary>
internal sealed record TrafficHeader(string Label, string ShortLabel, string Hint, string Arrow, ICommand Sort);

/// <summary>
/// Переход на страницу с нумерацией от единицы.
/// </summary>
internal sealed record TrafficPage(int Number, bool Current);

/// <summary>
/// Состояние одной вкладки. Поиск и перелистывание работают только с готовыми итогами периода.
/// </summary>
internal sealed partial class TrafficTable : ObservableObject
{
    /// <summary>
    /// Число строк, для которых нужны форматирование и элементы WPF.
    /// </summary>
    private const int PageSize = 10;

    /// <summary>
    /// Сортировка по доле совпадает с сортировкой по объёму, но стрелки у столбцов свои.
    /// </summary>
    private enum Column
    {
        /// <summary>
        /// Подпись группы, сервиса или программы.
        /// </summary>
        Name,
        /// <summary>
        /// Доля от общего расхода.
        /// </summary>
        Share,
        /// <summary>
        /// Весь расход строки.
        /// </summary>
        Total,
        /// <summary>
        /// Полученные байты.
        /// </summary>
        Down,
        /// <summary>
        /// Отправленные байты.
        /// </summary>
        Up
    }

    /// <summary>
    /// Название первой колонки.
    /// </summary>
    private readonly string label;

    /// <summary>
    /// Порядок названий, в том числе при равных объёмах.
    /// </summary>
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true);

    /// <summary>
    /// Итоги всего периода в порядке выбранного столбца.
    /// </summary>
    private TrafficTotal[] all = [];

    /// <summary>
    /// Результат поиска до разбиения на страницы.
    /// </summary>
    private TrafficTotal[] matches = [];

    /// <summary>
    /// Объём на графике за весь выбранный период в байтах, независимо от поиска.
    /// </summary>
    private long periodBytes;

    /// <summary>
    /// Причина отсутствия исходных строк, включая недоступность архива.
    /// </summary>
    private string unavailable;

    /// <summary>
    /// Активный столбец.
    /// </summary>
    private Column column = Column.Total;

    /// <summary>
    /// Сначала показывать большие значения.
    /// </summary>
    private bool descending = true;

    /// <summary>
    /// Подсказка пустого поля поиска.
    /// </summary>
    public string Placeholder { get; }

    /// <summary>
    /// Исходный текст поля, включая ещё не завершённый ввод.
    /// </summary>
    [ObservableProperty] private string query = "";

    /// <summary>
    /// Число найденных и доступных строк при непустом запросе.
    /// </summary>
    [ObservableProperty] private string found = "";

    /// <summary>
    /// Подписи и команды сортировки.
    /// </summary>
    [ObservableProperty] private TrafficHeader[] headers;

    /// <summary>
    /// Строки текущей страницы.
    /// </summary>
    [ObservableProperty] private TrafficLine[] rows = [];

    /// <summary>
    /// Пояснение вместо строк для пустого списка.
    /// </summary>
    [ObservableProperty] private string message;

    /// <summary>
    /// Подпись диапазона среди результатов поиска.
    /// </summary>
    [ObservableProperty] private string range;

    /// <summary>
    /// Ограниченный набор соседних страниц даже для длинного списка программ.
    /// </summary>
    [ObservableProperty] private TrafficPage[] pages = [];

    /// <summary>
    /// Текущая страница с единицы, в том числе для пустого результата.
    /// </summary>
    public int Page { get; private set; } = 1;

    /// <summary>
    /// Номер предыдущей страницы или отсутствие перехода у левой границы.
    /// </summary>
    [ObservableProperty] private int? previous;

    /// <summary>
    /// Номер следующей страницы или отсутствие перехода у правой границы.
    /// </summary>
    [ObservableProperty] private int? next;

    /// <summary>
    /// Создать независимый поиск и порядок строк для разбивки.
    /// </summary>
    /// <param name="label">Заголовок столбца с названием.</param>
    /// <param name="placeholder">Подсказка поиска.</param>
    public TrafficTable(string label, string placeholder)
    {
        this.label = label;
        Placeholder = placeholder;
        UpdateHeaders();
    }

    /// <summary>
    /// Принять новый снимок с теми же фильтрами, что и у графика.
    /// </summary>
    /// <param name="totals">Одна разбивка до поиска.</param>
    /// <param name="bytes">Общий расход за период в байтах.</param>
    /// <param name="empty">Пояснение при отсутствии данных.</param>
    public void Update(TrafficTotal[] totals, long bytes, string empty)
    {
        all = totals;
        unavailable = empty;
        if (periodBytes != bytes)
        {
            periodBytes = bytes;
            UpdateHeaders();
        }
        SortRows();
        Filter(Page);
    }

    /// <summary>
    /// Переключить столбец и открыть начало нового порядка.
    /// </summary>
    /// <param name="selected">Нажатый столбец.</param>
    private void Sort(Column selected)
    {
        descending = column == selected ? !descending : selected != Column.Name;
        column = selected;
        UpdateHeaders();
        SortRows();
        Filter(1);
    }

    /// <summary>
    /// Обновить подписи без пересоздания кнопок и потери фокуса клавиатуры.
    /// </summary>
    private void UpdateHeaders()
    {
        TrafficHeader Header(Column key, string title, string compact = null, string hint = null) =>
            new(title, compact ?? title, hint ?? title, column != key ? "" : descending ? "↓" : "↑",
                new RelayCommand(() => Sort(key)));

        Headers = [
            Header(Column.Name, label),
            Header(Column.Share, "Доля трафика", "Доля", periodBytes == 0 ? "Доля от расхода за период" :
                "Доля от " + TrafficDates.Format(periodBytes) + " за период"),
            Header(Column.Total, "Всего"),
            Header(Column.Down, "Получено", "Получ."),
            Header(Column.Up, "Отправлено", "Отпр.")
        ];
    }

    /// <summary>
    /// Упорядочить исходные байты один раз на снимок или смену столбца.
    /// </summary>
    private void SortRows()
    {
        long Value(TrafficTotal row) => column switch
        {
            Column.Down => row.Down,
            Column.Up => row.Up,
            _ => row.Total
        };
        var ordered = column == Column.Name
            ? descending ? all.OrderByDescending(row => row.Label, Names) : all.OrderBy(row => row.Label, Names)
            : (descending ? all.OrderByDescending(Value) : all.OrderBy(Value)).ThenBy(row => row.Label, Names);
        all = ordered.ThenBy(row => row.Label, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// При вводе начать с первого совпадения во всём периоде.
    /// </summary>
    /// <param name="value">Новый текст поля.</param>
    partial void OnQueryChanged(string value) => Filter(1);

    /// <summary>
    /// Отобрать по видимой подписи, сохраняя порядок строк.
    /// </summary>
    /// <param name="page">Страница после обновления или единица при новом поиске.</param>
    private void Filter(int page)
    {
        string term = Query.Trim();
        matches = term.Length == 0 ? all : all.Where(row => row.Label.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        Found = term.Length == 0 ? "" : $"Найдено {matches.Length} из {all.Length}";
        Message = all.Length == 0 ? unavailable : matches.Length == 0 ? "Ничего не найдено" : "";
        GoToPage(page);
    }

    /// <summary>
    /// Ограничить номер доступным диапазоном и подготовить только видимые строки.
    /// </summary>
    /// <param name="number">Запрошенный номер страницы с единицы.</param>
    public void GoToPage(int number)
    {
        int count = matches.Length;
        int last = (count + PageSize - 1) / PageSize;
        Page = Math.Clamp(number, 1, Math.Max(1, last));
        int offset = (Page - 1) * PageSize;
        var rows = matches.Skip(offset).Take(PageSize).Select(Format).ToArray();
        if (!Rows.SequenceEqual(rows))
            Rows = rows;

        Previous = Page > 1 ? Page - 1 : null;
        Next = Page < last ? Page + 1 : null;
        Range = last > 1 ? $"{offset + 1}–{offset + rows.Length} из {count}" : "";
        int width = Math.Min(5, last);
        int start = Math.Clamp(Page - 2, 1, last - width + 1);
        TrafficPage[] links = last <= 1 ? [] : Enumerable.Range(start, width).Select(i => new TrafficPage(i, i == Page)).ToArray();
        if (!Pages.SequenceEqual(links))
            Pages = links;
    }

    /// <summary>
    /// Выделить совпадение в исходном регистре и показать долю до фильтрации.
    /// </summary>
    /// <param name="row">Итог из текущей страницы.</param>
    /// <returns>Данные для одной строки таблицы.</returns>
    private TrafficLine Format(TrafficTotal row)
    {
        string term = Query.Trim();
        int index = row.Label.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        double share = periodBytes > 0 ? (double)row.Total / periodBytes : 0;
        string percent = share is > 0 and < .001 ? "<0,1%" :
            (share * 100).ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + "%";
        return new(row.Label, row.Label[..index], row.Label.Substring(index, term.Length), row.Label[(index + term.Length)..],
            TrafficDates.Format(row.Total), TrafficDates.Format(row.Down), TrafficDates.Format(row.Up), share, percent);
    }
}
