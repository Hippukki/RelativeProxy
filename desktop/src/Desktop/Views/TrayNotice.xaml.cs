// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Предупреждение скрытого клиента, которое не перехватывает ввод при появлении.
/// </summary>
public partial class TrayNotice : Window
{
    /// <summary>
    /// Возврат к основному окну по нажатию.
    /// </summary>
    private readonly Action restore;

    /// <summary>
    /// Закрывать через девять секунд, даже если пользователь не открыл предупреждение.
    /// </summary>
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(9) };

    /// <summary>
    /// Показать безопасное сообщение сетевого процесса.
    /// </summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="text">Публичное описание.</param>
    /// <param name="open">Вернуть клиент из трея.</param>
    internal TrayNotice(string title, string text, Action open)
    {
        InitializeComponent();
        Heading.Text = title;
        Detail.Text = text;
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetHelpText(this, text);
        restore = open;
        timer.Tick += (_, _) => Close();
        Closed += (_, _) => timer.Stop();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 16;
            Top = area.Bottom - ActualHeight - 16;
            timer.Start();
        };
    }

    /// <summary>
    /// Убрать предупреждение.
    /// </summary>
    /// <param name="sender">Кнопка.</param>
    /// <param name="e">Событие ввода.</param>
    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Вернуть окно клиента.
    /// </summary>
    /// <param name="sender">Карточка.</param>
    /// <param name="e">Событие ввода.</param>
    private void Open(object sender, RoutedEventArgs e)
    {
        Close();
        restore();
    }
}
