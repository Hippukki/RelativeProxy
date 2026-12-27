// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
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
        Panel.DataContext = null;
        DataContextChanged += OnHostChanged;
    }

    /// <summary>
    /// Не запускать анимацию, если пользователь выключил эффекты в Windows.
    /// </summary>
    private static bool Animate => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    /// <summary>
    /// Подключить только текущий стек панелей.
    /// </summary>
    /// <param name="sender">Представление.</param>
    /// <param name="e">Старый и новый владельцы.</param>
    private void OnHostChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is SheetHost previous)
            PropertyChangedEventManager.RemoveHandler(previous, OnCurrentChanged, nameof(SheetHost.Current));
        if (e.NewValue is SheetHost host)
        {
            PropertyChangedEventManager.AddHandler(host, OnCurrentChanged, nameof(SheetHost.Current));
            Display(host.Current);
        }
    }

    /// <summary>
    /// Передать новое содержимое, сохраняя старое до окончания анимации закрытия.
    /// </summary>
    /// <param name="sender">Стек панелей.</param>
    /// <param name="e">Изменение текущей формы.</param>
    private void OnCurrentChanged(object sender, PropertyChangedEventArgs e) => Display(((SheetHost)sender).Current);

    /// <summary>
    /// Анимировать только визуальные свойства. Размер страницы под панелью остаётся прежним.
    /// </summary>
    /// <param name="next">Редактор для показа либо возврат к основной странице.</param>
    private void Display(SheetViewModel next)
    {
        if (Panel.DataContext is SheetViewModel old)
            offsets.GetOrCreateValue(old).Value = Scroll.VerticalOffset;
        if (next == null)
        {
            if (Visibility == Visibility.Visible) Dismiss();
            return;
        }

        bool opening = Visibility != Visibility.Visible;
        if (opening) origin = Keyboard.FocusedElement;
        Panel.DataContext = next;
        IsHitTestVisible = true;
        Visibility = Visibility.Visible;
        bool returning = offsets.TryGetValue(next, out var saved);
        if (Animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(opening ? next.Width : returning ? -24 : 38, 0,
                    TimeSpan.FromMilliseconds(opening ? 210 : 150)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(opening ? 0 : Shade.Opacity, 1,
                TimeSpan.FromMilliseconds(165)) { FillBehavior = FillBehavior.Stop });
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (Panel.DataContext != next || next.Closed) return;
            if (!Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                Panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            Scroll.ScrollToVerticalOffset(saved?.Value ?? 0);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Вернуть фокус и убрать форму. Быстрый повторный переход отменяет закрытие.
    /// </summary>
    private void Dismiss()
    {
        IsHitTestVisible = false;
        var target = origin;
        origin = null;
        Dispatcher.InvokeAsync(() =>
        {
            if (IsHitTestVisible) return;
            if (target is UIElement { IsVisible: true, IsEnabled: true }) Keyboard.Focus(target);
            else Window.GetWindow(this)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, DispatcherPriority.Loaded);

        void Finish()
        {
            if (IsHitTestVisible) return;
            Visibility = Visibility.Collapsed;
            Panel.DataContext = null;
        }
        if (!Animate || !IsVisible)
        {
            Finish();
            return;
        }
        var duration = TimeSpan.FromMilliseconds(155);
        var slide = new DoubleAnimation(Slide.X, Panel.ActualWidth, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        slide.Completed += (_, _) => Finish();
        Slide.BeginAnimation(TranslateTransform.XProperty, slide);
        Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(Shade.Opacity, 0, duration) { FillBehavior = FillBehavior.Stop });
    }
}
