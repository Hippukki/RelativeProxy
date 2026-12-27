// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Доступ к единственному снимку настроек пользователя и адаптер для редактора версии 1.
    /// </summary>
    internal static class UserSettings
    {
        /// <summary>
        /// Путь к прежним настройкам в реестре текущего пользователя.
        /// </summary>
        const string Path = @"Software\RelativeProxy\Desktop";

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
        static readonly SettingsStore Store = new SettingsStore(File.Read, File.Write, Migrate,
            Credentials.Load, Credentials.Save, Credentials.Forget);

        /// <summary>
        /// Получить отдельную копию для редактирования.
        /// </summary>
        /// <returns>Проверенные настройки текущего пользователя.</returns>
        public static ClientSettings Load() => Store.Load();

        /// <summary>
        /// Сохранить новую ревизию после успешной проверки.
        /// </summary>
        /// <param name="data">Новая редакция настроек.</param>
        public static void Save(ClientSettings data) => Store.Commit(data);

        /// <summary>
        /// Сообщить об оставшейся неиспользуемой записи в диспетчере учётных данных.
        /// </summary>
        public static bool CleanupFailed => Store.CleanupFailed;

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

        /// <summary>
        /// Получить доступные ручные профили в порядке редактора.
        /// </summary>
        /// <returns>Номера ячеек и названия профилей.</returns>
        public static ProfileSlot[] List() => Load().Connections.Where(connection => connection.Manual)
            .OrderBy(connection => connection.Slot).Select(connection => new ProfileSlot(connection.Slot, connection.Name)).ToArray();

        /// <summary>
        /// Прочитать реквизиты выбранной записи.
        /// </summary>
        /// <param name="slot">Ячейка ручного профиля.</param>
        /// <returns>Ручной профиль либо отсутствие записи.</returns>
        public static Profile Load(ProfileSlot slot) => Load().Connections.Find(connection => connection.Slot == slot.Id)?.Server.Proxy();

        /// <summary>
        /// Изменить или создать ручной профиль с сохранением прежних назначений.
        /// </summary>
        /// <param name="profile">Ручной профиль, прошедший проверку.</param>
        /// <param name="slot">Ячейка ручного профиля.</param>
        /// <param name="select">Сделать запись активной в той же операции.</param>
        public static void Save(Profile profile, ProfileSlot slot, bool select = false)
        {
            var data = Load();
            var record = data.Put(slot, profile);
            if (select)
                data.ActiveId = record.Id;
            Save(data);
        }

        /// <summary>
        /// Удалить профиль, не связывая его назначения со следующим владельцем ячейки.
        /// </summary>
        /// <param name="slot">Ячейка ручного профиля.</param>
        public static void Forget(ProfileSlot slot)
        {
            var data = Load();
            var old = data.Connections.Single(connection => connection.Slot == slot.Id);
            data.Connections.Remove(old);
            if (data.ActiveId == old.Id)
                data.ActiveId = null;
            Save(data);
        }

        /// <summary>
        /// Сохранить выбор и вернуть профиль из той же версии настроек.
        /// </summary>
        /// <param name="slot">Ячейка выбранного профиля.</param>
        /// <returns>Параметры подключения после успешного сохранения.</returns>
        public static Profile Select(ProfileSlot slot)
        {
            var data = Load();
            var selected = data.Connections.Single(connection => connection.Slot == slot.Id);
            if (data.ActiveId != selected.Id)
            {
                data.ActiveId = selected.Id;
                Save(data);
            }
            return selected.Server.Proxy();
        }

        /// <summary>
        /// Обновить старые правила только при сохранении в совместимом режиме.
        /// </summary>
        /// <param name="plan">Проверенные правила предыдущего формата.</param>
        public static void Save(TrafficPlan plan)
        {
            var data = Load();
            data.LegacyPlan();
            data.SetLegacyRules(plan);
            Save(data);
        }
    }
}
