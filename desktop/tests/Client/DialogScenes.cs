// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Снимки настоящих окон и всплывающих меню в изолированном приложении с вымышленными данными.
    /// </summary>
    internal static class DialogScenes
    {
        /// <summary>
        /// Проверить дополнительные экраны. Регистрация Chrome и разрешение передачи не вызываются.
        /// </summary>
        /// <param name="folder">Локальный каталог снимков.</param>
        /// <param name="example">Вымышленные подключения.</param>
        /// <param name="log">Тестовый журнал.</param>
        public static void Capture(string folder, ClientSettings example, Journal log)
        {
            var video = example.Groups.Single(group => group.Id == "video");
            var work = example.Groups.Single(group => group.Id == "work");
            var bank = example.Groups.Single(group => group.Id == "bank");
            var readings = new Dictionary<string, ExitReading>
            {
                ["de"] = new ExitReading(34, ExitInfo.Decode("192.0.2.41,DE")),
                ["fi"] = new ExitReading(52, ExitInfo.Decode("192.0.2.42,FI")),
                ["paid"] = new ExitReading(71, ExitInfo.Decode("203.0.113.8,NL"))
            };
            var selected = new Dictionary<string, RouteDecision>
            {
                ["video"] = new RouteDecision("de", "Выбран доступный сервер с низкой задержкой."),
                ["work"] = new RouteDecision("paid", "Выбран разрешённый сервер.")
            };
            TrafficStorage.Reset(new TrafficDay { Day = TrafficDates.Key(DateTime.Today) });
            using (var owner = new PreferencesWindow(true, false, value => { }))
            {
                ShowHidden(owner);
                Save(owner, folder, "preferences");
                Modal(owner, folder, "review", () => RouteReview.Confirm(owner, example, example.Copy(), video.Id, true));
                CaptureUpdate(owner, example, folder);
                CaptureImport(owner, example, folder);
            }
            CaptureForm(new RouteInspector(example, video, true, readings, selected, Array.Empty<RouteObservation>()), folder, "inspect-video");
            CaptureForm(new RouteInspector(example, work, true, readings, selected, Array.Empty<RouteObservation>()), folder, "inspect-work");
            CaptureForm(new GroupWindow(example, video, (next, key) => false), folder, "group");
            CaptureForm(new GroupWindow(example, bank, (next, key) => false), folder, "exception");
            CaptureForm(new GroupWindow(example, example.Rest, (next, key) => false), folder, "default");
            CaptureForm(new GroupWindow(example, null, (next, key) => false), folder, "new-group");
            CaptureForm(new NewProfileWindow(example, null, false), folder, "manual");
            CaptureForm(new NewProfileWindow(example, example.Active, false), folder, "manual-saved");
            CaptureForm(new SubscriptionWindow(example, null, CancellationToken.None), folder, "subscribe");
            CaptureForm(new Prompt("Отключить все маршруты?", "Туннель и блокировка будут сняты. " +
                "Приложения смогут использовать обычную сеть Windows.", Notice.Caution, "Отключить"), folder, "prompt");
            CaptureForm(new TrayNotice("Часть маршрутов недоступна", "Видео · нет разрешённых серверов.", () => { }),
                folder, "notice");
            using (var region = new ChromeRegion())
                CaptureForm(new ChromeWindow(region), folder, "region");
            CaptureForm(new JournalWindow(log), folder, "journal");
            CaptureForm(new JournalDetails(new JournalEntry("2026-12-25 12:00:00Z INFO event=Online")), folder, "event");
            CaptureForm(new RoutesWindow(TrafficPlan.Sample()), folder, "legacy");
            CaptureForm(new RoutePreview(TrafficPlan.Sample()), folder, "legacy-preview");
        }

        /// <summary>
        /// Сверяет предупреждение об уходе адреса на платный профиль до применения.
        /// </summary>
        /// <param name="owner">Окно для диалога.</param>
        /// <param name="example">Тестовые подключения и назначения.</param>
        /// <param name="folder">Каталог обезличенных снимков.</param>
        static void CaptureUpdate(Form owner, ClientSettings example, string folder)
        {
            var current = example.Copy();
            current.Rest = RouteGroup.Default(false);
            current.Groups.Single(group => group.Id == "work").Items.Add(new RouteMember("windows", "chrome.exe"));
            using (var stream = typeof(DialogScenes).Assembly.GetManifestResourceStream("v2fly-a.yml"))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                var older = new CatalogDirectory(new V2FlyRelease("20261224120000", bytes, V2FlyRelease.Digest(bytes)));
                current.Catalog = older.Propose(current).Build();
            }
            var next = current.Copy();
            next.Catalog = CatalogDirectory.Seed.Value.Propose(current).Build();
            Modal(owner, folder, "catalog-review", () => RouteReview.Confirm(owner, current, next, null, true), dialog =>
            {
                var controls = ((EditorWindow)dialog).Body.Controls;
                var summary = string.Join("\n", controls.OfType<Label>().Select(label => label.Text));
                if (!summary.Contains("old.delivery.test") || !summary.Contains("chrome.exe") ||
                    !summary.Contains("платный прокси") || !summary.Contains("напрямую"))
                    throw new InvalidOperationException("Both application and fallback routes must be visible");
                var details = controls.OfType<Panel>().SelectMany(panel => panel.Controls.OfType<AppButton>())
                    .Single(button => button.AccessibleName == "Все изменения");
                Modal(dialog, folder, "catalog-details", details.PerformClick, list =>
                {
                    var text = ((EditorWindow)list).Body.Controls.OfType<TextBox>().Single().Text;
                    if (!text.Contains("old.delivery.test") || !text.Contains("chrome.exe") || !text.Contains("Twitch"))
                        throw new InvalidOperationException("Full changes must remain accessible");
                });
            });
        }

        /// <summary>
        /// Пройти до предпросмотра формата без обращения к поставщику и до ожидания локальной пары.
        /// </summary>
        /// <param name="owner">Окно для диалога.</param>
        /// <param name="example">Временные данные.</param>
        /// <param name="folder">Каталог снимков.</param>
        static void CaptureImport(Form owner, ClientSettings example, string folder)
        {
            var source = new SubscriptionRecord { Name = "Север", Url = "https://provider.example/source" };
            var preview = new SubscriptionPreview();
            foreach (var server in example.Connections.Where(profile => !profile.Server.IsProxy))
                preview.Items.Add(new ImportItem(server.Name, server.Country, server.Id, server.Server));
            preview.Items.Add(new ImportItem("Париж", "FR", null, null, "XHTTP не поддерживается"));
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var change = new SubscriptionChange(example, source, preview, now);
            Modal(owner, folder, "preview", () => SubscriptionWindow.Preview(owner, change, preview, now));
            CaptureForm(new SubscriptionWindow(change.Next, change.Next.Subscriptions.Single(), CancellationToken.None),
                folder, "subscription");
            var loopback = new PairNetwork("Локальная сеть", IPAddress.Loopback, IPAddress.Parse("255.0.0.0"));
            CaptureForm(new TransferWindow(change.Next, new[] { loopback }), folder, "transfer");
            using (var window = new PairWindow(loopback, true, "Проверка локального переноса", () => Array.Empty<byte>()))
            {
                ShowHidden(window);
                var elapsed = Stopwatch.StartNew();
                while (elapsed.ElapsedMilliseconds < 3000 && window.Controls.OfType<Button>().Any(button => button.Text == "Подготовка…"))
                {
                    Thread.Sleep(20);
                    Application.DoEvents();
                }
                Save(window, folder, "pair-loopback");
                window.Close();
            }
        }

        /// <summary>
        /// Дождаться модального окна команды и закрыть его без подтверждения.
        /// </summary>
        /// <param name="owner">Активное окно.</param>
        /// <param name="folder">Каталог снимков.</param>
        /// <param name="name">Название действия.</param>
        /// <param name="open">Открытие окна.</param>
        /// <param name="inspect">Чтение полей перед закрытием, при необходимости.</param>
        public static void Modal(Form owner, string folder, string name, Action open, Action<Form> inspect = null)
        {
            bool captured = false;
            owner.BeginInvoke(new Action(() =>
            {
                var dialog = Application.OpenForms.Cast<Form>().LastOrDefault(form => form.Modal);
                if (dialog == null)
                    return;
                try
                {
                    dialog.Opacity = 0;
                    dialog.PerformLayout();
                    inspect?.Invoke(dialog);
                    if (folder != null)
                        Save(dialog, folder, name);
                    captured = true;
                }
                finally { dialog.DialogResult = DialogResult.Cancel; }
            }));
            open();
            if (!captured)
                throw new InvalidOperationException("Expected a dialog for " + name);
        }

        /// <summary>
        /// Проверить размер списка команд без запуска выбранного действия.
        /// </summary>
        /// <param name="owner">Контекстное меню или его владелец.</param>
        /// <param name="folder">Каталог снимков.</param>
        /// <param name="name">Название меню.</param>
        public static void Menu(Control owner, string folder, string name)
        {
            var menu = owner as ContextMenuStrip ?? owner.ContextMenuStrip;
            menu.Opacity = 0;
            menu.Show(Point.Empty);
            if (!menu.Visible || menu.Items.Count == 0)
                throw new InvalidOperationException("Missing menu " + name);
            Save(menu, folder, name);
            menu.Close();
            menu.Opacity = 1;
        }

        /// <summary>
        /// Показать редактор без вывода пользовательских данных на экран.
        /// </summary>
        /// <param name="window">Тестовое окно.</param>
        static void ShowHidden(Form window)
        {
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            window.PerformLayout();
            Application.DoEvents();
        }

        /// <summary>
        /// Сохранить первое и при необходимости последнее положение прокрутки.
        /// </summary>
        /// <param name="window">Проверяемое окно.</param>
        /// <param name="folder">Каталог снимков.</param>
        /// <param name="name">Имя файла без расширения.</param>
        static void CaptureForm(Form window, string folder, string name)
        {
            using (window)
            {
                ShowHidden(window);
                Save(window, folder, name);
                if (window is EditorWindow editor && editor.Body.VerticalScroll.Visible)
                {
                    editor.Body.AutoScrollPosition = new Point(0, editor.Body.VerticalScroll.Maximum);
                    Application.DoEvents();
                    Save(window, folder, name + "-end");
                }
            }
        }

        /// <summary>
        /// Нарисовать только проверяемое окно, исключив рабочий стол.
        /// </summary>
        /// <param name="control">Элемент с созданным дескриптором.</param>
        /// <param name="folder">Каталог снимков.</param>
        /// <param name="name">Безопасное имя примера.</param>
        static void Save(Control control, string folder, string name)
        {
            using (var image = new Bitmap(control.Width, control.Height))
            {
                control.DrawToBitmap(image, control.ClientRectangle);
                image.Save(Path.Combine(folder, "dialog-" + name + ".png"), ImageFormat.Png);
            }
        }
    }
}
