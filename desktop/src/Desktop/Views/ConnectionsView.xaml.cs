// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelativeProxy;

/// <summary>
/// Список с виртуализацией, клавиатурным управлением и адаптивной карточкой.
/// </summary>
public partial class ConnectionsView : UserControl
{
    /// <summary>
    /// Загрузить шаблоны и привязки представления.
    /// </summary>
    public ConnectionsView() => InitializeComponent();

    /// <summary>
    /// На узком экране перенести действия под список, оставляя строки доступными.
    /// </summary>
    /// <param name="constraint">Ширина и высота страницы до измерения списка.</param>
    /// <returns>Размер списка и карточки при выбранном расположении.</returns>
    protected override Size MeasureOverride(Size constraint)
    {
        bool narrow = constraint.Width < 727;
        if (narrow != (Grid.GetRow(DetailPanel) == 1))
            PlaceDetails(narrow);
        return base.MeasureOverride(constraint);
    }

    /// <summary>
    /// Переместить карточку при пересечении порога ширины.
    /// </summary>
    /// <param name="narrow">Разместить действия под списком.</param>
    private void PlaceDetails(bool narrow)
    {
        DetailColumn.Width = narrow ? new GridLength(0) : new GridLength(.66, GridUnitType.Star);
        Grid.SetColumn(DetailPanel, narrow ? 0 : 1);
        Grid.SetRow(DetailPanel, narrow ? 1 : 0);
        DetailPanel.Margin = new Thickness(narrow ? 0 : 22, 14, 0, 0);
        DetailPanel.MaxHeight = narrow ? 235 : double.PositiveInfinity;
        SelectionCard.Padding = new Thickness(narrow ? 11 : 17);
        Facts.Visibility = AssignRoute.Visibility = EditButton.Visibility = DetailActions.Visibility =
            narrow ? Visibility.Collapsed : Visibility.Visible;
        CompactEdit.Visibility = CompactActions.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Выделить без смены активного сервера. Двойной щелчок открывает источник.
    /// </summary>
    /// <param name="sender">Строка.</param>
    /// <param name="e">Данные щелчка.</param>
    private void ChooseRow(object sender, MouseButtonEventArgs e)
    {
        Servers.SelectedItem = ((FrameworkElement)sender).DataContext;
        if (e.ClickCount == 2) ((ConnectionsViewModel)DataContext).EditCommand.Execute(null);
    }

    /// <summary>
    /// Контекстные действия всегда относятся к строке под указателем.
    /// </summary>
    /// <param name="sender">Строка.</param>
    /// <param name="e">Кнопка мыши.</param>
    private void RowMenu(object sender, MouseButtonEventArgs e)
    {
        Servers.SelectedItem = ((FrameworkElement)sender).DataContext;
        ((ConnectionsViewModel)DataContext).MoreCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// Сохранить пробел для звезды и Enter для редактора.
    /// </summary>
    /// <param name="sender">Список.</param>
    /// <param name="e">Клавиша.</param>
    private void ListKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is Button) return;
        var model = (ConnectionsViewModel)DataContext;
        switch (e.Key)
        {
            case Key.Space: model.StarCommand.Execute(null); break;
            case Key.Enter: model.EditCommand.Execute(null); break;
            case Key.Apps: model.MoreCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }
}
