// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Исполнитель тестов редактора и журнала WinForms.
    /// </summary>
    internal static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

        /// <summary>
        /// Разово отобразить окно из сборки Release на Windows с демонстрационными данными.
        /// Сеанс не запускается. В снимок попадает только сама форма.
        /// </summary>
        private static void CaptureDesktop()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_REF") != "refs/heads/docs/desktop-screenshot-0.7.1" ||
                Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted")
                return;

            var desktop = Assembly.LoadFrom(Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"),
                "desktop", "bin", "Release", "net48", "RelativeProxy.exe"));
            Type Client(string name) => desktop.GetType("RelativeProxy." + name, true);
            object Create(string name, params object[] args) => Activator.CreateInstance(Client(name), args);
            var temp = Path.Combine(Path.GetTempPath(), "RelativeProxy-docs-" + Guid.NewGuid().ToString("N"));
            using (var journal = (IDisposable)Create("Journal", temp, Journal.LimitBytes))
            using (var wake = new System.Threading.AutoResetEvent(false))
            using (var surface = new Panel { Size = new Size(760, 812) })
            using (var window = (Form)Create("MainWindow", false, wake, journal))
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                void Set(string name, object value) => window.GetType().GetField(name, flags).SetValue(window, value);
                void Apply(string name, params object[] args) => window.GetType().GetMethod(name, flags).Invoke(window, args);

                var example = Create("Profile", "https", "proxy.example.com", "8443", "demo", "demonstration");
                var items = Array.CreateInstance(Client("RouteEntry"), 1);
                items.SetValue(Create("RouteEntry", false, false, "files.example.org"), 0);
                Set("plan", Create("TrafficPlan", true, items));
                Set("selected", Create("ProfileSlot", 1, "Основной"));
                Set("saved", example);
                Set("session", Create("Session"));
                Set("isBusy", true);
                Apply("UseSaved");
                var health = new ConnectionHealth();
                health.Record(RouteResult.Ready, 0);
                Apply("UpdateSession", health.Code, health.Message, example);
                Apply("UpdateSession", "EXIT_IP", "203.0.113.42,NL", example);
                Apply("UpdateSession", "PING", "38", example);

                // Дочернее окно не ограничено высотой виртуального монитора CI.
                surface.CreateControl();
                window.TopLevel = false;
                window.StartPosition = FormStartPosition.Manual;
                window.Bounds = surface.ClientRectangle;
                surface.Controls.Add(window);
                window.Show();
                window.ActiveControl = null;
                // Сохранить пропорции строки из трёх снимков в README.
                window.MaximumSize = surface.Size;
                const uint noZOrderOrActivation = 0x0004 | 0x0010;
                SetWindowPos(window.Handle, IntPtr.Zero, 0, 0, 760, 812, noZOrderOrActivation);
                if (window.Size != surface.Size || window.ClientSize != surface.Size)
                    window.Size = new Size(704, 752);
                window.PerformLayout();
                window.Refresh();
                Console.WriteLine("Desktop size {0}, client {1}", window.Size, window.ClientSize);
                using (var image = new Bitmap(window.Width, window.Height, PixelFormat.Format32bppRgb))
                using (var png = new MemoryStream())
                {
                    window.DrawToBitmap(image, window.ClientRectangle);
                    image.Save(png, ImageFormat.Png);
                    var data = Convert.ToBase64String(png.ToArray());
                    Console.WriteLine("::group::Desktop demo (PNG, base64)");
                    for (int i = 0; i < data.Length; i += 2048)
                        Console.WriteLine("DesktopDemoPNG " + data.Substring(i, Math.Min(2048, data.Length - i)));
                    Console.WriteLine("::endgroup::");
                }
            }
        }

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
            var rules = Enumerable.Range(0, TrafficPlan.Limit).Select(i => new RouteEntry(false, true, i + ".example"));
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
                    for (int i = 0; i < 6; i++)
                        journal.Add(EventId.ProbeOk);
                    window.Show();
                    var buttons = window.Controls.OfType<Button>().ToArray();
                    var next = buttons.Single(button => button.AccessibleName == "Предыдущие события");
                    Check(next.Enabled, "Multiple pages of events");
                    next.PerformClick();
                    Check(!next.Enabled, "Last page of events");
                    buttons.Single(b => b.Text.StartsWith("Ошибки")).PerformClick();
                    Check(buttons.Count(b => b.Visible && (b.AccessibleName ?? "").Contains(" ERROR ")) == 1,
                        "Journal filter selects errors");
                    journal.Add(new Diagnostic(EventId.ProxyRejected, 502));
                    buttons.Single(b => b.Text.StartsWith("Ошибки")).PerformClick();
                    Check(buttons.Count(b => b.Visible && (b.AccessibleName ?? "").Contains(" ERROR ")) == 2,
                        "Changing filters preserves previous rows and includes new events once");
                    Check(buttons.Where(b => b.Visible).All(b => window.ClientRectangle.Contains(b.Bounds)),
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
        /// Проверить окно журнала и редактор с настройками в памяти.
        /// </summary>
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            CheckJournalWindow();
            CheckEditing();
            var rules = Enumerable.Range(0, 6).Select(i => new RouteEntry(false, true, i + ".example"));
            var plan = new TrafficPlan(true, rules);
            CheckPaging(plan);
            CheckReadOnly(plan);
            CheckLimit();
            CaptureDesktop();
            Console.WriteLine(checks + " WinForms checks passed. Settings were kept in memory.");
        }
    }
}
