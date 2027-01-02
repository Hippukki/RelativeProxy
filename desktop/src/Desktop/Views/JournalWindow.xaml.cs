// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Отдельное окно позволяет наблюдать за событиями во время работы с главным окном.
/// </summary>
public partial class JournalWindow : Window
{
    /// <summary>
    /// Обновление выполняется только во время просмотра журнала.
    /// </summary>
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(800) };

    /// <summary>
    /// Создать представление над действующим журналом без второго файлового писателя.
    /// </summary>
    /// <param name="model">События и команды просмотра.</param>
    internal JournalWindow(JournalViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        WheelScroll.Attach(this);
        timer.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) model.Refresh(); };
        _ = new WindowSizing(this);
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>
    /// Восстановить окно и показать событие, связанное с текущим состоянием.
    /// </summary>
    /// <param name="issue">Пояснение с обзора при переходе из ошибки.</param>
    internal void Present(string issue)
    {
        var model = (JournalViewModel)DataContext;
        if (issue != null) model.ShowIssue(issue);
        else model.Issue = null;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        if (ShowActivated) Activate();
        if (issue != null && model.Selected != null) Rows.ScrollIntoView(model.Selected);
    }

    /// <summary>
    /// Начать чтение новой записи с первой строки даже после прокрутки длинного события.
    /// </summary>
    /// <param name="sender">Список последних событий.</param>
    /// <param name="e">Изменение выделения.</param>
    private void ShowDetails(object sender, SelectionChangedEventArgs e)
    {
        Details.ScrollToTop();
        Record.ScrollToHome();
    }

    /// <summary>
    /// Закрыть только журнал по Esc или кнопке в заголовке.
    /// </summary>
    /// <param name="sender">Окно.</param>
    /// <param name="e">Команда закрытия.</param>
    private void CloseJournal(object sender, ExecutedRoutedEventArgs e) => Close();
}
