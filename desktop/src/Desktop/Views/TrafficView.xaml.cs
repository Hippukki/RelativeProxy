// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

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
    public TrafficView() => InitializeComponent();
}
