// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Переходы между боковыми формами, удержание фокуса и восстановление позиции при возврате.
/// </summary>
public partial class SheetOverlay : UserControl
{
    /// <summary>
    /// Смещение прокрутки принадлежит конкретному черновику.
    /// </summary>
    private readonly ConditionalWeakTable<SheetViewModel, StrongBox<double>> offsets = new();

    /// <summary>
    /// Элемент, открывший первый уровень.
    /// </summary>
    private IInputElement origin;

    /// <summary>
    /// Привязка обработчика к смене содержимого.
    /// </summary>
    public SheetOverlay()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        Panel.DataContextChanged += OnSheetChanged;
    }

    /// <summary>
    /// Анимировать только визуальные свойства. Размер страницы под панелью остаётся прежним.
    /// </summary>
    /// <param name="sender">Контейнер.</param>
    /// <param name="e">Предыдущий и новый редакторы.</param>
    private void OnSheetChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is SheetViewModel old)
            offsets.GetOrCreateValue(old).Value = Scroll.VerticalOffset;
        if (e.NewValue is not SheetViewModel next)
        {
            Visibility = Visibility.Collapsed;
            Keyboard.Focus(origin);
            origin = null;
            return;
        }

        bool opening = Visibility != Visibility.Visible;
        if (opening) origin = Keyboard.FocusedElement;
        Visibility = Visibility.Visible;
        bool returning = offsets.TryGetValue(next, out var saved);
        if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Slide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                new DoubleAnimation(opening ? next.Width : returning ? -24 : 38, 0,
                    TimeSpan.FromMilliseconds(opening ? 210 : 150)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            if (opening)
                Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(165)));
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (Panel.DataContext != next) return;
            if (!Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                Panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            Scroll.ScrollToVerticalOffset(saved?.Value ?? 0);
        }, DispatcherPriority.Loaded);
    }
}
