using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class JournalWindow : AppWindow
    {
        readonly Journal journal;
        readonly TextBox records;
        readonly AppButton showFile, networkFile, copy;
        readonly Timer timer = new Timer { Interval = 800 };
        bool failed, gatewayFailure;
        int feedback;
        string view = "";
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
            showFile = ButtonAt("Сводка", 26, 458, 155, 48, () => ShowFile(journal.FilePath),
                Surface.Secondary, Glyph.Folder);
            networkFile = ButtonAt("Подробный лог", 191, 458, 222, 48, () => ShowFile(journal.NetworkFilePath),
                Surface.Secondary, Glyph.Folder);
            networkFile.AccessibleName = "Показать подробный журнал с доменами и IP в Проводнике";
            copy = ButtonAt("Копировать сводку", 423, 458, 231, 48, Copy, Surface.Main, Glyph.Copy);
            Load += (s, e) => UpdateView();
            timer.Tick += (s, e) => UpdateView();
            timer.Start();
        }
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
            catch { Prompt.Tell(this, "Буфер обмена занят", "Повторите копирование или откройте файл журнала.", Notice.Caution); }
        }
        void ShowFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    throw new IOException();
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using (var p = Process.Start(new ProcessStartInfo(explorer, "/select,\"" + path + "\"") { UseShellExecute = false }))
                {
                }
            }
            catch { Prompt.Tell(this, "Файл недоступен", "Скопируйте события из окна или проверьте папку %LOCALAPPDATA%\\RelativeProxy\\Logs.", Notice.Caution); }
        }
        void UpdateView()
        {
            if (feedback > 0 && --feedback == 0)
            {
                copy.Text = "Копировать сводку";
                copy.IconGlyph = Glyph.Copy;
            }
            if (failed != journal.Failed || gatewayFailure != journal.HasGatewayFailure)
            {
                failed = journal.Failed;
                gatewayFailure = journal.HasGatewayFailure;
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
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.File, Px(36), Px(35), Px(23), Theme.Mint);
            Theme.Write(g, "Журнал подключения", Area(58, 14, 442, 41), Theme.Text, 21 * scale, true);
            Theme.Write(g, "Сводка в UTC. Подробный лог содержит домены и IP. Не публикуйте его.", Area(26, 56, 628, 24), Theme.Amber, 14 * scale);
            Theme.Rect(g, Area(26, 95, 628, 318), 11 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, failed ? "Часть событий не записана. Из окна можно скопировать сводку." :
                gatewayFailure ? "502 — прокси отклонил отдельный CONNECT. ProbeOk относится к проверке туннеля." :
                "Журнал хранится только на этом компьютере.",
                Area(26, 414, 628, 42), failed || gatewayFailure ? Theme.Amber : Theme.Hint, 13 * scale, false, Theme.Wrap);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
