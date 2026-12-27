// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Security.Principal;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Автозагрузка текущей установки и права запустившего её пользователя.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static class WindowsStartup
    {
        /// <summary>
        /// Раздел автозагрузки текущего пользователя.
        /// </summary>
        const string AutoRun = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>
        /// Имя записи Relative Proxy в автозагрузке.
        /// </summary>
        const string AutoKey = "RelativeProxyDesktop";

        /// <summary>
        /// Команда запуска в области уведомлений.
        /// </summary>
        static string AutoCommand
        {
            get
            {
                return "\"" + Session.Exe + "\" --tray";
            }
        }

        /// <summary>
        /// Управление запуском клиента при входе пользователя.
        /// </summary>
        /// <value>Истина, если команда автозапуска ведёт к текущей установке.</value>
        public static bool Auto
        {
            get
            {
                using (var registration = Registry.CurrentUser.OpenSubKey(AutoRun))
                    return string.Equals(registration?.GetValue(AutoKey) as string, AutoCommand, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var registration = Registry.CurrentUser.CreateSubKey(AutoRun))
                {
                    if (value)
                        registration.SetValue(AutoKey, AutoCommand, RegistryValueKind.String);
                    else
                        registration.DeleteValue(AutoKey, false);
                }
            }
        }

        /// <summary>
        /// Проверить права текущего процесса.
        /// </summary>
        /// <returns>Истина при наличии прав администратора.</returns>
        internal static bool Admin()
        {
            using (var me = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
