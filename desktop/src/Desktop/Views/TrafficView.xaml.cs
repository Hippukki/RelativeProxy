// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Выбор периода, график и расшифровка статистики.
/// </summary>
public partial class TrafficView : UserControl
{
    /// <summary>
    /// Загрузить шаблоны и привязки представления.
    /// </summary>
    public TrafficView()
    {
        InitializeComponent();
        var scroll = (ScrollViewer)Content;
        var panel = (FrameworkElement)scroll.Content;
        // Если выдача стала короче, оставить под ней ровно столько места, чтобы строка поиска не уехала вниз.
        BreakdownTable.TrafficRows.ItemContainerGenerator.ItemsChanged += (_, _) =>
        {
            double bottom = scroll.VerticalOffset + scroll.ViewportHeight;
            panel.MinHeight = scroll.VerticalOffset <= 0 ? 0 : Math.Max(0, bottom - panel.Margin.Top - panel.Margin.Bottom);
        };
        scroll.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged) panel.MinHeight = 0;
        };
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource == scroll && e.VerticalOffset == 0)
                panel.MinHeight = 0;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is TrafficViewModel oldPage)
                oldPage.FindRequested -= Find;
            if (e.NewValue is TrafficViewModel page)
                page.FindRequested += Find;
        };
    }

    /// <summary>
    /// Показать выбор разбивки над полем и выделить запрос для замены.
    /// </summary>
    private void Find()
    {
        var scroll = (ScrollViewer)Content;
        var search = BreakdownTable.TrafficSearch;
        search.Focus();
        search.SelectAll();
        double top = search.TranslatePoint(default, scroll).Y;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + top - 70);
    }
}
