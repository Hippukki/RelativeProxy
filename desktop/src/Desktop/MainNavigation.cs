// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RelativeProxy;

/// <remarks>Ручное сворачивание и автоматическая подстройка меню главного окна.</remarks>
public partial class MainWindow
{
    /// <summary>
    /// После ручного раскрытия в узком окне оставляем подписи до возврата в обычный диапазон ширины.
    /// </summary>
    private bool showNarrowLabels;

    /// <summary>
    /// Страница, стрелка и граница названия сдвигаются вместе.
    /// </summary>
    private readonly TranslateTransform menuEdge = new();

    /// <summary>
    /// Встречный сдвиг удерживает название и системные кнопки на месте.
    /// </summary>
    private readonly TranslateTransform menuCounterShift = new();

    /// <summary>
    /// Логотип на узкой панели смещается к левому краю, освобождая место для стрелки.
    /// </summary>
    private readonly TranslateTransform logoShift = new();

    /// <summary>
    /// Запомнить только явное сворачивание. Размер окна сам по себе не меняет предпочтение.
    /// </summary>
    /// <param name="sender">Кнопка рядом с логотипом.</param>
    /// <param name="e">Нажатие мышью или с клавиатуры.</param>
    private async void ToggleMenu(object sender, RoutedEventArgs e)
    {
        bool collapse = MenuLayout != NavigationLayout.Icons;
        showNarrowLabels = !collapse;
        try
        {
            var save = model.Local.SetMenuCollapsed(collapse);
            FitMenu(Viewport.ActualWidth, Transitions.Enabled);
            await save;
        }
        catch (DisplayError ex) { model.Warn(ex.Message); }
    }

    /// <summary>
    /// Оставить исходные пороги автоматического режима. Для ручного раскрытия на минимальной ширине
    /// достаточно промежуточного режима с подписями под значками.
    /// </summary>
    /// <param name="width">Ширина окна в логических пикселях до масштабирования рабочей области.</param>
    /// <param name="animate">Плавно перемещать границу только по нажатию кнопки.</param>
    private void FitMenu(double width, bool animate = false)
    {
        const double pageWithMargins = 760;
        const double labelsWidth = 116;
        double automatic = Math.Clamp(width - pageWithMargins, 68, 208);
        if (automatic >= labelsWidth) showNarrowLabels = false;
        double edge = Rail.Width + menuEdge.X;
        double logo = BrandRow.Margin.Left + logoShift.X;
        double direction = ArrowDirection.ScaleX;

        Rail.Width = model.Local.MenuCollapsed ? 68 : showNarrowLabels ? labelsWidth : automatic;
        MenuLayout = Rail.Width switch
        {
            < labelsWidth => NavigationLayout.Icons,
            < 208 => NavigationLayout.Stacked,
            _ => NavigationLayout.Expanded
        };
        bool expanded = MenuLayout == NavigationLayout.Expanded;
        Navigation.Margin = expanded ? new Thickness(14, 0, 14, 12) : new Thickness(10, 0, 10, 12);
        GuardRow.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        BrandClip.Visibility = GuardDetail.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        // Логотип 32, кнопка 28, правое поле 2 и граница 1 помещаются даже при ширине меню 68.
        BrandRow.Margin = new Thickness(Math.Min(21, Rail.Width - 63), 0, 2, 0);
        bool icons = MenuLayout == NavigationLayout.Icons;
        string hint = icons ? "Развернуть меню" : "Свернуть меню";
        MenuToggle.ToolTip = hint;
        AutomationProperties.SetName(MenuToggle, hint);

        // Итоговая ширина страницы задаётся один раз. При повторном нажатии продолжаем с текущего кадра.
        double shift = edge - Rail.Width;
        Move(menuEdge, TranslateTransform.XProperty, shift, 0);
        Move(menuCounterShift, TranslateTransform.XProperty, -shift, 0);
        Move(logoShift, TranslateTransform.XProperty, logo - BrandRow.Margin.Left, 0);
        Move(ArrowDirection, ScaleTransform.ScaleXProperty, direction, icons ? -1 : 1);

        void Move(Transform target, DependencyProperty property, double from, double to)
        {
            target.SetValue(property, to);
            if (animate && from != to)
                target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
            else if (target.HasAnimatedProperties)
                target.BeginAnimation(property, null);
        }
    }
}
