// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RelativeProxy;

/// <summary>
/// Преобразование семантического имени в кисть или векторную геометрию темы.
/// </summary>
internal sealed class VisualResource : IValueConverter
{
    /// <summary>
    /// Для значков добавляется префикс Icon.
    /// </summary>
    public string Prefix { get; set; } = "";

    /// <summary>
    /// Получить общий ресурс без копирования.
    /// </summary>
    /// <param name="value">Ключ.</param>
    /// <param name="targetType">Тип привязки.</param>
    /// <param name="parameter">Дополнительное значение.</param>
    /// <param name="culture">Локаль.</param>
    /// <returns>Ресурс приложения или пустое значение.</returns>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string name && name.Length > 0 ? Application.Current.TryFindResource(Prefix + name) : null;

    /// <summary>
    /// Кисти и геометрия доступны только для чтения.
    /// </summary>
    /// <param name="value">Ресурс.</param>
    /// <param name="targetType">Тип модели.</param>
    /// <param name="parameter">Параметр.</param>
    /// <param name="culture">Локаль.</param>
    /// <returns>Запись в модель пропускается.</returns>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Повторно использует фрагменты общего атласа Chrome и Windows без растрового масштабирования всего листа.
/// </summary>
internal sealed class FlagSource : IValueConverter
{
    /// <summary>
    /// Страны, показанные в текущем процессе.
    /// </summary>
    private readonly Dictionary<string, BitmapSource> flags = new();

    /// <summary>
    /// Общий атлас с ячейками по двухбуквенному коду.
    /// </summary>
    private readonly BitmapSource atlas = new BitmapImage(new Uri("pack://application:,,,/RelativeProxy;component/Assets/flags.png"));

    /// <summary>
    /// Выбрать ячейку страны.
    /// </summary>
    /// <param name="value">Код ISO.</param>
    /// <param name="targetType">Тип изображения.</param>
    /// <param name="parameter">Параметр.</param>
    /// <param name="culture">Локаль.</param>
    /// <returns>Изображение или пустое значение для неизвестной страны.</returns>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string { Length: 2 } code || code[0] is < 'A' or > 'Z' || code[1] is < 'A' or > 'Z')
            return null;
        if (!flags.TryGetValue(code, out var flag))
        {
            int w = atlas.PixelWidth / 26, h = atlas.PixelHeight / 26;
            flag = new CroppedBitmap(atlas, new Int32Rect((code[1] - 'A') * w, (code[0] - 'A') * h, w, h));
            flag.Freeze();
            flags.Add(code, flag);
        }
        return flag;
    }

    /// <summary>
    /// Запись кода по изображению не поддерживается.
    /// </summary>
    /// <param name="value">Изображение.</param>
    /// <param name="targetType">Тип кода.</param>
    /// <param name="parameter">Параметр.</param>
    /// <param name="culture">Локаль.</param>
    /// <returns>Без изменения модели.</returns>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
