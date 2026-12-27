// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Input;

namespace RelativeProxy;

/// <summary>
/// Автономные команды проверки и восстановления запускаются без основного окна.
/// </summary>
internal static class Prompt
{
    /// <summary>
    /// Получить явное разрешение на изменение системных фильтров.
    /// </summary>
    /// <param name="title">Вопрос.</param>
    /// <param name="message">Последствия операции.</param>
    /// <param name="action">Название кнопки.</param>
    /// <returns>Подтверждённое решение.</returns>
    public static bool Ask(string title, string message, string action)
        => Show(title, message, action, "Gold", true);

    /// <summary>
    /// Отобразить результат запуска служебной команды.
    /// </summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="message">Пояснение.</param>
    /// <param name="tone">Ключ цвета.</param>
    public static void Tell(string title, string message, string tone)
        => Show(title, message, "Понятно", tone, false);

    /// <summary>
    /// Открыть форму в той же теме без загрузки профилей или запуска фоновой службы.
    /// </summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="message">Содержание.</param>
    /// <param name="action">Подпись кнопки.</param>
    /// <param name="tone">Цвет сообщения.</param>
    /// <param name="confirm">Показывать отмену.</param>
    /// <returns>Результат действия.</returns>
    private static bool Show(string title, string message, string action, string tone, bool confirm)
    {
        if (Application.Current == null || Application.Current.Dispatcher.HasShutdownStarted)
        {
            if (!confirm) MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        var host = new SheetHost();
        var sheet = new SheetViewModel(title, action) { ShowCancel = confirm };
        sheet.Note(message, tone);
        var window = new Window
        {
            Title = Program.Title, Width = 438, Height = 335, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, WindowStyle = WindowStyle.None,
            Style = (Style)Application.Current.FindResource("Shell"),
            Content = new SheetOverlay { DataContext = host }
        };
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) host.Back(); };
        sheet.Closing += window.Close;
        var result = host.Open(sheet);
        window.ShowDialog();
        return result.IsCompletedSuccessfully && result.Result;
    }
}
