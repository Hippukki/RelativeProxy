// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RelativeProxy;

/// <summary>
/// Интерактивная гистограмма. Наведение временно подменяет выбранный день, Escape возвращает весь период.
/// </summary>
internal sealed class TrafficChart : FrameworkElement
{
    /// <summary>
    /// Данные по порядку дат.
    /// </summary>
    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(nameof(Days), typeof(DayPoint[]),
        typeof(TrafficChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, Changed));

    /// <summary>
    /// Цвет выбранного направления.
    /// </summary>
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush),
        typeof(TrafficChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Заголовок с названием профиля.
    /// </summary>
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(nameof(Heading), typeof(string),
        typeof(TrafficChart), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Суточные значения.
    /// </summary>
    public DayPoint[] Days
    {
        get => (DayPoint[])GetValue(DaysProperty);
        set => SetValue(DaysProperty, value);
    }

    /// <summary>
    /// Акцент из системной темы клиента.
    /// </summary>
    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>
    /// Название активного фильтра.
    /// </summary>
    public string Heading
    {
        get => (string)GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    /// <summary>
    /// День, закреплённый щелчком либо стрелками.
    /// </summary>
    internal int Selected { get; private set; } = -1;

    /// <summary>
    /// Кратковременное выделение под указателем.
    /// </summary>
    private int hovered = -1;

    /// <summary>
    /// Один и тот же отступ для рисования и попадания мышью.
    /// </summary>
    private const double Pad = 20;

    /// <summary>
    /// Сбрасывать выбор при смене диапазона, сохраняя день при обновлении счётчика.
    /// </summary>
    /// <param name="sender">График.</param>
    /// <param name="e">Старый и новый ряды.</param>
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var graph = (TrafficChart)sender;
        var days = e.NewValue as DayPoint[] ?? [];
        graph.Height = days.Length <= 1 ? 122 : 281;
        graph.Focusable = days.Length > 1;
        if (e.OldValue is not DayPoint[] prior || prior.Length != days.Length || days.Length < 2 || prior[0].Label != days[0].Label)
            graph.Selected = graph.hovered = -1;
    }

    /// <summary>
    /// Перейти к выбранному дню.
    /// </summary>
    /// <param name="e">Клавиша перемещения.</param>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Days is not { Length: > 1 }) return;
        switch (e.Key)
        {
            case Key.Left: Selected = Selected < 0 ? Days.Length - 1 : Math.Max(0, Selected - 1); break;
            case Key.Right: Selected = Math.Min(Days.Length - 1, Selected + 1); break;
            case Key.Home: Selected = 0; break;
            case Key.End: Selected = Days.Length - 1; break;
            case Key.Escape: Selected = -1; break;
            default: return;
        }
        hovered = -1;
        e.Handled = true;
        InvalidateVisual();
    }

    /// <summary>
    /// Индекс столбца в координатах WPF.
    /// </summary>
    /// <param name="p">Положение указателя.</param>
    /// <returns>Индекс либо минус один за границей столбцов.</returns>
    internal int DayAt(Point p) => Days is not { Length: > 1 } || p.X < Pad || p.X >= ActualWidth - Pad ||
        p.Y < 54 || p.Y > ActualHeight - 45 ? -1 : (int)((p.X - Pad) * Days.Length / (ActualWidth - 2 * Pad));

    /// <summary>
    /// Отметить столбец без перерасчёта разметки.
    /// </summary>
    /// <param name="e">Положение мыши.</param>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int next = DayAt(e.GetPosition(this));
        if (hovered == next) return;
        hovered = next;
        Cursor = hovered < 0 ? Cursors.Arrow : Cursors.Hand;
        InvalidateVisual();
    }

    /// <summary>
    /// Вернуть закреплённый день.
    /// </summary>
    /// <param name="e">Уход указателя.</param>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = -1;
        InvalidateVisual();
    }

    /// <summary>
    /// Повторный щелчок снимает выделение.
    /// </summary>
    /// <param name="e">Кнопка мыши.</param>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        int day = DayAt(e.GetPosition(this));
        Selected = Selected == day ? -1 : day;
        hovered = -1;
        InvalidateVisual();
    }

    /// <summary>
    /// Нарисовать подписи, сетку, столбцы и фактическую разбивку при выборе дня.
    /// </summary>
    /// <param name="dc">Векторный контекст WPF.</param>
    protected override void OnRender(DrawingContext dc)
    {
        if (Days is not { Length: > 0 } || ActualWidth < 150 || Accent == null) return;
        var regular = (FontFamily)FindResource("Inter");
        var text = (Brush)FindResource("Text");
        var hint = (Brush)FindResource("Muted");
        var line = (Brush)FindResource("Line");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string value, double x, double y, double width, double size, Brush brush,
            TextAlignment alignment = TextAlignment.Left, bool bold = false)
        {
            var font = new Typeface(regular, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(value ?? "", CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight,
                font, size, brush, dpi) { TextAlignment = alignment, MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(formatted, new Point(x, y));
        }

        double width = ActualWidth - 2 * Pad;
        int index = hovered >= 0 ? hovered : Selected;
        var day = index < 0 || index >= Days.Length ? null : Days[index];
        long down = day?.Down ?? Days.Sum(d => d.Down), up = day?.Up ?? Days.Sum(d => d.Up);
        bool hasData = Days.Any(d => d.Total.HasValue);
        string amount = day == null ? TrafficDates.Format(hasData ? checked(down + up) : null)
            : day.Label + " · " + TrafficDates.Format(day.Total);
        AutomationProperties.SetName(this, Heading + " · " + amount);
        AutomationProperties.SetHelpText(this, "Выберите день стрелками, Esc — весь период.");
        dc.DrawRoundedRectangle((Brush)FindResource("Panel"), new Pen(IsKeyboardFocused ? (Brush)FindResource("Mint") : line, 1),
            new Rect(.5, .5, ActualWidth - 1, ActualHeight - 1), 16, 16);
        Label(Heading, Pad, 19, width * .58, 16, text, bold: true);
        Label(amount, Pad + width * .58, 19, width * .42, 15, Accent, TextAlignment.Right, true);
        if (!hasData)
        {
            Label("Нет измерений за этот период", Pad, ActualHeight / 2, width, 14, hint, TextAlignment.Center);
            return;
        }
        if (Days.Length == 1)
        {
            dc.PushOpacity(.35);
            dc.DrawRoundedRectangle(Accent, null, new Rect(Pad, 57, width, 11), 5, 5);
            dc.Pop();
            if (down > 0) dc.DrawRoundedRectangle(Accent, null, new Rect(Pad, 57, width * down / (down + up), 11), 5, 5);
        }
        else
        {
            double baseline = ActualHeight - 72, height = baseline - 58, step = width / Days.Length;
            double bar = Math.Clamp(step * .7, 2, 50), max = Math.Max(1L, Days.Max(d => d.Total) ?? 1);
            var pen = new Pen(line, 1);
            for (int i = 0; i <= 4; i++)
            {
                double y = baseline - height * i / 4;
                dc.DrawLine(pen, new Point(Pad, y), new Point(Pad + width, y));
            }
            for (int i = 0; i < Days.Length; i++)
            {
                double center = Pad + step * (i + .5);
                if (Days[i].Total is not long value)
                {
                    dc.DrawEllipse(hint, null, new Point(center, baseline - 2), 1.4, 1.4);
                    continue;
                }
                double h = Math.Max(1, value / max * height);
                dc.PushOpacity(i == index ? 1 : .72);
                dc.DrawRoundedRectangle(Accent, null, new Rect(center - bar / 2, baseline - h, bar, h), 4, 4);
                dc.Pop();
            }
            int labels = Math.Min(Days.Length, width < 510 ? 3 : 5);
            for (int p = 0; p < labels; p++)
            {
                int i = (int)Math.Round((Days.Length - 1) * p / (labels - 1d));
                double left = Math.Clamp(Pad + step * (i + .5) - 32, 4, ActualWidth - 68);
                Label(Days[i].Label, left, baseline + 9, 64, 12, hint, TextAlignment.Center);
            }
        }
        double bottom = ActualHeight - 33;
        if (day == null || day.Total.HasValue)
        {
            Label("↓ Получено " + TrafficDates.Format(down), Pad, bottom, width / 2, 13, text, bold: true);
            Label("↑ Отправлено " + TrafficDates.Format(up), Pad + width / 2, bottom, width / 2, 13, text, TextAlignment.Right, true);
        }
        if (width > 550) Label(day?.Label ?? "За период", Pad, bottom, width, 12, hint, TextAlignment.Center);
    }
}
