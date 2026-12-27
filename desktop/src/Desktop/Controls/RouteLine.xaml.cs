// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Строка назначения с независимым меню и общим форматом для двух страниц.
/// </summary>
public partial class RouteLine : UserControl
{
    /// <summary>
    /// Загрузить шаблоны и привязки представления.
    /// </summary>
    public RouteLine() => InitializeComponent();

    /// <summary>
    /// На главном экране дополнительно видны задержка и расход.
    /// </summary>
    public static readonly DependencyProperty IsOverviewProperty =
        DependencyProperty.Register(nameof(IsOverview), typeof(bool), typeof(RouteLine));

    /// <summary>
    /// Режим отображения колонок.
    /// </summary>
    public bool IsOverview
    {
        get => (bool)GetValue(IsOverviewProperty);
        set => SetValue(IsOverviewProperty, value);
    }

}
