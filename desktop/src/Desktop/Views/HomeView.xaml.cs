// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelativeProxy;

/// <summary>
/// Адаптивная карточка туннеля и статистика обзора.
/// </summary>
public partial class HomeView : UserControl
{
    /// <summary>
    /// Загрузить шаблоны и привязки представления.
    /// </summary>
    public HomeView() => InitializeComponent();

    /// <summary>
    /// Максимальная ширина текста до начала карты.
    /// </summary>
    public static readonly DependencyProperty CaptionWidthProperty =
        DependencyProperty.Register(nameof(CaptionWidth), typeof(double), typeof(HomeView), new PropertyMetadata(350d));

    /// <summary>
    /// Допустимая ширина статуса.
    /// </summary>
    public double CaptionWidth
    {
        get => (double)GetValue(CaptionWidthProperty);
        private set => SetValue(CaptionWidthProperty, value);
    }

    /// <summary>
    /// Оставить место для карты на узком окне.
    /// </summary>
    /// <param name="sender">Страница.</param>
    /// <param name="e">Размер рабочей области.</param>
    private void FitCaption(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            CaptionWidth = System.Math.Max(210, (e.NewSize.Width - 14) * .42 - 12);
    }

    /// <summary>
    /// Сохранить скругление справа без обрезки левого края карты.
    /// </summary>
    /// <param name="sender">Глобус.</param>
    /// <param name="e">Изменённые размеры.</param>
    private void ClipMap(object sender, SizeChangedEventArgs e) =>
        ((UIElement)sender).Clip = new System.Windows.Media.RectangleGeometry(new Rect(e.NewSize), 18, 18);

    /// <summary>
    /// Ограничить анимацию видимой областью страницы.
    /// </summary>
    /// <param name="sender">Прокручиваемая область.</param>
    /// <param name="e">Новое смещение.</param>
    private void ScrollMap(object sender, ScrollChangedEventArgs e)
        => Map.SetViewport(e.VerticalOffset < Map.ActualHeight);

    /// <summary>
    /// Подсветить направление при наведении.
    /// </summary>
    /// <param name="sender">Строка маршрута.</param>
    /// <param name="e">Событие ввода.</param>
    private void HoverRoute(object sender, MouseEventArgs e) => HighlightRoute(sender);

    /// <summary>
    /// Подсветить направление при обходе клавишей Tab.
    /// </summary>
    /// <param name="sender">Строка маршрута.</param>
    /// <param name="e">Событие получения фокуса.</param>
    private void FocusRoute(object sender, KeyboardFocusChangedEventArgs e) => HighlightRoute(sender);

    /// <summary>
    /// Связать строку с дугой на глобусе.
    /// </summary>
    /// <param name="sender">Строка маршрута.</param>
    private void HighlightRoute(object sender)
    {
        if (sender is RouteLine { DataContext: RouteRow { Output.Country: { } country } row })
            Map.Trace(country, row.Output.IsProxy);
    }
}
