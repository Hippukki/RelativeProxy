// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Хранилище текущего пользователя и однократное чтение настроек предыдущего формата из реестра.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static class UserSettings
    {
        /// <summary>
        /// Путь к прежним настройкам в реестре текущего пользователя.
        /// </summary>
        internal const string Path = @"Software\RelativeProxy\Desktop";

        /// <summary>
        /// Защищённый файл второй версии.
        /// </summary>
        static readonly ProtectedFile File = new ProtectedFile("client.v2.dpapi");

        /// <summary>
        /// Локальный ключ установки. Отмена предпросмотра не должна занимать новое место при повторе.
        /// </summary>
        static readonly ProtectedFile DeviceKey = new ProtectedFile("subscriptions.key.dpapi");

        /// <summary>
        /// Получить ключ для привязки устройства, сохранив его до первого обращения к провайдеру.
        /// </summary>
        /// <returns>Отдельный буфер, который очищает вызывающий код.</returns>
        internal static byte[] SubscriptionKey()
        {
            lock (DeviceKey)
            {
                var existing = DeviceKey.Read();
                if (existing != null)
                    return existing;
                var key = new byte[32];
                using (var random = RandomNumberGenerator.Create())
                    random.GetBytes(key);
                DeviceKey.Write(key);
                return key;
            }
        }

        /// <summary>
        /// Координатор сохранения профилей и правил.
        /// </summary>
        internal static readonly SettingsStore Store = new SettingsStore(File.Read, File.Write, Migrate,
            Credentials.Load, Credentials.Save, Credentials.Forget);

        /// <summary>
        /// Перенести DPAPI-правила и активный номер из реестра без перезаписи прежних данных.
        /// </summary>
        /// <returns>Перенесённые настройки с независимыми ключами.</returns>
        static ClientSettings Migrate()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Path))
            {
                int selected = key?.GetValue("Profile") as int? ?? 1;
                var value = key?.GetValue("Routes");
                var plan = TrafficPlan.All;
                if (value != null)
                {
                    if (!(value is byte[] data) || data.Length > TrafficPlan.MaxBytes + 4096)
                        throw new InvalidDataException();
                    var plain = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
                    try
                    { plan = TrafficPlan.Decode(plain); }
                    finally { Array.Clear(plain, 0, plain.Length); }
                }
                return ClientSettings.Migrate(Credentials.List(),
                    slot => Credentials.Load(slot.Id.ToString(CultureInfo.InvariantCulture)), selected, plan);
            }
        }
    }
}
