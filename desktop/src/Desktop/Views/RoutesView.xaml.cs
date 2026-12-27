// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Список назначений, исключений и переходов к общим настройкам.
/// </summary>
public partial class RoutesView : UserControl
{
    /// <summary>
    /// Загрузить шаблоны и привязки представления.
    /// </summary>
    public RoutesView() => InitializeComponent();
}
