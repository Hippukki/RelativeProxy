// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RelativeProxy;

/// <summary>
/// Прокрутка колёсиком в пикселях. В окне движется только один список, вложенный список отдаёт край родителю.
/// </summary>
internal sealed class WheelScroll
{
    /// <summary>
    /// Текущая область прокрутки, пока она видима и получает события.
    /// </summary>
    private ScrollViewer viewer;

    /// <summary>
    /// Позиции начала и конца текущего движения.
    /// </summary>
    private double start, target;

    /// <summary>
    /// Время последнего поворота колеса. Длительность не зависит от частоты монитора.
    /// </summary>
    private long started;

    /// <summary>
    /// Длительность доводки. Для точных дельт достаточно объединения событий до следующего кадра.
    /// </summary>
    private double duration;

    /// <summary>
    /// Передавать управление клавиатуре и полосе прокрутки без остаточного движения.
    /// </summary>
    /// <param name="window">Окно со списками.</param>
    internal static void Attach(Window window)
    {
        var scroll = new WheelScroll();
        window.PreviewMouseWheel += scroll.Turn;
        window.PreviewMouseDown += (_, _) => scroll.Stop();
        window.PreviewKeyDown += (_, _) => scroll.Stop();
        window.IsVisibleChanged += (_, _) => scroll.Stop();
        window.Closed += (_, _) => scroll.Stop();
    }

    /// <summary>
    /// Суммировать повороты в одну цель и сразу реагировать на изменение направления.
    /// </summary>
    /// <param name="sender">Владелец ввода.</param>
    /// <param name="e">Событие мыши или точной сенсорной панели.</param>
    private void Turn(object sender, MouseWheelEventArgs e)
    {
        int lines = SystemParameters.WheelScrollLines;
        if (e.Delta == 0 || lines <= 0 || Keyboard.Modifiers != ModifierKeys.None || !Transitions.Enabled)
        {
            Stop();
            return;
        }

        double distance = -e.Delta / 120d * lines * 18;
        for (var node = e.OriginalSource as DependencyObject; node != null; node = Parent(node))
        {
            if (node is ComboBox or ScrollBar) return;
            if (node is not ScrollViewer scroll || scroll.ScrollableHeight <= 0 || !scroll.IsEnabled) continue;
            if (scroll.TemplatedParent is TextBoxBase or PasswordBox) return;
            if (scroll.CanContentScroll && (scroll.TemplatedParent is not ItemsControl list ||
                VirtualizingPanel.GetScrollUnit(list) != ScrollUnit.Pixel)) return;

            var current = scroll.VerticalOffset;
            bool extend = viewer == scroll && Math.Sign(target - current) == Math.Sign(distance);
            double next = Math.Clamp((extend ? target : current) + distance, 0, scroll.ScrollableHeight);
            if (next == current)
            {
                if (viewer == scroll) Stop();
                continue;
            }
            if (viewer == null) CompositionTarget.Rendering += Render;
            viewer = scroll;
            start = current;
            target = next;
            duration = Math.Abs(e.Delta) < 120 ? 0 : 135;
            started = Stopwatch.GetTimestamp();
            e.Handled = true;
            return;
        }
    }

    /// <summary>
    /// Перейти от текста или графики к контейнеру прокрутки.
    /// </summary>
    /// <param name="node">Текущий элемент.</param>
    /// <returns>Родитель в дереве WPF.</returns>
    private static DependencyObject Parent(DependencyObject node) => node is Visual
        ? VisualTreeHelper.GetParent(node) : (node as FrameworkContentElement)?.Parent;

    /// <summary>
    /// Запрашивать максимум одно новое смещение за кадр без принудительного пересчёта разметки.
    /// </summary>
    /// <param name="sender">Источник кадров.</param>
    /// <param name="e">Текущий такт отрисовки.</param>
    private void Render(object sender, EventArgs e)
    {
        if (viewer is not { IsVisible: true, IsEnabled: true })
        {
            Stop();
            return;
        }
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        double remaining = duration > elapsed ? 1 - elapsed / duration : 0;
        double offset = target + (start - target) * remaining * remaining * remaining;
        viewer.ScrollToVerticalOffset(Math.Clamp(offset, 0, viewer.ScrollableHeight));
        if (remaining == 0) Stop();
    }

    /// <summary>
    /// Отключить покадровую работу сразу по завершении движения.
    /// </summary>
    private void Stop()
    {
        if (viewer == null) return;
        CompositionTarget.Rendering -= Render;
        viewer = null;
    }
}
