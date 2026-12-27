// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RelativeProxy;

/// <summary>
/// Значок в области уведомлений без зависимости от WinForms.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeTray : IDisposable
{
    /// <summary>
    /// Сообщение, доставляемое окну владельца.
    /// </summary>
    public const int Callback = 0x8000 + 51;

    /// <summary>
    /// Explorer заново запрашивает регистрацию значков после перезапуска.
    /// </summary>
    public static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    /// <summary>
    /// Описание NOTIFYICONDATAW с фиксированными буферами оболочки Windows.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        /// <summary>
        /// Полный размер структуры.
        /// </summary>
        public int Size;
        /// <summary>
        /// Окно для событий.
        /// </summary>
        public IntPtr Window;
        /// <summary>
        /// Идентификатор внутри окна.
        /// </summary>
        public int Id;
        /// <summary>
        /// Маска передаваемых полей.
        /// </summary>
        public int Flags;
        /// <summary>
        /// Номер обратного сообщения.
        /// </summary>
        public int Message;
        /// <summary>
        /// Заимствованный дескриптор значка окна.
        /// </summary>
        public IntPtr Icon;
        /// <summary>
        /// Подсказка при наведении.
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        /// <summary>
        /// Состояние значка.
        /// </summary>
        public int State;
        /// <summary>
        /// Изменяемые биты состояния.
        /// </summary>
        public int StateMask;
        /// <summary>
        /// Тело системного уведомления.
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        /// <summary>
        /// Время показа либо версия протокола.
        /// </summary>
        public int Timeout;
        /// <summary>
        /// Заголовок предупреждения.
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        /// <summary>
        /// Уровень важности.
        /// </summary>
        public int InfoFlags;
        /// <summary>
        /// Не используется при адресации через окно.
        /// </summary>
        public Guid Guid;
        /// <summary>
        /// Дополнительная пиктограмма.
        /// </summary>
        public IntPtr Balloon;
    }

    /// <summary>
    /// Отправить операцию для текущего значка.
    /// </summary>
    /// <param name="operation">Добавление, обновление или удаление.</param>
    /// <param name="data">Сведения о значке.</param>
    /// <returns>Принята ли операция оболочкой.</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(int operation, ref IconData data);

    /// <summary>
    /// Подписаться на известное оболочке сообщение.
    /// </summary>
    /// <param name="name">Имя события.</param>
    /// <returns>Уникальный номер события.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    /// <summary>
    /// Открыть меню в активном приложении.
    /// </summary>
    /// <param name="window">Главное окно.</param>
    /// <returns>Удалось ли передать фокус.</returns>
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>
    /// Получить зарегистрированную пиктограмму непосредственно у WPF.
    /// </summary>
    /// <param name="window">Главное окно.</param>
    /// <param name="message">Номер команды.</param>
    /// <param name="wParam">Размер значка.</param>
    /// <param name="lParam">Масштаб.</param>
    /// <returns>Заимствованный дескриптор.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, int wParam, int lParam);

    /// <summary>
    /// Единственный экземпляр данных на всё время жизни главного окна.
    /// </summary>
    private IconData data;

    /// <summary>
    /// Связать значок с окном, включая запуск без показа.
    /// </summary>
    /// <param name="window">Дескриптор окна.</param>
    /// <param name="title">Название приложения.</param>
    public NativeTray(IntPtr window, string title)
    {
        data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(), Window = window, Id = 1, Message = Callback,
            Icon = SendMessage(window, 0x7F, 0, 0), Tip = title
        };
        if (data.Icon == IntPtr.Zero) data.Icon = SendMessage(window, 0x7F, 1, 0);
        if (!Register()) throw new Win32Exception();
    }

    /// <summary>
    /// Восстановить значок после перезапуска Explorer.
    /// </summary>
    /// <returns>Успех регистрации.</returns>
    public bool Register()
    {
        data.Flags = 1 | 2 | 4;
        return Shell_NotifyIcon(0, ref data);
    }

    /// <summary>
    /// Синхронизировать подпись с туннелем.
    /// </summary>
    /// <param name="text">Короткий заголовок.</param>
    public void SetTitle(string text)
    {
        data.Flags = 4;
        data.Tip = text[..Math.Min(text.Length, 127)];
        Shell_NotifyIcon(1, ref data);
    }

    /// <summary>
    /// Передать предупреждение центру уведомлений Windows.
    /// </summary>
    /// <param name="title">Название события.</param>
    /// <param name="message">Публичное описание.</param>
    public void Notify(string title, string message)
    {
        data.Flags = 16;
        data.Title = title[..Math.Min(title.Length, 63)];
        data.Info = message[..Math.Min(message.Length, 255)];
        data.InfoFlags = 2;
        Shell_NotifyIcon(1, ref data);
    }

    /// <summary>
    /// Снять значок до уничтожения окна.
    /// </summary>
    public void Dispose() => Shell_NotifyIcon(2, ref data);
}
