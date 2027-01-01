// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows;
using System.Windows.Controls;

namespace RelativeProxy;

/// <summary>
/// Значки и счётчики нескольких типов условий в одной строке обзора или маршрутов.
/// </summary>
internal sealed class MemberStrip : Viewbox
{
    /// <summary>
    /// Признак показа числа сервисов вместо названия первого сервиса с добавочным счётчиком.
    /// </summary>
    public static readonly DependencyProperty CompactProperty =
        DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(MemberStrip));

    /// <summary>
    /// Доступной ширины недостаточно для названия первого сервиса.
    /// </summary>
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        private set => SetValue(CompactProperty, value);
    }

    /// <summary>
    /// Сразу выбрать формат по доступной ширине ячейки, без повторного пересчёта после изменения размера.
    /// </summary>
    /// <param name="constraint">Место между значком группы и стрелкой назначения.</param>
    /// <returns>Размер строки в выбранном формате.</returns>
    protected override Size MeasureOverride(Size constraint)
    {
        // Имя с добавочным счётчиком и до двух пар «значок и число» с разделителями.
        Compact = DataContext is GroupMembersItem members && constraint.Width < 100 + 45 * (members.Sections.Count - 1);
        return base.MeasureOverride(constraint);
    }
}
