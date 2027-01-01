// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// STA-тесты реальных шаблонов, навигации и проекций сеанса. Рабочий процесс не запускается.
/// </summary>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Счётчик выполненных проверок.
    /// </summary>
    private static int checks;

    /// <summary>
    /// Необязательная папка для ручного сравнения кадров.
    /// </summary>
    private static string output;

    /// <summary>
    /// Остановить прогон с описанием нарушенного условия.
    /// </summary>
    /// <param name="condition">Проверяемое требование.</param>
    /// <param name="message">Название сценария.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        checks++;
    }

    /// <summary>
    /// Запустить WPF в потоке STA с очередью диспетчера.
    /// </summary>
    /// <param name="args">Необязательная папка снимков либо явный внешний тест.</param>
    /// <returns>Код завершения.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--probe"])
        {
            DirectExitCheck.Run();
            return 0;
        }
        try
        {
            if (args is ["--compatibility", var directory])
            {
                Compatibility(Path.GetFullPath(directory));
                return 0;
            }
            if (args.Length != 0)
                output = Directory.CreateDirectory(Path.GetFullPath(args[0])).FullName;
            var app = new App();
            app.InitializeComponent();
            var errors = new StringWriter();
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(errors));
            app.DispatcherUnhandledException += (_, e) =>
            {
                Console.Error.WriteLine(e.Exception);
                e.Handled = true;
                app.Shutdown(1);
            };
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await Run().WaitAsync(TimeSpan.FromMinutes(3));
                    PresentationTraceSources.DataBindingSource.Flush();
                    Require(errors.ToString().Length == 0, errors.ToString());
                    Console.WriteLine($"WPF — {checks} assertions passed. No tray, TUN or user settings.");
                    app.Shutdown();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    app.Shutdown(1);
                }
            });
            return app.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    /// <summary>
    /// Обойти визуальные дочерние элементы, включая применённые шаблоны.
    /// </summary>
    /// <param name="root">Начало обхода.</param>
    /// <returns>Видимые и свёрнутые элементы заданного типа.</returns>
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    /// <summary>
    /// Дождаться привязок и компоновки без блокирования STA.
    /// </summary>
    /// <param name="window">Скрытое окно.</param>
    /// <returns>Завершение отрисовки.</returns>
    private static async Task Layout(Window window)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (window.DataContext is MainViewModel model)
        {
            if (model.Page is HomeViewModel home)
                await home.UsageReady;
            if (model.Page is TrafficViewModel traffic)
                await traffic.Ready;
        }
        window.UpdateLayout();
    }

    /// <summary>
    /// Снять кадр реального дерева WPF в заданном разрешении.
    /// </summary>
    /// <param name="window">Главное окно.</param>
    /// <param name="name">Имя сценария.</param>
    /// <param name="scale">Отношение физических пикселей к логическим.</param>
    /// <returns>Завершение отрисовки.</returns>
    private static async Task Capture(Window window, string name, double scale = 1)
    {
        await Layout(window);
        if (output != null)
            await Task.Delay(260);
        var content = (FrameworkElement)window.Content;
        // Размер в DIP зависит от DPI хост-монитора. Округление вверх захватит часть пикселя вне окна.
        int w = (int)Math.Floor(content.ActualWidth * scale + 1e-6);
        int h = (int)Math.Floor(content.ActualHeight * scale + 1e-6);
        Require(w > 0 && h > 0, name + " dimensions");
        var image = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(content);
        var pixel = new byte[4];
        foreach (var (x, y) in new[] { (0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1) })
        {
            image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            Require(pixel[3] >= 250, $"Transparent edge in {name} at {scale:P0}, pixel {x},{y}");
        }
        if (output == null)
            return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(output, name + "-" + (int)(100 * scale) + ".png"));
        encoder.Save(file);
    }

    /// <summary>
    /// Открыть невидимое для пользователя рабочее окно.
    /// </summary>
    /// <param name="model">Клиент в памяти.</param>
    /// <returns>Окно с применёнными шаблонами.</returns>
    private static MainWindow Open(MainViewModel model)
    {
        var window = new MainWindow(model)
        {
            ShowInTaskbar = false,
            Opacity = 0,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000,
            Top = -16000,
            Width = 1140,
            Height = 814
        };
        window.Show();
        return window;
    }

    /// <summary>
    /// Проверить первое подключение, основное окно и все разделы.
    /// </summary>
    /// <returns>Завершение набора.</returns>
    private static async Task Run()
    {
        CheckProtectedFile();
        Compatibility();
        DirectExitCheck.CheckLocalChallenge();
        string folder = Path.Combine(Path.GetTempPath(), "RelativeProxy-UI-" + Guid.NewGuid().ToString("N"));
        await JournalDetails(folder);
        await ConnectionDetails(folder);
        await GroupDetails(folder);
        using var log = new Journal(folder);
        log.Add(EventId.AppStart);
        using (var empty = Create(new ClientSettings(), log, folder))
        {
            var window = Open(empty);
            await Capture(window, "empty");
            await empty.Connect();
            Require(empty.Page is ConnectionsViewModel { Rows.Length: 0 } && empty.Running == null, "First launch must not request elevation");
            await Capture(window, "empty-list");
            window.Close();
        }
        using var model = Create(ConnectedExample(), log, folder);
        var view = Open(model);
        await Capture(view, "idle");
        Menu(view, false);
        Require(!model.HasStatusDetails, "Disconnected hint is plain text");
        log.Add(EventId.AdapterBusy);
        model.SetStatus("ERROR", "Ошибка подключения", "Имя туннеля занято.");
        await Layout(view);
        await Capture(view, "connection-error");
        await Click(view, model.Detail);
        var journal = view.OwnedWindows.OfType<JournalWindow>().Single();
        Require(model.Section == DesktopPage.Home && journal.DataContext is JournalViewModel { Selected.Title: "Имя туннеля занято" },
            "Error opens the relevant journal entry without leaving overview");
        await Capture(journal, "journal-entry");
        journal.Close();
        Online(model);
        CheckGlobe(model);
        await Capture(view, "online");
        foreach (var page in Enum.GetValues<DesktopPage>())
        {
            model.Navigate(page);
            await Capture(view, page.ToString());
            Require(model.Section == page, "Navigation " + page);
        }
        var settings = model.Preferences();
        await Capture(view, "preferences");
        model.Sheets.Back();
        await settings;
        await Interaction(model, view);
        await ShellCommands(model, view);
        await ResizeHorizontally(model, view);
        await Layouts(model, view);
        await Offline(model);
        await Editors(model, view);
        await Legacy(model, view);
        view.Close();
        using var session = Create(ConnectedExample(), log, folder);
        var active = Open(session);
        Online(session);
        await LiveScenarios(session, active);
        active.Close();
        using var editors = Create(Example(), log, folder);
        var editorView = Open(editors);
        await Messages(editors, editorView);
        await CatalogChanges(editors, editorView);
        await Import(editors, editorView);
        await Profiles(editors, editorView);
        await Limits(editors, editorView);
        await CancelTransfer(editors);
        editorView.Close();
        await LargeList(log, folder);
        await DelayedSave(log, folder);
        await ResetConfirmation(log, folder);
        await HttpConfirmations(log, folder);
        await FavoriteAndGroups(log, folder);
        await MovedService(log, folder);
        await SlowHistory(log, folder);
        await TrafficBreakdown(log, folder);
        await PinWaves();
        await ApplyRoutes(log, folder);
    }
}
