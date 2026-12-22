using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class JournalWindow : AppWindow
    {
        const int PageSize = 6;
        static readonly string[] Levels = { "", "INFO", "WARNING", "ERROR" };
        static readonly string[] Labels = { "Все", "Информация", "Предупреждения", "Ошибки" };
        static readonly Color[] Colors = { Theme.Text, Theme.Mint, Theme.Amber, Theme.Rose };

        readonly Journal journal;
        readonly Timer timer = new Timer { Interval = 800 };
        readonly AppButton[] filters = new AppButton[Levels.Length];
        readonly EventRow[] rows = new EventRow[PageSize];
        readonly AppButton back, next, export;
        JournalEntry[] entries = Array.Empty<JournalEntry>();
        JournalEntry[] filtered = Array.Empty<JournalEntry>();
        int selectedFilter, page;
        string latest;
        bool failed;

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

        void RefreshEvents(bool force = false)
        {
            // Keep the page stable while the user is inspecting older entries.
            if (page != 0 && !force)
                return;
            var snapshot = journal.Entries();
            if (!force && latest == snapshot.LastOrDefault() && failed == journal.Failed)
                return;
            latest = snapshot.LastOrDefault();
            failed = journal.Failed;
            entries = snapshot.Reverse().Select(line => new JournalEntry(line)).ToArray();
            filtered = entries.Where(entry => selectedFilter == 0 || entry.Level == Levels[selectedFilter]).ToArray();
            for (int i = 0; i < filters.Length; i++)
            {
                int count = i == 0 ? entries.Length : entries.Count(entry => entry.Level == Levels[i]);
                filters[i].Text = Labels[i] + "  ·  " + count;
                filters[i].Style = selectedFilter == i ? Surface.ChoiceOn : Surface.Choice;
            }
            UpdatePage();
        }

        void SelectFilter(int index)
        {
            selectedFilter = index;
            page = 0;
            RefreshEvents(true);
        }

        void ChangePage(int step)
        {
            page += step;
            if (page == 0)
                RefreshEvents(true);
            else
                UpdatePage();
        }

        void UpdatePage()
        {
            for (int i = 0; i < rows.Length; i++)
                rows[i].Bind(filtered.ElementAtOrDefault(page * PageSize + i));
            back.Enabled = page > 0;
            next.Enabled = (page + 1) * PageSize < filtered.Length;
            Invalidate();
        }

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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.File, Px(41), Px(35), Px(25), Theme.Mint);
            Theme.Write(g, "Журнал подключений", Area(65, 12, 424, 44), Theme.Text, 22 * scale, true);
            Theme.Write(g, "До 300 последних событий  ·  Время в UTC", Area(29, 51, 640, 23), Theme.Hint, 14 * scale);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer?.Dispose();
            base.Dispose(disposing);
        }

        sealed class EventRow : Button
        {
            readonly float scale;
            JournalEntry entry;
            bool hover;

            public EventRow(float scale)
            {
                this.scale = scale;
                BackColor = Theme.Box;
                Cursor = Cursors.Hand;
                DoubleBuffered = true;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                MouseEnter += (s, e) => { hover = true; Invalidate(); };
                MouseLeave += (s, e) => { hover = false; Invalidate(); };
                Click += (s, e) =>
                {
                    if (entry != null)
                        using (var dialog = new JournalDetails(entry))
                            dialog.ShowDialog(FindForm());
                };
            }

            public void Bind(JournalEntry value)
            {
                entry = value;
                Visible = entry != null;
                if (entry != null)
                    AccessibleName = entry.Time + " " + entry.Level + " " + entry.Title + " " + entry.Detail;
                Invalidate();
            }

            int Px(int n) => (int)Math.Round(n * scale);
            Rectangle Area(int x, int y, int w, int h) => new Rectangle(Px(x), Px(y), Px(w), Px(h));

            protected override void OnPaint(PaintEventArgs e)
            {
                if (entry == null)
                    return;
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(hover || (Focused && ShowFocusCues) ? Theme.Raised : Theme.Box);
                Theme.Line(g, Theme.Stroke, Px(16), 0, Width - Px(16), 0, scale);
                Theme.Write(g, entry.Time, Area(16, 0, 111, 57), Theme.Soft, 13 * scale);
                Color accent = entry.Level == "ERROR" ? Theme.Rose : entry.Level == "WARNING" ? Theme.Amber : Theme.Mint;
                Theme.Rect(g, Area(126, 16, 99, 25), 7 * scale, Theme.Mix(Theme.Box, accent, .11f), Color.Transparent);
                Theme.Write(g, entry.Level, Area(126, 16, 99, 25), accent, 12 * scale, true,
                    Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, entry.Title, Area(256, 4, 436, 25), Theme.Text, 15 * scale, true);
                Theme.Write(g, entry.Detail, Area(256, 28, 436, 24), Theme.Hint, 13 * scale);
                Theme.Symbol(g, Glyph.Right, Px(707), Px(28), Px(15), Theme.Hint);
            }
        }
    }

    internal sealed class JournalDetails : AppWindow
    {
        public JournalDetails(JournalEntry entry) : base(584, 452)
        {
            Text = entry.Title;
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 522, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            var detail = Place(new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ForeColor = Theme.Soft,
                BackColor = Theme.Ink,
                Font = new Font("Consolas", 14 * scale, GraphicsUnit.Pixel),
                Text = entry.Raw.Substring(0, 24) + "\r\n" + entry.Raw.Substring(25).Replace(" ", "\r\n")
            }, 28, 72, 528, 294);
            detail.Select(0, 0);
            ButtonAt("Закрыть", 28, 382, 162, 44, Close, Surface.Secondary);
            ButtonAt("Скопировать запись", 318, 382, 238, 44, () =>
            {
                try
                { Clipboard.SetText(entry.Raw); }
                catch { Prompt.Tell(this, "Буфер обмена занят", "Повторите копирование.", Notice.Caution); }
            }, Surface.Main, Glyph.Copy);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.Write(e.Graphics, Text, Area(28, 12, 483, 43), Theme.Text, 20 * scale, true);
        }
    }
}
