// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace RelativeProxy;

/// <remarks>Геометрия рамки, меню и страниц во время изменения размеров окна.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Дождаться конечной ширины независимо от частоты кадров и системного режима анимации.
    /// </summary>
    /// <param name="view">Окно с открытой страницей.</param>
    /// <param name="width">Ожидаемая ширина меню в логических пикселях.</param>
    /// <returns>Завершение компоновки после нажатия кнопки.</returns>
    private static async Task WaitForMenu(MainWindow view, double width)
    {
        var layout = width switch
        {
            < 116 => NavigationLayout.Icons,
            < 208 => NavigationLayout.Stacked,
            _ => NavigationLayout.Expanded
        };
        bool Ready() => view.MenuLayout == layout && Math.Abs(view.Rail.Width - width) < .001 &&
            Math.Abs(view.Rail.ActualWidth - width) < 1;
        var clock = Stopwatch.StartNew();
        while (!Ready() && clock.ElapsedMilliseconds < 5000)
            await Task.Delay(20);
        await Layout(view);
        Require(Ready(), $"Expected {layout} at {width}, got {view.MenuLayout} at {view.Rail.ActualWidth}");
    }

    /// <summary>
    /// Проверить растягивание и сжатие каждой страницы, включая переходы через пороги адаптивного меню.
    /// </summary>
    /// <param name="model">Подключённый клиент с тестовыми данными.</param>
    /// <param name="view">Окно с автоматической шириной меню.</param>
    /// <returns>Возврат к обзору при исходной ширине окна.</returns>
    private static async Task ResizeHorizontally(MainViewModel model, MainWindow view)
    {
        var clock = Stopwatch.StartNew();
        double original = view.Width;
        int[] widths = [664, 719, 720, 721, 722, 723, 724, 725, 726, 789, 790, 791, 827, 828, 840, 855, 875, 876, 877,
            945, 967, 968, 969, 976, 977, 978, 985, 986, 987, 1000];
        foreach (var target in Enum.GetValues<DesktopPage>())
        {
            model.Navigate(target);
            view.Width = widths[0];
            await Layout(view);
            var page = model.Page;
            var screen = Find<UserControl>(view.ContentArea).First();
            var map = (screen as HomeView)?.Map;
            var frame = map?.Frame;
            var measurements = new List<double>();
            var globeWidths = new List<double>();
            double? stableWidth = null;
            void Measure(object sender, SizeChangedEventArgs args) =>
                (sender == map ? globeWidths : measurements).Add(args.NewSize.Width);
            static bool Within(List<double> values, double start, double end) =>
                values.All(value => value >= Math.Min(start, end) - 1 && value <= Math.Max(start, end) + 1);
            view.ContentArea.SizeChanged += Measure;
            if (map != null) map.SizeChanged += Measure;
            try
            {
                foreach (int width in widths.Skip(1).Concat(widths.Reverse().Skip(1)).Concat([855, 945, 855]))
                {
                    double before = view.ContentArea.ActualWidth;
                    double window = view.Shell.ActualWidth;
                    double mapWidth = map?.ActualWidth ?? 0;
                    measurements.Clear();
                    globeWidths.Clear();
                    view.Width = width;
                    await Layout(view);
                    double after = view.ContentArea.ActualWidth;
                    double delta = view.Shell.ActualWidth - window;
                    string step = $"{target}, {window} → {width}";
                    Require(model.Page == page && view.ContentArea.IsAncestorOf(screen) && screen.DataContext == page,
                        $"Resize recreated the page at {step}");
                    Require((after - before) * Math.Sign(delta) >= -.01 && Math.Abs(after - before) <= Math.Abs(delta) + 1,
                        $"Page width jumped from {before} to {after} at {step}");
                    // Два конечных размера могут совпасть, даже если за один проход страница расширилась и сжалась.
                    Require(Within(measurements, before, after),
                        $"Intermediate page widths at {step}: {before} → {string.Join(", ", measurements)} → {after}");
                    if (width is >= 828 and <= 968)
                    {
                        stableWidth ??= after;
                        Require(Math.Abs(after - stableWidth.Value) <= 1, $"Menu should absorb the width change at {step}");
                    }
                    if (map != null)
                        Require(screen.IsAncestorOf(map) && frame != null && map.Frame == frame &&
                            Within(globeWidths, mapWidth, map.ActualWidth) &&
                            Math.Abs(map.ActualWidth - mapWidth) <= Math.Abs(after - before) + 1,
                            $"Globe jumped or lost its projection at {step}");
                }
            }
            finally
            {
                view.ContentArea.SizeChanged -= Measure;
                if (map != null) map.SizeChanged -= Measure;
            }
            await DragSides(view, target);
        }
        model.Navigate(DesktopPage.Home);
        view.Width = 1000;
        await Layout(view);
        await MenuFrames(view);
        view.Width = original;
        await Layout(view);
        Console.WriteLine($"WPF resize and menu transitions completed in {clock.Elapsed.TotalSeconds:F2} s.");
    }

    /// <summary>
    /// Отправить тестовому окну сообщение о перетаскивании рамки.
    /// </summary>
    /// <param name="hwnd">Скрытое окно клиента.</param>
    /// <param name="message">Код сообщения.</param>
    /// <param name="edge">Сторона изменения размера.</param>
    /// <param name="bounds">Буфер соответствующей структуры Win32 или отсутствие параметра.</param>
    /// <returns>Ответ оконной процедуры.</returns>
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr edge, [In, Out] int[] bounds);

    /// <summary>
    /// Переместить границу тестового окна за один вызов вместе с изменением размера.
    /// </summary>
    /// <param name="hwnd">Скрытое окно клиента.</param>
    /// <param name="after">Предшествующее окно.</param>
    /// <param name="x">Левая граница.</param>
    /// <param name="y">Верхняя граница.</param>
    /// <param name="width">Ширина в пикселях.</param>
    /// <param name="height">Высота в пикселях.</param>
    /// <param name="flags">Ограничения перемещения.</param>
    /// <returns>Успех операции.</returns>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);

    /// <summary>
    /// Проверить ответ оконной процедуры во время перетаскивания и возврат управления WindowChrome.
    /// </summary>
    /// <param name="window">Главное окно или журнал с загруженной рамкой.</param>
    private static void CheckResizeMessages(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        // NCCALCSIZE_PARAMS содержит три RECT и указатель на WINDOWPOS. Тесты WPF запускаются на x64.
        int[] position = [0, 0, 0, 0, 10, 20, 800, 600, 0x14, 0];
        MemoryMarshal.Write(MemoryMarshal.AsBytes(position.AsSpan()), in hwnd);
        var pinned = GCHandle.Alloc(position, GCHandleType.Pinned);
        try
        {
            IntPtr Calculate()
            {
                int[] bounds = [10, 20, 810, 620, 10, 20, 820, 630, 10, 20, 820, 630, 0, 0];
                var pointer = pinned.AddrOfPinnedObject();
                MemoryMarshal.Write(MemoryMarshal.AsBytes(bounds.AsSpan(12)), in pointer);
                return SendMessage(hwnd, 0x0083, new IntPtr(1), bounds);
            }
            var idle = Calculate();
            for (int side = 1; side <= 8; side++)
            {
                SendMessage(hwnd, 0x0214, new IntPtr(side), [10, 20, 810, 620]);
                var flags = Calculate();
                SendMessage(hwnd, 0x0232, IntPtr.Zero, null);
                Require(flags == new IntPtr(0x0030) && flags != idle && Calculate() == idle,
                    $"{window.Title}, side {side}: expected top-left alignment during drag only, got {flags}");
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// Проверить рамку на всех сторонах и углах, пока меню полностью раскрыто.
    /// </summary>
    /// <param name="view">Окно с тестовым сеансом.</param>
    /// <param name="target">Текущий раздел.</param>
    /// <returns>Возврат к исходным границам после каждого прохода.</returns>
    private static async Task DragSides(MainWindow view, DesktopPage target)
    {
        view.Width = 1140;
        await Layout(view);
        var hwnd = new WindowInteropHelper(view).Handle;
        var start = view.Shell.PointToScreen(default);
        var end = view.Shell.PointToScreen(new Point(view.Shell.ActualWidth, view.Shell.ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(view);
        // Виртуальный дисплей может ограничить начальный размер. Изменяем фактические границы
        // в физических пикселях и оставляем место под минимальную высоту окна.
        int step = (int)Math.Round(91 * dpi.DpiScaleX);
        int vertical = Math.Max(0, (int)Math.Floor(end.Y - start.Y - view.MinHeight * dpi.DpiScaleY));
        double ButtonX() => view.Maximize.PointToScreen(default).X;
        double button = ButtonX();
        for (int side = 1; side <= 8; side++)
        {
            SendMessage(hwnd, 0x0231, IntPtr.Zero, null); // WM_ENTERSIZEMOVE
            try
            {
                foreach (int delta in new[] { 13, 14, step / 2, step - 1, step, step + 1, step, step - 1, 14, 0 })
                {
                    int dy = Math.Min(vertical, delta);
                    int left = (int)start.X + (side is 1 or 4 or 7 ? delta : 0);
                    int right = (int)end.X - (side is 2 or 5 or 8 ? delta : 0);
                    int top = (int)start.Y + (side is 3 or 4 or 5 ? dy : 0);
                    int bottom = (int)end.Y - (side is 6 or 7 or 8 ? dy : 0);
                    SendMessage(hwnd, 0x0214, new IntPtr(side), [left, top, right, bottom]);
                    Require(SetWindowPos(hwnd, IntPtr.Zero, left, top, right - left, bottom - top, 0x0004 | 0x0010),
                        $"SetWindowPos for side {side}");
                    await Layout(view);
                    var menu = view.Rail.PointToScreen(default);
                    var page = view.PageFrame;
                    var corner = page.PointToScreen(new Point(page.ActualWidth, page.ActualHeight));
                    Require(Math.Abs(menu.X - left) <= 1 && Math.Abs(menu.Y - top) <= 1 &&
                        Math.Abs(corner.X - right) <= 1 && Math.Abs(corner.Y - bottom) <= 1 &&
                        Math.Abs(ButtonX() - button - (right - end.X)) <= 1,
                        $"Window edges on {target}, side {side}: expected {left},{top}…{right},{bottom}, got {menu}…{corner}, " +
                        $"button at {ButtonX()} instead of {button + right - end.X}");
                }
            }
            finally
            {
                SendMessage(hwnd, 0x0232, IntPtr.Zero, null);
            }
        }
    }

    /// <summary>
    /// Проверить стык меню со страницей и неподвижность правого края при каждой компоновке и отрисовке.
    /// </summary>
    /// <param name="view">Окно с обзором и раскрытым меню.</param>
    /// <returns>Завершение обычного и прерванного переходов.</returns>
    private static async Task MenuFrames(MainWindow view)
    {
        var home = Find<HomeView>(view.ContentArea).Single();
        var map = home.Map;
        var frame = map.Frame;
        double RightGap() => home.ActualWidth - map.TranslatePoint(new Point(map.ActualWidth, 0), home).X;
        double gap = RightGap();
        double maxError = 0;
        void Observe(object sender, EventArgs args)
        {
            if (!view.Shell.IsArrangeValid || !map.IsArrangeValid) return;
            double left = view.PageFrame.TranslatePoint(default, view.Shell).X;
            double right = view.PageFrame.TranslatePoint(new Point(view.PageFrame.ActualWidth, 0), view.Shell).X;
            maxError = Math.Max(maxError, Math.Abs(left - view.Rail.ActualWidth));
            maxError = Math.Max(maxError, Math.Abs(right - view.Shell.ActualWidth));
            maxError = Math.Max(maxError, Math.Abs(RightGap() - gap));
        }
        view.Shell.LayoutUpdated += Observe;
        CompositionTarget.Rendering += Observe;
        try
        {
            await Click(view, "Свернуть меню");
            await WaitForMenu(view, 68);
            await Click(view, "Развернуть меню");
            await WaitForMenu(view, 208);
            // Обратное нажатие до очередного кадра должно отменить цель первого нажатия.
            view.MenuToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.MenuToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForMenu(view, 208);
        }
        finally
        {
            view.Shell.LayoutUpdated -= Observe;
            CompositionTarget.Rendering -= Observe;
        }
        Require(maxError <= 1, $"Menu, page or globe moved out of alignment by {maxError} DIP");
        Require(view.ContentArea.IsAncestorOf(home) && home.Map == map && map.Frame == frame &&
            view.DataContext is MainViewModel model && !model.Local.MenuCollapsed,
            "Menu toggles keep the overview, map and projection");
    }
}
