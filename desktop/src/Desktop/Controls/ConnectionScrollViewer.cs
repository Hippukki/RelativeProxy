// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Внутренний список сохраняет собственную позицию независимо от прокрутки всей формы.
/// </summary>
internal sealed class ConnectionScrollViewer : ScrollViewer
{
    /// <summary>
    /// Восстановить позицию после создания контейнеров для того же набора подключений.
    /// </summary>
    public ConnectionScrollViewer()
    {
        Loaded += (_, _) =>
        {
            if (DataContext is ConnectionSelectionField { ListOffset: > 0 } field)
                ScrollToVerticalOffset(field.ListOffset);
        };
    }

    /// <summary>
    /// Запомнить смещение списка, пока он находится на экране.
    /// </summary>
    /// <param name="e">Изменения области прокрутки.</param>
    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);
        if (IsLoaded && e.VerticalChange != 0 && DataContext is ConnectionSelectionField field)
            field.ListOffset = e.VerticalOffset;
    }
}
