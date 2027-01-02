// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RelativeProxy;

/// <summary>
/// Согласует границы окна без системной рамки с компоновкой WPF и рабочей областью монитора.
/// </summary>
internal sealed class WindowSizing
{
    /// <summary>
    /// Главное окно или отдельное окно журнала.
    /// </summary>
    private readonly Window window;

    /// <summary>
    /// Минимум из разметки в DIP до подстройки под маленький экран.
    /// </summary>
    private readonly Size minimum;

    /// <summary>
    /// Источник сообщений, пока у окна есть обычная рамка WindowChrome.
    /// </summary>
    private HwndSource source;

    /// <summary>
    /// Идёт ручное изменение размера за сторону или угол.
    /// </summary>
    private bool sizing;

    /// <summary>
    /// Ограничить исходные размеры и подключить обработчик после создания рамки.
    /// </summary>
    /// <param name="window">Окно после загрузки разметки.</param>
    internal WindowSizing(Window window)
    {
        this.window = window;
        minimum = new Size(window.MinWidth, window.MinHeight);
        var area = SystemParameters.WorkArea;
        FitMinimum(area.Width, area.Height);
        window.Width = Math.Min(window.Width, area.Width);
        window.Height = Math.Min(window.Height, area.Height);
        window.SourceInitialized += (_, _) => Attach();
        window.DpiChanged += (_, e) =>
        {
            // Image поднимает то же событие при первом измерении, в том числе для флагов в списке.
            // Перемещение окна по такому событию мешает перетаскиванию рамки и смене страниц.
            if (ReferenceEquals(e.OriginalSource, window))
                window.Dispatcher.InvokeAsync(KeepVisible, DispatcherPriority.Loaded);
        };
        window.Closed += (_, _) => Detach();
    }

    /// <summary>
    /// WPF вызывает последний зарегистрированный обработчик первым. После F11
    /// подключаемся заново, когда WindowChrome уже восстановил свой обработчик.
    /// </summary>
    internal void Attach()
    {
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source.AddHook(Message);
    }

    /// <summary>
    /// Вернуть системную обработку на время полноэкранного режима или закрытия.
    /// </summary>
    internal void Detach()
    {
        if (source is { IsDisposed: false }) source.RemoveHook(Message);
        source = null;
        sizing = false;
    }

    /// <summary>
    /// Уместить окно на доступном мониторе после смены масштаба или отключения экрана.
    /// </summary>
    internal void KeepVisible()
    {
        if (source is not { IsDisposed: false } || window.WindowState != WindowState.Normal) return;
        var dpi = VisualTreeHelper.GetDpi(window);
        MonitorArea.Fit(source.Handle, (width, height) => FitMinimum(width / dpi.DpiScaleX, height / dpi.DpiScaleY));
    }

    /// <summary>
    /// Восстановить исходный минимум, когда он помещается на экране.
    /// </summary>
    /// <param name="width">Доступная ширина в DIP.</param>
    /// <param name="height">Доступная высота в DIP.</param>
    private void FitMinimum(double width, double height)
    {
        window.MinWidth = Math.Min(minimum.Width, width);
        window.MinHeight = Math.Min(minimum.Height, height);
    }

    /// <summary>
    /// Сохранить привязку шапки и меню к началу клиентской области во время перетаскивания.
    /// </summary>
    /// <param name="hwnd">Дескриптор окна.</param>
    /// <param name="msg">Сообщение Windows.</param>
    /// <param name="wParam">Направление изменения размера или формат расчёта рамки.</param>
    /// <param name="lParam">Указатель на переданные Windows границы.</param>
    /// <param name="handled">Запретить дальнейшую обработку только при расчёте рамки вручную.</param>
    /// <returns>Выравнивание сохранённой части кадра или ноль.</returns>
    private IntPtr Message(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case 0x0024: // WM_GETMINMAXINFO
                // Заполняем только границы разворачивания. WPF затем применит MinWidth и MinHeight с учётом DPI.
                MonitorArea.Maximize(hwnd, lParam);
                break;
            case 0x007E: // WM_DISPLAYCHANGE
                window.Dispatcher.InvokeAsync(KeepVisible, DispatcherPriority.Loaded);
                break;
            case 0x0214: // WM_SIZING
                sizing = (int)wParam is >= 1 and <= 8;
                break;
            case 0x0232: // WM_EXITSIZEMOVE
            case 0x001F: // WM_CANCELMODE
                sizing = false;
                break;
            case 0x0083 when sizing && wParam != IntPtr.Zero && window.WindowState == WindowState.Normal: // WM_NCCALCSIZE
                // У обоих окон клиентская область занимает весь предложенный прямоугольник.
                // Привязка к правой кромке сдвигала старое меню относительно нового кадра WPF.
                const int alignTop = 0x10, alignLeft = 0x20;
                handled = true;
                return new IntPtr(alignTop | alignLeft);
        }
        return IntPtr.Zero;
    }
}
