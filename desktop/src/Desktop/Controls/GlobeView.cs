// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PointF = System.Drawing.PointF;
using RectangleF = System.Drawing.RectangleF;

namespace RelativeProxy;

/// <summary>
/// Статическая проекция и отдельные анимированные маркеры. Такты анимации не перерисовывают материки.
/// </summary>
internal sealed class GlobeView : FrameworkElement
{
    /// <summary>
    /// Геометрия подтверждённых выходов.
    /// </summary>
    public static readonly DependencyProperty FrameProperty = DependencyProperty.Register(nameof(Frame),
        typeof(Globe.Frame), typeof(GlobeView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Проекция в координатах единичного диска.
    /// </summary>
    public Globe.Frame Frame
    {
        get => (Globe.Frame)GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    /// <summary>
    /// Окно для приостановки анимации в фоне.
    /// </summary>
    private Window owner;

    /// <summary>
    /// Вычисленные пути повторно используются при возвращении фокуса.
    /// </summary>
    private readonly List<(Globe.Link Link, TranslateTransform Position, PathGeometry Curve, SolidColorBrush Highlight)> pulses = new();

    /// <summary>
    /// Одна волна на видимую страну, в том числе без известной исходной сети и без дуг.
    /// </summary>
    private readonly List<(EllipseGeometry Circle, SolidColorBrush Ink, bool Origin)> rings = new();

    /// <summary>
    /// Базовый размер векторного рисунка в координатах типичной карточки.
    /// </summary>
    private const double RadiusX = 250, RadiusY = 200;

    /// <summary>
    /// Проекция, по которой построен текущий рисунок.
    /// </summary>
    private Globe.Frame projection;

    /// <summary>
    /// Материки, пути и маркеры с общим преобразованием для изменения размера.
    /// </summary>
    private DrawingGroup scene;

    /// <summary>
    /// Обратный масштаб сохраняет круглыми метки и блики на дугах при любом соотношении сторон.
    /// </summary>
    private readonly ScaleTransform markerScale = new();

    /// <summary>
    /// Область реального просмотра страницы с учётом прокрутки.
    /// </summary>
    private bool inViewport = true;

    /// <summary>
    /// Остановить часы WPF, пока карта скрыта сверху.
    /// </summary>
    /// <param name="visible">Есть ли видимая часть карты.</param>
    internal void SetViewport(bool visible)
    {
        if (inViewport == visible)
            return;
        inViewport = visible;
        Animate();
    }

    /// <summary>
    /// Подсветить только соответствующий транспорт и страну, не перерисовывая глобус.
    /// </summary>
    /// <param name="country">Код подтверждённого выхода.</param>
    /// <param name="proxy">Отличает прокси от VPN в той же стране.</param>
    internal void Trace(string country, bool proxy)
    {
        if (!CanAnimate)
            return;
        foreach (var pulse in pulses)
            if (pulse.Link.Country == country && pulse.Link.Proxy == proxy)
                pulse.Highlight.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(.8, 0,
                    TimeSpan.FromMilliseconds(1100))
                { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>
    /// Отключить вычисление движения, когда карта скрыта.
    /// </summary>
    public GlobeView()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            if (owner == null)
                return;
            owner.Activated += ActivityChanged;
            owner.Deactivated += ActivityChanged;
            SystemParameters.StaticPropertyChanged += MotionChanged;
            Animate();
        };
        Unloaded += (_, _) =>
        {
            if (owner == null)
                return;
            owner.Activated -= ActivityChanged;
            owner.Deactivated -= ActivityChanged;
            SystemParameters.StaticPropertyChanged -= MotionChanged;
            owner = null;
            Animate();
        };
        IsVisibleChanged += (_, _) => Animate();
        IsEnabledChanged += (_, _) => Animate();
    }

    /// <summary>
    /// Синхронизировать часы с активностью окна.
    /// </summary>
    /// <param name="sender">Владелец карты.</param>
    /// <param name="e">Системное событие.</param>
    private void ActivityChanged(object sender, EventArgs e) => Animate();

    /// <summary>
    /// Сразу реагировать на смену системного режима анимации.
    /// </summary>
    /// <param name="sender">Источник системного изменения.</param>
    /// <param name="e">Имя изменённого параметра.</param>
    private void MotionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            Animate();
    }

    /// <summary>
    /// Активное окно с видимой картой и разрешёнными системными эффектами.
    /// </summary>
    private bool CanAnimate => IsVisible && IsEnabled && inViewport && owner?.IsActive == true &&
        SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    /// <summary>
    /// Две волны за 3,4 секунды, как на Android. Меняются только радиус и прозрачность кольца.
    /// </summary>
    /// <param name="circle">Кольцо страны на проекции.</param>
    /// <param name="ink">Отдельная кисть волны.</param>
    /// <param name="radius">Радиус проекции в логических единицах.</param>
    /// <param name="origin">Признак исходной сети для сдвига фаз.</param>
    /// <param name="play">Запустить или снять часы анимации.</param>
    internal static void Pulse(EllipseGeometry circle, SolidColorBrush ink, double radius, bool origin, bool play)
    {
        var duration = TimeSpan.FromSeconds(1.7);
        DoubleAnimation Wave(double from, double to) => play ? new DoubleAnimation(from, to, duration)
        {
            BeginTime = origin ? TimeSpan.Zero : duration * -.46,
            RepeatBehavior = RepeatBehavior.Forever
        } : null;
        var grow = Wave(radius * .025, radius * .09);
        circle.BeginAnimation(EllipseGeometry.RadiusXProperty, grow);
        circle.BeginAnimation(EllipseGeometry.RadiusYProperty, grow);
        ink.BeginAnimation(Brush.OpacityProperty, Wave(190d / 255, 0));
    }

    /// <summary>
    /// Согласовать кольца и движение вдоль путей без пересчёта точек суши.
    /// </summary>
    private void Animate()
    {
        bool play = CanAnimate;
        foreach (var (circle, ink, origin) in rings)
            Pulse(circle, ink, RadiusX, origin, play);
        int index = 0;
        foreach (var (_, position, curve, highlight) in pulses)
        {
            if (!play)
                highlight.BeginAnimation(Brush.OpacityProperty, null);
            var offset = TimeSpan.FromMilliseconds(-650 - index++ * 480);
            DoubleAnimationUsingPath Motion(PathAnimationSource axis) => new()
            {
                PathGeometry = curve,
                Source = axis,
                Duration = TimeSpan.FromSeconds(3.4),
                BeginTime = offset,
                RepeatBehavior = RepeatBehavior.Forever
            };
            position.BeginAnimation(TranslateTransform.XProperty, play ? Motion(PathAnimationSource.X) : null);
            position.BeginAnimation(TranslateTransform.YProperty, play ? Motion(PathAnimationSource.Y) : null);
        }
    }

    /// <summary>
    /// Мягкое свечение поверх непрозрачной карты.
    /// </summary>
    /// <param name="color">Цвет выхода.</param>
    /// <returns>Радиальная кисть.</returns>
    private static Brush Glow(Color color)
    {
        var glow = new RadialGradientBrush(Color.FromArgb(120, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B));
        glow.Freeze();
        return glow;
    }

    /// <summary>
    /// При изменении размера сохранить геометрию, фазу пульсаций и положение огней на дугах.
    /// </summary>
    /// <param name="dc">Контекст векторного рисования.</param>
    protected override void OnRender(DrawingContext dc)
    {
        if (projection != Frame)
        {
            pulses.Clear();
            rings.Clear();
            projection = Frame;
            scene = projection == null ? null : DrawScene(projection);
            Animate();
        }
        if (scene == null || ActualWidth < 2 || ActualHeight < 2) return;

        var disc = projection.Fit(new RectangleF(0, 0, (float)ActualWidth, (float)ActualHeight));
        double x = disc.Width / (2 * RadiusX), y = disc.Height / (2 * RadiusY);
        markerScale.ScaleX = 1 / x;
        markerScale.ScaleY = 1 / y;
        dc.PushTransform(new MatrixTransform(x, 0, 0, y, disc.Left + disc.Width / 2, disc.Top + disc.Height / 2));
        dc.DrawDrawing(scene);
        dc.Pop();
    }

    /// <summary>
    /// Построить рисунок один раз для набора видимых выходов.
    /// </summary>
    /// <param name="frame">Проекция на единичный диск.</param>
    /// <returns>Диск с центром в начале координат и отдельными анимированными маркерами.</returns>
    private DrawingGroup DrawScene(Globe.Frame frame)
    {
        static Point Pixel(PointF p) => new(RadiusX * p.X, RadiusY * p.Y);
        var drawing = new DrawingGroup();
        using var dc = drawing.Open();
        bool active = frame.Pins.Length > 0;
        var mint = (SolidColorBrush)FindResource("Mint");
        var sea = new LinearGradientBrush(Color.FromRgb(19, 96, 103), Color.FromRgb(12, 39, 59), 90);
        dc.DrawEllipse(sea, new Pen(new SolidColorBrush(Color.FromArgb(95, 84, 230, 198)), 1), default, RadiusX, RadiusY);

        var mesh = new StreamGeometry();
        using (var stream = mesh.Open())
        {
            foreach (var line in frame.Grid)
            {
                bool start = true;
                foreach (var point in line)
                {
                    if (point is not PointF p)
                    { start = true; continue; }
                    if (start)
                        stream.BeginFigure(Pixel(p), false, false);
                    else
                        stream.LineTo(Pixel(p), true, false);
                    start = false;
                }
            }
        }
        mesh.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(35, 84, 230, 198)), .8), mesh);
        var dots = Enumerable.Range(0, 8).Select(i =>
        {
            var color = active ? mint.Color : Color.FromRgb(174, 205, 217);
            var brush = new SolidColorBrush(Color.FromArgb((byte)(88 + i * 16), color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }).ToArray();
        foreach (var p in frame.Land)
        {
            double z = Math.Sqrt(Math.Max(0, 1 - p.X * p.X - p.Y * p.Y));
            double r = RadiusX * .0047 * (.64 + .43 * z);
            dc.DrawEllipse(dots[(int)(7 * z)], null, Pixel(p), r, r * Math.Max(.42, z));
        }
        foreach (var link in frame.Links)
        {
            var brush = (SolidColorBrush)FindResource(link.Proxy ? "Gold" : "Sky");
            var color = brush.Color;
            var curve = new PathGeometry(new[] { new PathFigure(Pixel(link.Start),
                new[] { new PolyLineSegment(link.Points.Skip(1).Select(Pixel), true) }, false) });
            curve.Freeze();
            foreach (int width in new[] { 10, 5 })
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(16, color.R, color.G, color.B)), width), curve);
            dc.DrawGeometry(null, new Pen(brush, 1.65), curve);
            var middle = Pixel(link.At(.5f));
            var transform = new TranslateTransform(middle.X, middle.Y);
            var highlight = new SolidColorBrush(color) { Opacity = 0 };
            pulses.Add((link, transform, curve, highlight));
            dc.DrawGeometry(null, new Pen(highlight, 4), curve);
            dc.PushTransform(transform);
            dc.PushTransform(markerScale);
            dc.DrawEllipse(Glow(color), null, default, 15, 15);
            dc.DrawEllipse(Brushes.White, new Pen(brush, 1), default, 2.4, 2.4);
            dc.Pop();
            dc.Pop();
        }
        var halo = Glow(mint.Color);
        var origin = frame.Links.FirstOrDefault()?.Start;
        foreach (var pin in frame.Pins)
        {
            Point p = Pixel(pin);
            dc.PushTransform(new TranslateTransform(p.X, p.Y));
            dc.PushTransform(markerScale);
            dc.DrawEllipse(halo, null, default, 20, 20);
            var circle = new EllipseGeometry(default, 0, 0);
            var ink = new SolidColorBrush(mint.Color) { Opacity = 0 };
            rings.Add((circle, ink, pin == origin));
            dc.DrawGeometry(null, new Pen(ink, RadiusX * .007), circle);
            dc.DrawEllipse(sea, new Pen(mint, 1.2), default, 6, 6);
            dc.DrawEllipse(Brushes.White, null, default, 3, 3);
            dc.Pop();
            dc.Pop();
        }
        return drawing;
    }
}
