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
    /// Измерить подпись сразу с той шириной, которую оставляет карта.
    /// </summary>
    /// <param name="constraint">Доступное место на странице.</param>
    /// <returns>Размер обзора вместе с карточкой туннеля.</returns>
    protected override Size MeasureOverride(Size constraint)
    {
        StatusPanel.MaxWidth = System.Math.Max(210, (constraint.Width - 14) * .42 - 12);
        return base.MeasureOverride(constraint);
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
