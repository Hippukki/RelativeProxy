// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Пароль и ссылка подписки остаются маскированными, в том числе при возврате из вложенной формы.
/// </summary>
public partial class SecretInput : UserControl
{
    /// <summary>
    /// Создать поле без привязки секрета к обычному текстовому контролу.
    /// </summary>
    public SecretInput()
    {
        InitializeComponent();
        Unloaded += (_, _) => Mask();
        Plain.TextChanged += (_, _) =>
        {
            if (Plain.IsVisible) Input.Password = Plain.Text;
        };
    }

    /// <summary>
    /// Окно для автоматического скрытия при потере фокуса.
    /// </summary>
    private Window owner;

    /// <summary>
    /// По явной команде открыть пароль до ухода из приложения или формы.
    /// </summary>
    /// <param name="sender">Кнопка раскрытия.</param>
    /// <param name="e">Событие нажатия.</param>
    private void Reveal(object sender, RoutedEventArgs e)
    {
        if (DataContext is not TextField { CanReveal: true }) return;
        if (Plain.IsVisible) { Mask(); return; }
        owner = Window.GetWindow(this);
        owner.Deactivated += Deactivated;
        Plain.Text = Input.Password;
        Input.Visibility = Visibility.Collapsed;
        Plain.Visibility = Visibility.Visible;
        Plain.Focus();
        Plain.CaretIndex = Plain.Text.Length;
    }

    /// <summary>
    /// Закрыть открытый ввод при переключении приложения.
    /// </summary>
    /// <param name="sender">Окно.</param>
    /// <param name="e">Событие деактивации.</param>
    private void Deactivated(object sender, System.EventArgs e) => Mask();

    /// <summary>
    /// Очистить открытый текст при скрытии или смене черновика.
    /// </summary>
    private void Mask()
    {
        if (owner == null) return;
        owner.Deactivated -= Deactivated;
        owner = null;
        Plain.Visibility = Visibility.Collapsed;
        Plain.Clear();
        Input.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Восстановить черновик при смене панели.
    /// </summary>
    /// <param name="sender">Поле.</param>
    /// <param name="e">Старое и новое значения привязки.</param>
    private void LoadValue(object sender, DependencyPropertyChangedEventArgs e)
    {
        Mask();
        ((PasswordBox)sender).Password = (e.NewValue as TextField)?.Value ?? "";
    }

    /// <summary>
    /// Передать введённый секрет редактору.
    /// </summary>
    /// <param name="sender">Маскированное поле.</param>
    /// <param name="e">Уведомление об изменении.</param>
    private void SaveValue(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox { DataContext: TextField field } input) field.Value = input.Password;
    }
}
