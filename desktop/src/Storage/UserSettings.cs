// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Хранилище настроек текущего пользователя Windows.
    /// </summary>
    internal static class UserSettings
    {
        /// <summary>
        /// Раздел реестра клиента.
        /// </summary>
        const string Path = @"Software\RelativeProxy\Desktop";

        /// <summary>
        /// Номер последнего выбранного профиля.
        /// </summary>
        public static int Last
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Path))
                    return key?.GetValue("Profile") as int? ?? 1;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Path))
                    key.SetValue("Profile", value, RegistryValueKind.DWord);
            }
        }

        /// <summary>
        /// Прочитать и расшифровать правила.
        /// </summary>
        /// <returns>Сохранённые маршруты или полный туннель при отсутствии настроек.</returns>
        public static TrafficPlan Read()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return TrafficPlan.All;
            using (var key = Registry.CurrentUser.OpenSubKey(Path))
            {
                var value = key?.GetValue("Routes");
                if (value == null)
                    return TrafficPlan.All;
                if (!(value is byte[] data) || data.Length > TrafficPlan.MaxBytes + 4096)
                    throw new InvalidDataException();
                return TrafficPlan.Decode(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
            }
        }

        /// <summary>
        /// Зашифровать и сохранить правила для текущего пользователя.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        public static void Save(TrafficPlan plan)
        {
            var data = ProtectedData.Protect(plan.Encode(), null, DataProtectionScope.CurrentUser);
            using (var key = Registry.CurrentUser.CreateSubKey(Path))
                key.SetValue("Routes", data, RegistryValueKind.Binary);
        }
    }
}
