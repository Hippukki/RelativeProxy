// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RelativeProxy;

/// <summary>
/// Короткие переходы страниц и панелей без пересчёта размеров содержимого на каждом кадре.
/// </summary>
internal static class Transitions
{
    /// <summary>
    /// Системные параметры имеют приоритет над эффектами приложения.
    /// </summary>
    internal static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    /// <summary>
    /// Показать представление из небольшого смещения с плавным замедлением.
    /// </summary>
    /// <param name="view">Анимируемая часть окна.</param>
    /// <param name="position">Преобразование после компоновки.</param>
    /// <param name="offset">Начальное смещение в логических пикселях.</param>
    /// <param name="milliseconds">Длительность перехода.</param>
    /// <param name="opacity">Начальная непрозрачность содержимого.</param>
    internal static void Enter(UIElement view, TranslateTransform position, double offset, int milliseconds, double opacity)
    {
        if (!Enabled)
        {
            position.BeginAnimation(TranslateTransform.XProperty, null);
            view.BeginAnimation(UIElement.OpacityProperty, null);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var slide = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
        slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(offset, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(duration), new KeySpline(.16, .76, .21, 1)));
        position.BeginAnimation(TranslateTransform.XProperty, slide);
        view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacity, 1, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
    }
}
