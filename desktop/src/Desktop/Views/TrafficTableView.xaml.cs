// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Единая сетка для заголовков и строк. Ширина столбцов не зависит от текста текущей страницы.
/// </summary>
internal sealed class TrafficColumns : Grid
{
    /// <summary>
    /// Сохранить место для чисел при сужении окна.
    /// </summary>
    public TrafficColumns()
    {
        void Add(double weight, double minimum) => ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star), MinWidth = minimum });
        Add(29, 122);
        Add(25, 100);
        Add(13, 94);
        Add(16, 95);
        Add(17, 103);
    }
}

/// <summary>
/// Поиск, сортируемые заголовки и навигация внутри расшифровки трафика.
/// </summary>
public partial class TrafficTableView : UserControl
{
    /// <summary>
    /// Переключатель коротких подписей для шаблонов заголовков.
    /// </summary>
    public static readonly DependencyProperty CompactProperty =
        DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(TrafficTableView));

    /// <summary>
    /// Использовать короткие заголовки на узкой странице.
    /// </summary>
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        private set => SetValue(CompactProperty, value);
    }

    /// <summary>
    /// Выбирать подписи по ширине самой таблицы независимо от размера бокового меню.
    /// </summary>
    public TrafficTableView() => InitializeComponent();

    /// <summary>
    /// Выбрать длину заголовков перед измерением строк.
    /// </summary>
    /// <param name="constraint">Доступная область таблицы.</param>
    /// <returns>Размер таблицы с подходящими заголовками.</returns>
    protected override Size MeasureOverride(Size constraint)
    {
        Compact = constraint.Width < 680;
        return base.MeasureOverride(constraint);
    }

    /// <summary>
    /// Нажатие на лупу или подсказку тоже активирует ввод.
    /// </summary>
    /// <param name="sender">Область поиска.</param>
    /// <param name="e">Нажатие мышью.</param>
    private void FocusSearch(object sender, MouseButtonEventArgs e) => TrafficSearch.Focus();

    /// <summary>
    /// Показать новые строки с начала, если заголовки уже прокручены за край окна.
    /// </summary>
    /// <param name="sender">Кнопка с номером целевой страницы.</param>
    /// <param name="e">Нажатие.</param>
    private void TurnPage(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: int number } button || DataContext is not TrafficViewModel page)
            return;
        bool keyboard = button.IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        page.Table.GoToPage(number);
        TrafficSearch.BringIntoView();
        if (keyboard)
            Dispatcher.InvokeAsync(FocusPage, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// При навигации с клавиатуры вернуть фокус на выбранный номер после замены кнопок.
    /// </summary>
    private void FocusPage()
    {
        foreach (TrafficPage link in PageLinks.Items)
            if (link.Current && PageLinks.ItemContainerGenerator.ContainerFromItem(link) is UIElement item)
                item.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>
    /// Снять фильтр и оставить фокус в поиске.
    /// </summary>
    /// <param name="sender">Кнопка очистки.</param>
    /// <param name="e">Нажатие.</param>
    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        TrafficSearch.Clear();
        TrafficSearch.Focus();
    }

    /// <summary>
    /// Снять активный фильтр клавишей Esc внутри таблицы.
    /// </summary>
    /// <param name="sender">Таблица.</param>
    /// <param name="e">Клавиша.</param>
    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || TrafficSearch.Text.Length == 0)
            return;
        ClearSearch(sender, e);
        e.Handled = true;
    }
}
