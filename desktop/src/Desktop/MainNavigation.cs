// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RelativeProxy;

/// <summary>
/// Применяет параметры окна до измерения дочерних страниц. При SizeChanged они уже успевали
/// получить новую ширину окна со старой шириной меню и дважды сменить компоновку.
/// </summary>
internal sealed class WindowSurface : Border
{
    /// <summary>
    /// Согласовать масштаб и размеры колонок с доступной клиентской областью.
    /// </summary>
    internal Action<Size> Fit { get; set; }

    /// <summary>
    /// Согласовать ширину меню с окном перед измерением содержимого.
    /// </summary>
    /// <param name="constraint">Доступное место без рамки окна.</param>
    /// <returns>Размер оболочки с учётом полей.</returns>
    protected override Size MeasureOverride(Size constraint)
    {
        if (constraint.Width > 0 && constraint.Height > 0 &&
            double.IsFinite(constraint.Width) && double.IsFinite(constraint.Height))
            Fit?.Invoke(constraint);
        return base.MeasureOverride(constraint);
    }
}

/// <remarks>Ручное сворачивание и автоматическая подстройка меню главного окна.</remarks>
public partial class MainWindow
{
    /// <summary>
    /// Ширина колонки значков, подписей под значками и полного меню.
    /// </summary>
    private const double IconWidth = 68, LabelWidth = 116, FullWidth = 208;

    /// <summary>
    /// Ручное раскрытие в узком окне действует до возврата в обычный диапазон ширины.
    /// </summary>
    private bool showNarrowLabels;

    /// <summary>
    /// Ширина до вычета меню. Повторное измерение при анимации не прерывает переход.
    /// </summary>
    private double viewportWidth;

    /// <summary>
    /// Подстроить ширину меню и отступы одновременно с изменением окна.
    /// </summary>
    /// <param name="area">Доступное место до масштабирования рабочей области.</param>
    private void Fit(Size area)
    {
        double scale = Math.Min(1, Math.Min(area.Width / 664, area.Height / 560));
        if (scale != Viewport.LayoutTransform.Value.M11)
            Viewport.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
        double width = area.Width / scale;
        if (viewportWidth == width) return;
        viewportWidth = width;
        FitMenu(false);
        Shortcut.Visibility = width < 986 ? Visibility.Collapsed : Visibility.Visible;
        CheckText.Visibility = width < 790 ? Visibility.Collapsed : Visibility.Visible;

        // Делим целое число физических пикселей. При независимом округлении оба поля
        // могли вырасти на пиксель одновременно, сужая страницу при расширении окна.
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double extra = Math.Round(Math.Clamp((width - 720) * .4, 0, 28) * dpi);
        double left = Math.Round(14 * dpi) + Math.Floor(extra / 2);
        double right = Math.Ceiling(extra / 2);
        TitleBar.Margin = new Thickness(left / dpi, 0, 17, 0);
        ContentArea.Margin = new Thickness(left / dpi, 0, right / dpi, 0);
    }

    /// <summary>
    /// Учитывать цель предыдущего клика даже в середине перехода.
    /// </summary>
    /// <param name="sender">Кнопка с логотипом, названием и стрелкой.</param>
    /// <param name="e">Нажатие мышью или с клавиатуры.</param>
    private async void ToggleMenu(object sender, RoutedEventArgs e)
    {
        bool collapse = (double)Rail.GetAnimationBaseValue(WidthProperty) >= LabelWidth;
        showNarrowLabels = !collapse;
        try
        {
            var save = model.Local.SetMenuCollapsed(collapse);
            FitMenu(Transitions.Enabled);
            await save;
        }
        catch (DisplayError ex) { model.Warn(ex.Message); }
    }

    /// <summary>
    /// Изменять одну общую границу. DockPanel оставляет правую кромку страницы на месте
    /// и отдаёт ей ровно столько пространства, сколько освободило меню на этом кадре.
    /// </summary>
    /// <param name="animate">Плавно перемещать границу только по нажатию кнопки.</param>
    private void FitMenu(bool animate)
    {
        double automatic = Math.Clamp(viewportWidth - 760, IconWidth, FullWidth);
        if (automatic >= LabelWidth) showNarrowLabels = false;
        double target = model.Local.MenuCollapsed ? IconWidth : showNarrowLabels ? LabelWidth : automatic;
        double from = Rail.Width;
        double direction = ArrowDirection.ScaleX;
        bool icons = target < LabelWidth;
        string hint = icons ? "Развернуть меню" : "Свернуть меню";
        MenuToggle.ToolTip = hint;
        AutomationProperties.SetName(MenuToggle, hint);
        Rail.Width = target;
        double facing = icons ? -1 : 1;
        ArrowDirection.ScaleX = facing;

        bool moving = animate && from != target;
        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        // Отступ отсчитывается от правого края кнопки. В режиме значков он
        // оставляет стрелку строго по центру даже при промежуточной ширине окна.
        double inset = icons
            ? (target - Rail.BorderThickness.Right - MenuToggle.Margin.Left - MenuToggle.Margin.Right - MenuArrow.Width) / 2
            : 6;
        SlideMargin(MenuArrow, new Thickness(0, 0, inset, 0));
        SlideMargin(Navigation, target == FullWidth ? new Thickness(14, 0, 14, 12) : new Thickness(10, 0, 10, 12));
        if (!moving)
        {
            if (Rail.HasAnimatedProperties) Rail.BeginAnimation(WidthProperty, null);
            if (ArrowDirection.HasAnimatedProperties) ArrowDirection.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            SetLabels(target);
            return;
        }

        // Логотип и название неподвижны. Стрелка ограничивает видимую часть строки
        // при каждом измерении, в том числе при смене направления посреди перехода.
        bool full = target == FullWidth || MenuLayout == NavigationLayout.Expanded;
        SetLabels(full ? FullWidth : IconWidth);
        BrandViewport.Visibility = Visibility.Visible;
        var slide = Move(from, target);
        slide.Completed += (_, _) => SetLabels(target);
        Rail.BeginAnimation(WidthProperty, slide);
        ArrowDirection.BeginAnimation(ScaleTransform.ScaleXProperty, Move(direction, facing));

        DoubleAnimation Move(double start, double end) => new(start, end, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        void SlideMargin(FrameworkElement element, Thickness value)
        {
            var current = element.Margin;
            element.Margin = value;
            if (moving && current != value)
                element.BeginAnimation(MarginProperty, new ThicknessAnimation(current, value, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.Stop
                });
            else if (element.HasAnimatedProperties)
                element.BeginAnimation(MarginProperty, null);
        }
    }

    /// <summary>
    /// Вернуть кнопкам обычную компоновку для выбранной ширины.
    /// </summary>
    /// <param name="width">Ширина меню в логических пикселях.</param>
    private void SetLabels(double width)
    {
        MenuLayout = width switch
        {
            < LabelWidth => NavigationLayout.Icons,
            < FullWidth => NavigationLayout.Stacked,
            _ => NavigationLayout.Expanded
        };
        bool expanded = MenuLayout == NavigationLayout.Expanded;
        // Полностью убираем изображение из компоновки. Одной обрезки недостаточно
        // из-за округления границ до пикселей при дробном масштабе экрана.
        BrandViewport.Visibility = MenuLayout == NavigationLayout.Icons ? Visibility.Collapsed : Visibility.Visible;
        GuardIcon.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Brand.Visibility = GuardDetail.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
    }
}
