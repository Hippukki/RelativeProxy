// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RelativeProxy;

/// <summary>
/// Рабочая область монитора в физических пикселях. Координаты могут быть отрицательными.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class MonitorArea
{
    /// <summary>
    /// RECT в системе координат виртуального рабочего стола.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        /// <summary>
        /// Координаты левого верхнего и правого нижнего углов.
        /// </summary>
        public int Left, Top, Right, Bottom;
    }

    /// <summary>
    /// Параметры MONITORINFO для ближайшего к окну экрана.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        /// <summary>
        /// Размер переданной структуры.
        /// </summary>
        public int Size;
        /// <summary>
        /// Границы всего экрана.
        /// </summary>
        public Bounds Monitor;
        /// <summary>
        /// Доступное место без панели задач.
        /// </summary>
        public Bounds Work;
        /// <summary>
        /// Флаги основного экрана.
        /// </summary>
        public int Flags;
    }

    /// <summary>
    /// MINMAXINFO хранит пять пар координат в физических пикселях.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowLimits
    {
        /// <summary>
        /// Порядок полей задан Windows. Ограничения ручного изменения размера сохраняются.
        /// </summary>
        public System.Drawing.Point Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack;
    }

    /// <summary>
    /// Разворачивать окно без системной рамки в рабочей области выбранного монитора.
    /// </summary>
    /// <param name="window">Окно приложения.</param>
    /// <param name="limits">Указатель из сообщения WM_GETMINMAXINFO.</param>
    /// <returns>Получилось ли задать границы.</returns>
    public static bool Maximize(IntPtr window, IntPtr limits)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (limits == IntPtr.Zero || !GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return false;
        var area = info.Work;
        if (area.Right <= area.Left || area.Bottom <= area.Top) return false;
        var bounds = Marshal.PtrToStructure<WindowLimits>(limits);
        bounds.MaxPosition = new(area.Left - info.Monitor.Left, area.Top - info.Monitor.Top);
        bounds.MaxSize = new(area.Right - area.Left, area.Bottom - area.Top);
        Marshal.StructureToPtr(bounds, limits, false);
        return true;
    }

    /// <summary>
    /// Найти ближайший монитор даже после отсоединения дисплея.
    /// </summary>
    /// <param name="window">Окно клиента.</param>
    /// <param name="flags">Режим выбора.</param>
    /// <returns>Дескриптор монитора.</returns>
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);

    /// <summary>
    /// Получить границы дисплея.
    /// </summary>
    /// <param name="monitor">Дескриптор монитора.</param>
    /// <param name="info">Размер и возвращаемые координаты.</param>
    /// <returns>Успех запроса.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>
    /// Текущее положение окна.
    /// </summary>
    /// <param name="window">Дескриптор клиента.</param>
    /// <param name="bounds">Прямоугольник в физических пикселях.</param>
    /// <returns>Успех запроса.</returns>
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);

    /// <summary>
    /// Переместить окно без изменения порядка окон и фокуса.
    /// </summary>
    /// <param name="window">Окно.</param>
    /// <param name="after">Место в порядке окон.</param>
    /// <param name="x">Левая граница.</param>
    /// <param name="y">Верхняя граница.</param>
    /// <param name="width">Ширина.</param>
    /// <param name="height">Высота.</param>
    /// <param name="flags">Ограничения перемещения.</param>
    /// <returns>Успех операции.</returns>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);

    /// <summary>
    /// Подстроить минимальный размер и вернуть обычное окно в видимую область.
    /// </summary>
    /// <param name="window">Окно на текущем экране.</param>
    /// <param name="resize">Настроить допустимый минимум до изменения границ.</param>
    public static void Fit(IntPtr window, Action<int, int> resize)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info) || !GetWindowRect(window, out var rect)) return;
        var area = info.Work;
        int availableWidth = area.Right - area.Left, availableHeight = area.Bottom - area.Top;
        if (availableWidth <= 0 || availableHeight <= 0) return;
        resize(availableWidth, availableHeight);
        int width = Math.Min(availableWidth, rect.Right - rect.Left);
        int height = Math.Min(availableHeight, rect.Bottom - rect.Top);
        int x = Math.Clamp(rect.Left, area.Left, area.Right - width);
        int y = Math.Clamp(rect.Top, area.Top, area.Bottom - height);
        if (x != rect.Left || y != rect.Top || width != rect.Right - rect.Left || height != rect.Bottom - rect.Top)
            SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);
    }
}
