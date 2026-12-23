using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно последних событий сеанса.
    /// </summary>
    internal sealed class JournalWindow : AppWindow
    {
        /// <summary>
        /// Источник локальных событий.
        /// </summary>
        readonly Journal journal;

        /// <summary>
        /// Поле просмотра и выделения текста.
        /// </summary>
        readonly TextBox records;

        /// <summary>
        /// Кнопка показа файла в проводнике.
        /// </summary>
        readonly AppButton showFile;

        /// <summary>
        /// Кнопка копирования видимых записей.
        /// </summary>
        readonly AppButton copy;

        /// <summary>
        /// Таймер чтения журнала.
        /// </summary>
        readonly Timer timer = new Timer { Interval = 800 };

        /// <summary>
        /// Признак неполной записи на диск.
        /// </summary>
        bool failed;

        /// <summary>
        /// Число тактов до возврата подписи кнопки.
        /// </summary>
        int feedback;

        /// <summary>
        /// Снимок текста, доступный для копирования.
        /// </summary>
        string view = "";

        /// <summary>
        /// Создать окно просмотра журнала.
        /// </summary>
        /// <param name="source">Журнал текущего сеанса.</param>
        public JournalWindow(Journal source) : base(680, 534, Theme.Scale(680, 584))
        {
            journal = source;
            Text = "Журнал · " + Program.Title;
            StartPosition = FormStartPosition.CenterScreen;
            var close = ButtonAt("", 620, 16, 38, 38, Close, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть журнал";
            CancelButton = close;
            records = Place(new TextBox
            {
                AccessibleName = "События подключения",
                ReadOnly = true,
                Multiline = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                ForeColor = Theme.Soft,
                BackColor = Theme.Box,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 13.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel),
                ShortcutsEnabled = true,
                HideSelection = false
            }, 40, 110, 600, 286);
            int line = records.Font.Height;
            records.Height = Px(286) / line * line;
            records.Top = Px(254) - records.Height / 2;
            showFile = ButtonAt("Показать файл", 26, 458, 234, 48, ShowFile, Surface.Secondary, Glyph.Folder);
            copy = ButtonAt("Скопировать", 420, 458, 234, 48, Copy, Surface.Main, Glyph.Copy);
            Load += (s, e) => UpdateView();
            timer.Tick += (s, e) => UpdateView();
            timer.Start();
        }

        /// <summary>
        /// Скопировать отображаемые записи.
        /// </summary>
        void Copy()
        {
            try
            {
                if (string.IsNullOrEmpty(view))
                    return;
                Clipboard.SetText(view, TextDataFormat.UnicodeText);
                feedback = 3;
                copy.Text = "Скопировано";
                copy.IconGlyph = Glyph.Done;
            }
            catch
            {
                Prompt.Tell(this, "Буфер обмена занят", "Повторите копирование или откройте файл журнала.", Notice.Caution);
            }
        }

        /// <summary>
        /// Открыть папку и выделить файл журнала.
        /// </summary>
        void ShowFile()
        {
            try
            {
                if (string.IsNullOrEmpty(journal.FilePath) || !File.Exists(journal.FilePath))
                    throw new IOException();
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using (var p = Process.Start(new ProcessStartInfo(explorer, "/select,\"" + journal.FilePath + "\"") { UseShellExecute = false }))
                {
                }
            }
            catch
            {
                Prompt.Tell(this, "Файл недоступен", "Скопируйте события из окна или проверьте папку %LOCALAPPDATA%\\RelativeProxy\\Logs.",
                 Notice.Caution);
            }
        }

        /// <summary>
        /// Обновить записи, сохранив текущее выделение пользователя.
        /// </summary>
        void UpdateView()
        {
            if (feedback > 0 && --feedback == 0)
            {
                copy.Text = "Скопировать";
                copy.IconGlyph = Glyph.Copy;
            }
            if (failed != journal.Failed)
            {
                failed = journal.Failed;
                Invalidate();
            }
            var tail = journal.Snapshot();
            if (view == tail || records.SelectionLength != 0)
                return;
            view = tail;
            records.Text = tail;
            records.SelectionStart = records.TextLength;
            records.SelectionLength = 0;
            records.ScrollToCaret();
            copy.Enabled = view.Length > 0;
        }

        /// <summary>
        /// Нарисовать рамку и состояние записи на диск.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.File, Px(36), Px(35), Px(23), Theme.Mint);
            Theme.Write(g, "Журнал подключения", Area(58, 14, 442, 41), Theme.Text, 21 * scale, true);
            Theme.Write(g, "До 100 событий текущего сеанса. Время указано в UTC.", Area(26, 56, 628, 24), Theme.Soft, 14 * scale);
            Theme.Rect(g, Area(26, 95, 628, 318), 11 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, failed ? "Не все события записаны на диск. Можно скопировать их из окна." :
                "Журнал хранится только на этом компьютере.",
                Area(26, 414, 628, 42), failed ? Theme.Amber : Theme.Hint, 13 * scale);
        }

        /// <summary>
        /// Освободить таймер просмотра.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
