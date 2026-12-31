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
/// Переходы между формами и диалогами, удержание фокуса и восстановление позиции при возврате.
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

        bool opening = Visibility != Visibility.Visible || !IsHitTestVisible;
        if (opening) origin = Keyboard.FocusedElement;
        Panel.DataContext = next;
        IsHitTestVisible = true;
        Visibility = Visibility.Visible;
        bool returning = offsets.TryGetValue(next, out var saved);
        if (next.IsDialog)
            Transitions.Enter(Panel, Slide, 0, 145, .55);
        else
            Transitions.Enter(Panel, Slide, opening ? 46 : returning ? -11 : 12,
                opening ? 230 : returning ? 140 : 160, opening ? .45 : .78);
        if (opening)
            Shade.BeginAnimation(OpacityProperty, Transitions.Enabled
                ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(165)) { FillBehavior = FillBehavior.Stop }
                : null);

        Dispatcher.InvokeAsync(() =>
        {
            if (Panel.DataContext != next || next.Closed) return;
            if (next.IsDialog)
                (next.ShowCancel ? Cancel : Confirm).Focus();
            else if (!Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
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
        if (!Transitions.Enabled || !IsVisible)
        {
            Finish();
            return;
        }
        var duration = TimeSpan.FromMilliseconds(130);
        double endOffset = Panel.DataContext is SheetViewModel { IsDialog: true } ? 0 : 28;
        var slide = new DoubleAnimation(Slide.X, endOffset, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        slide.Completed += (_, _) => Finish();
        Panel.BeginAnimation(OpacityProperty, new DoubleAnimation(Panel.Opacity, 0, duration) { FillBehavior = FillBehavior.Stop });
        Slide.BeginAnimation(TranslateTransform.XProperty, slide);
        Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(Shade.Opacity, 0, duration) { FillBehavior = FillBehavior.Stop });
    }
}
