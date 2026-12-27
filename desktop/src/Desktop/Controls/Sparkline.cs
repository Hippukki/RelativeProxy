// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace RelativeProxy;

/// <summary>
/// Кривая расходов с разрывами там, где в архиве нет дня.
/// </summary>
internal sealed class Sparkline : FrameworkElement
{
    /// <summary>
    /// Дневной ряд расчётного периода.
    /// </summary>
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values),
        typeof(IReadOnlyList<long?>), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Цвет пакета, учитывающий превышение.
    /// </summary>
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent),
        typeof(SolidColorBrush), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Значение null обозначает отсутствие измерения.
    /// </summary>
    public IReadOnlyList<long?> Values
    {
        get => (IReadOnlyList<long?>)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>
    /// Кисть линии.
    /// </summary>
    public SolidColorBrush Accent
    {
        get => (SolidColorBrush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>
    /// Вывести плавные переходы между соседними измерениями.
    /// </summary>
    /// <param name="dc">Контекст карточки.</param>
    protected override void OnRender(DrawingContext dc)
    {
        if (Values == null || Accent == null || ActualHeight < 10 || ActualWidth < 10) return;
        int valid = Values.Count(x => x.HasValue);
        if (valid < 2)
        {
            var label = new FormattedText(valid == 0 ? "Нет измерений" : "Один день измерений",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("Inter"),
                FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12, (Brush)FindResource("Sub"),
                VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = ActualWidth };
            dc.DrawText(label, new Point(0, (ActualHeight - label.Height) / 2));
            return;
        }
        var color = Accent.Color;
        var fill = new LinearGradientBrush(Color.FromArgb(62, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B), 90);
        var pen = new Pen(Accent, 2) { LineJoin = PenLineJoin.Round };
        double max = Math.Max(1L, Values.Max() ?? 1L), step = (ActualWidth - 4) / (Values.Count - 1);
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            Point previous = default;
            for (int i = 0; i < Values.Count; i++)
            {
                if (Values[i] is not long value) continue;
                var point = new Point(i * step + 2, ActualHeight - 4 - value / max * (ActualHeight - 8));
                if (i == 0 || !Values[i - 1].HasValue)
                {
                    ctx.BeginFigure(new Point(point.X, ActualHeight), true, false);
                    ctx.LineTo(point, false, false);
                    if (i + 1 == Values.Count || !Values[i + 1].HasValue)
                        dc.DrawEllipse(Accent, null, point, 2, 2);
                }
                else
                {
                    double middle = point.X - step * .5;
                    ctx.BezierTo(new Point(middle, previous.Y), new Point(middle, point.Y), point, true, true);
                }
                if (i + 1 == Values.Count || !Values[i + 1].HasValue)
                    ctx.LineTo(new Point(point.X, ActualHeight), false, false);
                previous = point;
            }
        }
        line.Freeze();
        dc.DrawGeometry(fill, pen, line);
    }
}
