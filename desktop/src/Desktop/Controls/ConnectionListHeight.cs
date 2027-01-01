// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Windows.Data;

namespace RelativeProxy;

/// <summary>
/// Резервирует под серверы около трети видимой части формы. Фильтры не двигают поля под списком.
/// </summary>
internal sealed class ConnectionListHeight : IMultiValueConverter
{
    /// <summary>
    /// Выделить место для целых строк с разделителем и оставить место для пустого состояния.
    /// </summary>
    /// <param name="values">Общее число серверов и высота области прокрутки в DIP.</param>
    /// <param name="targetType">Тип высоты.</param>
    /// <param name="parameter">Не используется.</param>
    /// <param name="culture">Локаль представления.</param>
    /// <returns>Высота от двух до восьми строк.</returns>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        const double row = 45;
        int available = values[0] is int count ? count : 0;
        double height = values[1] is double viewport ? viewport : 0;
        return row * Math.Clamp(Math.Floor(height / (3 * row)), 2, Math.Clamp(available, 2, 8));
    }

    /// <summary>
    /// Размер списка не меняет ни состав серверов, ни панель.
    /// </summary>
    /// <param name="value">Итоговая высота.</param>
    /// <param name="targetTypes">Типы входных значений.</param>
    /// <param name="parameter">Не используется.</param>
    /// <param name="culture">Локаль представления.</param>
    /// <returns>Оба входных значения остаются прежними.</returns>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        [Binding.DoNothing, Binding.DoNothing];
}
