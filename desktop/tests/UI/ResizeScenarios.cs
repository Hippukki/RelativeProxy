// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RelativeProxy;

/// <remarks>Геометрия меню и страниц во время изменения ширины окна.</remarks>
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
        }
        model.Navigate(DesktopPage.Home);
        view.Width = 1000;
        await Layout(view);
        await MenuFrames(view);
        view.Width = original;
        await Layout(view);
        Console.WriteLine($"WPF horizontal resize and menu transitions completed in {clock.Elapsed.TotalSeconds:F2} s.");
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
