// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Исполнитель тестов редактора и журнала WinForms.
    /// </summary>
    internal static class Program
    {
        /// <summary>
        /// Заголовок тестового приложения.
        /// </summary>
        public const string Title = "Editor tests";

        /// <summary>
        /// Число проверенных условий.
        /// </summary>
        private static int checks;

        /// <summary>
        /// Проверить состояние формы.
        /// </summary>
        /// <param name="condition">Ожидаемое условие.</param>
        /// <param name="message">Пояснение при ошибке.</param>
        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);

            checks++;
        }

        /// <summary>
        /// Открыть невидимое окно редактора.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="readOnly">Признак режима просмотра.</param>
        /// <returns>Подготовленное окно для теста.</returns>
        private static RoutesWindow Open(TrafficPlan plan, bool readOnly = false)
        {
            var window = new RoutesWindow(plan, readOnly) { Opacity = 0 };
            window.Show();
            return window;
        }

        /// <summary>
        /// Найти доступные на экране кнопки редактора.
        /// </summary>
        /// <param name="window">Окно редактора.</param>
        /// <returns>Видимые кнопки.</returns>
        private static IEnumerable<AppButton> Buttons(Form window)
        {
            return window.Controls.OfType<AppButton>().Where(button => button.Visible);
        }

        /// <summary>
        /// Найти кнопку действия по подписи.
        /// </summary>
        /// <param name="window">Окно редактора.</param>
        /// <param name="label">Текст кнопки.</param>
        /// <returns>Кнопка с указанным текстом.</returns>
        private static AppButton Button(Form window, string label)
        {
            return Buttons(window).Single(button => button.Text == label && button.IconGlyph != Glyph.Plus);
        }

        /// <summary>
        /// Найти видимое поле редактора.
        /// </summary>
        /// <param name="window">Окно редактора.</param>
        /// <returns>Активное поле ввода.</returns>
        private static TextBox Input(Form window)
        {
            return window.Controls.OfType<ServerField>().Single(field => field.Visible).Input;
        }

        /// <summary>
        /// Ввести правило и нажать кнопку добавления.
        /// </summary>
        /// <param name="window">Окно редактора.</param>
        /// <param name="text">Ввод пользователя.</param>
        /// <param name="target">Название целевого списка.</param>
        private static void Add(Form window, string text, string target)
        {
            Input(window).Text = text;
            Prompt.LastMessage = null;
            Buttons(window).Single(button => button.IconGlyph == Glyph.Plus && button.Text == target).PerformClick();
        }

        /// <summary>
        /// Проверить добавление, перенос и подтверждение правил.
        /// </summary>
        private static void CheckEditing()
        {
            using (var window = Open(TrafficPlan.All))
            {
                Add(window, "https://Example.org/path", "Через прокси");
                Check(Input(window).Text == "", "Adding a rule clears the active field");
                Add(window, "example.org", "Через прокси");
                Check(Prompt.LastMessage == "Правило уже есть в этом списке.", "Normalized duplicate");

                Prompt.Confirm = false;
                Add(window, "example.org", "Напрямую");
                Check(Prompt.LastMessage == "Перенести правило?" && Input(window).Text == "example.org",
                    "Declining a move preserves the pending input");
                Button(window, "Программа").PerformClick();
                Button(window, "Сохранить").PerformClick();
                Check(Input(window).Text == "example.org" && window.Result == null, "Pending field blocks save");

                Prompt.Confirm = true;
                Add(window, "example.org", "Напрямую");
                Button(window, "Программа").PerformClick();
                Add(window, "BROWSER.EXE", "Через прокси");
                Button(window, "Напрямую").PerformClick();
                Prompt.Confirm = false;
                Button(window, "Сохранить").PerformClick();
                Check(Prompt.LastMessage == "Разрешить прямой выход?" && UserSettings.Saved == null,
                    "Declining direct access leaves settings untouched");

                Prompt.Confirm = true;
                Button(window, "Сохранить").PerformClick();
                var result = window.Result;
                Check(window.DialogResult == DialogResult.OK && result == UserSettings.Saved, "Save returns the persisted plan");
                Check(!result.DefaultProxy && result.Items.Count == 2, "Both columns share one plan");
                Check(result.Items[0].Name == "browser.exe" && result.Items[0].App && result.Items[0].Proxy, "App first");
                Check(result.Items[1].Name == "example.org" && !result.Items[1].Proxy, "Moved domain");
            }
        }

        /// <summary>
        /// Проверить переходы страниц при изменении списков.
        /// </summary>
        /// <param name="original">Исходный план маршрутов.</param>
        private static void CheckPaging(TrafficPlan original)
        {
            using (var window = Open(original))
            {
                var next = Buttons(window).Single(button => button.AccessibleName == "Следующая страница" && button.Enabled);
                next.PerformClick();
                Check(!next.Enabled, "Last page");
                Buttons(window).Single(button => button.AccessibleName == "Перенести в «Напрямую»").PerformClick();
                Check(!next.Enabled, "Moving the last row clamps the source page");
                var remove = Buttons(window).Where(button => button.IconGlyph == Glyph.Remove).OrderBy(button => button.Top);
                remove.First(button => button.Left > window.Width / 2).PerformClick();
                Button(window, "Сохранить").PerformClick();
                Check(window.Result.Items.Select(item => item.Name).SequenceEqual(original.Items.Take(5).Select(item => item.Name)),
                    "Move inserts at the top and delete preserves order");
                Check(original.Items.Count == 6, "The original plan stays immutable");
            }
        }

        /// <summary>
        /// Проверить запрет изменений при активном туннеле.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        private static void CheckReadOnly(TrafficPlan plan)
        {
            using (var window = Open(plan, readOnly: true))
            {
                Check(Input(window).ReadOnly && !Button(window, "Напрямую").Enabled, "Read-only input and default route");
                Check(Buttons(window).All(button => button.IconGlyph != Glyph.Remove &&
                    !(button.AccessibleName ?? "").StartsWith("Перенести") &&
                    (button.IconGlyph != Glyph.Plus || !button.Enabled)), "No writable actions");
                Check(Buttons(window).Any(button => button.AccessibleName == "Следующая страница" && button.Enabled),
                    "Paging stays available");
                Check(Button(window, "Проверить правило").Enabled, "Read-only preview stays available");
                Button(window, "Закрыть").PerformClick();
                Check(window.Result == null, "Closing read-only mode returns no changes");
            }
        }

        /// <summary>
        /// Проверить перенос и добавление на пределе числа правил.
        /// </summary>
        private static void CheckLimit()
        {
            var rules = Enumerable.Range(0, TrafficPlan.Limit).Select(index => new RouteEntry(false, true, index + ".example"));
            using (var window = Open(new TrafficPlan(true, rules)))
            {
                Add(window, "extra.example", "Напрямую");
                Check(Prompt.LastMessage.Contains("128"), "Shared limit");
                Add(window, "0.example", "Напрямую");
                Button(window, "Сохранить").PerformClick();
                Check(window.Result.Items.Count == TrafficPlan.Limit && !window.Result.Items[0].Proxy,
                    "Moving an existing rule at capacity is legal");
            }
        }

        /// <summary>
        /// Проверить смену флага и сброс страны на панели подключения.
        /// </summary>
        private static void CheckConnectionStrip()
        {
            using (var strip = new ConnectionStrip(1) { Size = new Size(700, 80) })
            using (var image = new Bitmap(strip.Width, strip.Height))
            {
                // Красный есть на флаге Нидерландов, но отсутствует на флаге Украины и в палитре панели.
                bool HasRed()
                {
                    strip.DrawToBitmap(image, strip.ClientRectangle);
                    for (int pixelY = 0; pixelY < image.Height; pixelY += 2)
                        for (int pixelX = 0; pixelX < image.Width; pixelX += 2)
                        {
                            var pixel = image.GetPixel(pixelX, pixelY);
                            if (pixel.R > 160 && pixel.G < 80 && pixel.B < 80)
                                return true;
                        }
                    return false;
                }

                var nl = ExitInfo.Decode("203.0.113.42,NL");
                strip.Reset(true);
                strip.SetExit(nl);
                Check(HasRed() && strip.AccessibleDescription.Contains("Страна Нидерланды"), "Flag and accessible name");
                strip.SetExit(ExitInfo.Decode("203.0.113.42,UA"));
                Check(!HasRed() && strip.AccessibleDescription.Contains("Страна Украина"), "Country change");
                strip.SetExit(nl);
                strip.SetExit(ExitInfo.Decode("203.0.113.42,XX"));
                Check(!HasRed() && strip.AccessibleDescription.Contains("Страна Нет данных"), "Unknown country clears flag");
                strip.SetExit(nl);
                strip.Reset(false);
                strip.SetExit(nl);
                Check(!HasRed() && strip.AccessibleDescription.Contains("Страна —"), "Late reading after disconnect");
            }
        }

        /// <summary>
        /// Проверить навигацию и фильтрацию в окне журнала.
        /// </summary>
        private static void CheckJournalWindow()
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "JournalUI-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var journal = new Journal(directory))
                using (var window = new JournalWindow(journal) { Opacity = 0 })
                {
                    journal.Add(EventId.AppStart);
                    journal.Add(EventId.Degraded);
                    journal.Add(new Diagnostic(EventId.ProxyRejected, 407));
                    for (int index = 0; index < 6; index++)
                        journal.Add(EventId.ProbeOk);
                    window.Show();
                    var buttons = window.Controls.OfType<Button>().ToArray();
                    var next = buttons.Single(button => button.AccessibleName == "Предыдущие события");
                    Check(next.Enabled, "Multiple pages of events");
                    next.PerformClick();
                    Check(!next.Enabled, "Last page of events");
                    buttons.Single(button => button.Text.StartsWith("Ошибки")).PerformClick();
                    Check(buttons.Count(button => button.Visible && (button.AccessibleName ?? "").Contains(" ERROR ")) == 1,
                        "Journal filter selects errors");
                    journal.Add(new Diagnostic(EventId.ProxyRejected, 502));
                    buttons.Single(button => button.Text.StartsWith("Ошибки")).PerformClick();
                    Check(buttons.Count(button => button.Visible && (button.AccessibleName ?? "").Contains(" ERROR ")) == 2,
                        "Changing filters preserves previous rows and includes new events once");
                    Check(buttons.Where(button => button.Visible).All(button => window.ClientRectangle.Contains(button.Bounds)),
                        "Journal buttons fit the client area");
                }
            }
            finally
            {
                if (System.IO.Directory.Exists(directory))
                    System.IO.Directory.Delete(directory, true);
            }
        }
        /// <summary>
        /// Проверить защиту и атомарную замену тестового снимка в отдельной временной папке.
        /// </summary>
        private static void CheckProtectedFile()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RpData-" + Guid.NewGuid().ToString("N"));
            string path = System.IO.Path.Combine(directory, "fixture.dpapi");
            try
            {
                var store = new ProtectedFile(path);
                var data = System.Text.Encoding.UTF8.GetBytes("private-test-value");
                Check(store.Read() == null, "New protected file");
                store.Write(data);
                Check(store.Read().SequenceEqual(data) &&
                    !System.Text.Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(path)).Contains("private-test-value"),
                    "DPAPI round trip without plaintext");
                var next = data.Reverse().ToArray();
                store.Write(next);
                Check(store.Read().SequenceEqual(next) && System.IO.Directory.GetFiles(directory).Length == 1,
                    "Atomic replacement leaves one file");
                System.IO.File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                bool rejected = false;
                try { store.Read(); }
                catch (System.Security.Cryptography.CryptographicException) { rejected = true; }
                Check(rejected && System.IO.File.ReadAllBytes(path).Length == 3, "Corrupt file retained");
            }
            finally
            {
                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
                if (System.IO.Directory.Exists(directory))
                    System.IO.Directory.Delete(directory);
            }
        }

        /// <summary>
        /// Проверить окно журнала, отдельный файл DPAPI и редактор с настройками в памяти.
        /// </summary>
        /// <param name="args">Параметры тестового режима или пустой массив.</param>
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--managed-control")
            {
                ManagedControl.Run(int.Parse(args[1])).GetAwaiter().GetResult();
                return;
            }
            Application.EnableVisualStyles();
            CheckProtectedFile();
            CheckConnectionStrip();
            CheckJournalWindow();
            CheckEditing();
            var rules = Enumerable.Range(0, 6).Select(index => new RouteEntry(false, true, index + ".example"));
            var plan = new TrafficPlan(true, rules);
            CheckPaging(plan);
            CheckReadOnly(plan);
            CheckLimit();
            Console.WriteLine(checks + " WinForms checks passed. Settings were kept in memory.");
        }
    }
}
