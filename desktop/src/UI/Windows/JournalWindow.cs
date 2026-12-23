// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно просмотра, фильтрации и экспорта журнала подключений.
    /// </summary>
    internal sealed class JournalWindow : AppWindow
    {
        /// <summary>
        /// Количество строк на странице.
        /// </summary>
        const int PageSize = 6;

        /// <summary>
        /// Коды уровней, включая пустой код для всех событий.
        /// </summary>
        static readonly string[] Levels = { "", "INFO", "WARNING", "ERROR" };

        /// <summary>
        /// Подписи фильтров.
        /// </summary>
        static readonly string[] Labels = { "Все", "Информация", "Предупреждения", "Ошибки" };

        /// <summary>
        /// Цвета фильтров в порядке уровней.
        /// </summary>
        static readonly Color[] Colors = { Theme.Text, Theme.Mint, Theme.Amber, Theme.Rose };

        /// <summary>
        /// Источник событий приложения и сетевого процесса.
        /// </summary>
        readonly Journal journal;

        /// <summary>
        /// Таймер обновления первой страницы.
        /// </summary>
        readonly Timer timer = new Timer { Interval = 800 };

        /// <summary>
        /// Кнопки выбора уровня.
        /// </summary>
        readonly AppButton[] filters = new AppButton[Levels.Length];

        /// <summary>
        /// Строки видимой страницы.
        /// </summary>
        readonly EventRow[] rows = new EventRow[PageSize];

        /// <summary>
        /// Кнопка перехода к новым записям.
        /// </summary>
        readonly AppButton back;

        /// <summary>
        /// Кнопка перехода к старым записям.
        /// </summary>
        readonly AppButton next;

        /// <summary>
        /// Кнопка сохранения всех доступных событий.
        /// </summary>
        readonly AppButton export;

        /// <summary>
        /// Разобранные события от новых к старым.
        /// </summary>
        JournalEntry[] entries = Array.Empty<JournalEntry>();

        /// <summary>
        /// События выбранного уровня.
        /// </summary>
        JournalEntry[] filtered = Array.Empty<JournalEntry>();

        /// <summary>
        /// Индекс выбранного фильтра.
        /// </summary>
        int selectedFilter;

        /// <summary>
        /// Номер страницы с нуля.
        /// </summary>
        int page;

        /// <summary>
        /// Номер последней строки, полученной от журнала.
        /// </summary>
        long cursor;

        /// <summary>
        /// Признак неполной записи событий на диск.
        /// </summary>
        bool failed;

        /// <summary>
        /// Подготовить окно просмотра журнала.
        /// </summary>
        /// <param name="source">Журнал текущего клиента.</param>
        public JournalWindow(Journal source) : base(796, 674)
        {
            journal = source;
            Text = "Журнал · " + Program.Title;
            StartPosition = FormStartPosition.CenterScreen;
            var close = ButtonAt("", 734, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть журнал";
            CancelButton = close;

            int[] widths = { 130, 187, 230, 163 };
            int left = 28;
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                filters[i] = ButtonAt(Labels[i], left, 88, widths[i], 40, () => SelectFilter(index),
                    Surface.Choice, Glyph.None, 14);
                filters[i].ForeColor = Colors[i];
                left += widths[i] + 10;
            }
            for (int i = 0; i < PageSize; i++)
                rows[i] = Place(new EventRow(scale), 30, 182 + i * 57, 736, 57);

            back = ButtonAt("", 632, 541, 58, 34, () => ChangePage(-1), Surface.Secondary, Glyph.Left);
            next = ButtonAt("", 700, 541, 68, 34, () => ChangePage(1), Surface.Secondary, Glyph.Right);
            back.AccessibleName = "Новые события";
            next.AccessibleName = "Предыдущие события";
            ButtonAt("Показать файл", 28, 602, 198, 46, ShowFile, Surface.Secondary, Glyph.Folder);
            export = ButtonAt("Сохранить журнал", 526, 602, 242, 46, Export, Surface.Main, Glyph.File, 15);
            Load += (s, e) => SelectFilter(0);
            timer.Tick += (s, e) => RefreshEvents();
            timer.Start();
        }

        /// <summary>
        /// Обновить события, счётчики и выбранный фильтр.
        /// </summary>
        /// <remarks>При просмотре старых записей таймер не меняет содержимое страницы.</remarks>
        /// <param name="force">Обновить представление после перехода или смены фильтра даже без новых событий.</param>
        void RefreshEvents(bool force = false)
        {
            if (page != 0 && !force)
                return;

            var added = journal.Entries(ref cursor);
            if (!force && added.Length == 0 && failed == journal.Failed)
                return;
            failed = journal.Failed;
            if (added.Length != 0)
            {
                entries = added.Reverse().Select(line => new JournalEntry(line))
                    .Concat(entries).Take(Journal.DisplayCount).ToArray();
            }

            filtered = entries.Where(entry => selectedFilter == 0 || entry.Level == Levels[selectedFilter]).ToArray();
            for (int i = 0; i < filters.Length; i++)
            {
                int count = i == 0 ? entries.Length : entries.Count(entry => entry.Level == Levels[i]);
                filters[i].Text = Labels[i] + "  ·  " + count;
                filters[i].Style = selectedFilter == i ? Surface.ChoiceOn : Surface.Choice;
            }
            UpdatePage();
        }

        /// <summary>
        /// Перейти к последним событиям выбранного уровня.
        /// </summary>
        /// <param name="index">Индекс фильтра.</param>
        void SelectFilter(int index)
        {
            selectedFilter = index;
            page = 0;
            RefreshEvents(true);
        }

        /// <summary>
        /// Перейти на соседнюю страницу журнала.
        /// </summary>
        /// <param name="step">Смещение номера страницы.</param>
        void ChangePage(int step)
        {
            page += step;
            if (page == 0)
                RefreshEvents(true);
            else
                UpdatePage();
        }

        /// <summary>
        /// Показать строки текущей страницы и обновить навигацию.
        /// </summary>
        void UpdatePage()
        {
            for (int i = 0; i < rows.Length; i++)
                rows[i].Bind(filtered.ElementAtOrDefault(page * PageSize + i));
            back.Enabled = page > 0;
            next.Enabled = (page + 1) * PageSize < filtered.Length;
            Invalidate();
        }

        /// <summary>
        /// Открыть папку журнала и выделить текущий файл.
        /// </summary>
        void ShowFile()
        {
            try
            {
                if (!File.Exists(journal.FilePath))
                    throw new IOException();
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer, "/select,\"" + journal.FilePath + "\"") { UseShellExecute = false })?.Dispose();
            }
            catch
            {
                Prompt.Tell(this, "Файл недоступен", "Проверьте папку %LOCALAPPDATA%\\RelativeProxy\\Logs.", Notice.Caution);
            }
        }

        /// <summary>
        /// Сохранить обе части журнала независимо от выбранного фильтра.
        /// </summary>
        async void Export()
        {
            using (var dialog = new SaveFileDialog
            {
                FileName = "RelativeProxy-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".log",
                Title = "Сохранить все события журнала",
                Filter = "Журнал (*.log)|*.log",
                RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                export.Enabled = false;
                try
                {
                    await journal.ExportAsync(dialog.FileName);
                    if (!IsDisposed)
                        Prompt.Tell(this, "Журнал сохранён", "Все доступные события сохранены в одном файле.", Notice.Success);
                }
                catch
                {
                    if (!IsDisposed)
                        Prompt.Tell(this, "Не удалось сохранить", "Выберите другой файл и проверьте доступ к папке.", Notice.Caution);
                }
                finally
                {
                    if (!IsDisposed)
                        export.Enabled = true;
                }
            }
        }

        /// <summary>
        /// Нарисовать заголовки, текущую страницу и индикатор записи.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.File, Px(41), Px(35), Px(25), Theme.Mint);
            Theme.Write(g, "Журнал подключений", Area(65, 12, 424, 44), Theme.Text, 22 * scale, true);
            Theme.Write(g, "До " + Journal.DisplayCount + " последних событий  ·  Время в UTC", Area(29, 51, 640, 23), Theme.Hint, 14 * scale);
            Theme.Circle(g, Px(587), Px(35), Px(4), failed ? Theme.Rose : page == 0 ? Theme.Mint : Theme.Hint);
            Theme.Write(g, failed ? "Сбой записи" : page == 0 ? "Обновляется" : "На паузе",
                Area(599, 20, 130, 30), failed ? Theme.Rose : page == 0 ? Theme.Mint : Theme.Hint, 13 * scale, true);

            Theme.Rect(g, Area(28, 144, 740, 386), 14 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, "ВРЕМЯ", Area(46, 149, 104, 28), Theme.Hint, 12 * scale, true);
            Theme.Write(g, "УРОВЕНЬ", Area(162, 149, 122, 28), Theme.Hint, 12 * scale, true);
            Theme.Write(g, "СОБЫТИЕ", Area(286, 149, 400, 28), Theme.Hint, 12 * scale, true);
            if (filtered.Length == 0)
            {
                Theme.Symbol(g, Glyph.Done, Px(398), Px(309), Px(30), Theme.Mint);
                Theme.Write(g, "Нет событий этого уровня", Area(28, 335, 740, 36),
                    Theme.Soft, 16 * scale, true, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            int pages = Math.Max(1, (filtered.Length + PageSize - 1) / PageSize);
            Theme.Write(g, "Страница " + (page + 1) + " из " + pages + "  ·  Нажмите на событие для подробностей",
                Area(30, 539, 582, 37), Theme.Hint, 13 * scale);
            Theme.Write(g, failed ? "Запись неполная. Проверьте диск." : "Файл содержит домены и IP.",
                Area(234, 603, 284, 44), failed ? Theme.Rose : Theme.Soft, 13 * scale, false,
                Theme.Row | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>
        /// Остановить таймер окна журнала.
        /// </summary>
        /// <param name="disposing">Признак явного освобождения ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer?.Dispose();
            base.Dispose(disposing);
        }
    }
}
