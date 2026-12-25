// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Согласовать атомарный снимок настроек и отдельные версии входа в Credential Manager.
    /// </summary>
    internal sealed class SettingsStore
    {
        /// <summary>
        /// Чтение локального снимка или признака отсутствия.
        /// </summary>
        readonly Func<byte[]> read;

        /// <summary>
        /// Атомарная замена защищённого снимка.
        /// </summary>
        readonly Action<byte[]> replace;

        /// <summary>
        /// Прочитать прежние настройки для однократного переноса.
        /// </summary>
        readonly Func<ClientSettings> migrate;

        /// <summary>
        /// Получить профиль из Credential Manager по ключу.
        /// </summary>
        readonly Func<string, Profile> load;

        /// <summary>
        /// Записать отдельную версию реквизитов.
        /// </summary>
        readonly Action<Profile, string, string> save;

        /// <summary>
        /// Удалить более не используемую версию реквизитов.
        /// </summary>
        readonly Action<string> forget;

        /// <summary>
        /// Последовательный доступ к состоянию обоих хранилищ.
        /// </summary>
        readonly object sync = new object();

        /// <summary>
        /// Инициализировать хранилище с платформенными операциями для текущего пользователя.
        /// </summary>
        /// <param name="read">Чтение локального снимка или признака отсутствия.</param>
        /// <param name="replace">Атомарная замена защищённого снимка.</param>
        /// <param name="migrate">Прочитать прежние настройки для однократного переноса.</param>
        /// <param name="load">Функция чтения старого профиля.</param>
        /// <param name="save">Записать отдельную версию реквизитов.</param>
        /// <param name="forget">Удалить более не используемую версию реквизитов.</param>
        public SettingsStore(Func<byte[]> read, Action<byte[]> replace, Func<ClientSettings> migrate,
            Func<string, Profile> load, Action<Profile, string, string> save, Action<string> forget)
        {
            this.read = read;
            this.replace = replace;
            this.migrate = migrate;
            this.load = load;
            this.save = save;
            this.forget = forget;
        }

        /// <summary>
        /// Загрузить снимок без повторной миграции после появления версии 2.
        /// </summary>
        /// <returns>Снимок, готовый к редактированию.</returns>
        public ClientSettings Load()
        {
            lock (sync)
            {
                var snapshot = Read();
                if (snapshot != null)
                {
                    Hydrate(snapshot);
                    return snapshot;
                }
                var data = migrate();
                ValidateSnapshot(data);
                var stored = data.Copy();
                foreach (var c in stored.Connections.Where(c => c.Manual))
                {
                    c.Access = c.Slot.ToString(CultureInfo.InvariantCulture);
                    c.Server = null;
                }
                Write(stored);
                return data;
            }
        }

        /// <summary>
        /// Прочитать только ссылки на реквизиты до проверки всех ключей.
        /// </summary>
        /// <returns>Снимок со ссылками на реквизиты или отсутствие файла.</returns>
        ClientSettings Read()
        {
            var buffer = read();
            if (buffer == null)
                return null;
            try { return SettingsCodec.Read<ClientSettings>(buffer) ?? throw new InvalidDataException(); }
            finally { Array.Clear(buffer, 0, buffer.Length); }
        }

        /// <summary>
        /// Собрать профиль из двух хранилищ. При ошибке исходные байты остаются неизменными.
        /// </summary>
        /// <param name="data">Снимок со ссылками, которые требуется заменить реквизитами.</param>
        void Hydrate(ClientSettings data)
        {
            ClientSettings.Require(data.Version == 2 && data.Connections != null &&
                data.Connections.Count <= ClientSettings.MaxConnections);
            var keys = new HashSet<string>();
            foreach (var c in data.Connections.Where(c => c.Manual))
            {
                ClientSettings.Require(c.Server == null && c.Access != null && keys.Add(c.Access) &&
                    (c.Access == c.Slot.ToString(CultureInfo.InvariantCulture) ||
                    Regex.IsMatch(c.Access, @"\Av2-[a-f0-9]{32}\z")));
                var profile = load(c.Access);
                if (profile == null)
                    throw new DisplayError("Запись входа недоступна. Настройки не изменены.");
                c.Server = new ServerSpec(profile);
                c.Access = null;
            }
            ValidateSnapshot(data);
        }

        /// <summary>
        /// Проверить структуру и все группы, включая временно не применяемые в режиме одного профиля.
        /// Удалённое подключение допускается, но конфликтующие условия и повреждённый каталог отклоняются.
        /// </summary>
        /// <param name="data">Снимок без непрочитанных записей диспетчера учётных данных.</param>
        static void ValidateSnapshot(ClientSettings data)
        {
            data.Validate();
            try { new RuleIndex(data.AllGroups, ServiceCatalog.Read(data.Catalog)); }
            catch (RuleConflict)
            {
                throw new DisplayError("Одно правило попало в несколько групп. Проверьте назначения.");
            }
        }

        /// <summary>
        /// Проверить повторное чтение с реальными ссылками до замены файла настроек.
        /// </summary>
        /// <param name="stored">Подготовленный снимок со ссылками на реквизиты.</param>
        void Write(ClientSettings stored)
        {
            var bytes = SettingsCodec.Write(stored);
            try
            {
                Hydrate(SettingsCodec.Read<ClientSettings>(bytes));
                replace(bytes);
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        /// <summary>
        /// Заменить настройки при совпадении версии, создавая новые реквизиты до фиксации ссылок.
        /// </summary>
        /// <param name="data">Проверенный черновик. При успехе получает новую ревизию.</param>
        public void Commit(ClientSettings data)
        {
            lock (sync)
            {
                ValidateSnapshot(data);
                var previous = Read();
                if (previous == null || previous.Revision != data.Revision)
                    throw new DisplayError("Настройки изменились. Откройте редактор заново.");
                var oldKeys = previous.Connections.Where(c => c.Manual).ToDictionary(c => c.Id, c => c.Access);
                Hydrate(previous);
                var old = previous.Connections.Where(c => c.Manual).ToDictionary(c => c.Id);
                var next = data.Copy();
                var staged = new List<string>();
                try
                {
                    foreach (var c in next.Connections.Where(c => c.Manual))
                    {
                        if (old.TryGetValue(c.Id, out var before) && Same(c, before))
                        {
                            c.Access = oldKeys[c.Id];
                            oldKeys.Remove(c.Id);
                        }
                        else
                        {
                            c.Access = "v2-" + ClientSettings.NewId();
                            save(c.Server.Proxy(), c.Access, c.Name);
                            staged.Add(c.Access);
                        }
                        c.Server = null;
                    }
                    next.Revision = ClientSettings.NewId();
                    Write(next);
                    data.Revision = next.Revision;
                }
                catch
                {
                    Clean(staged);
                    throw;
                }
                Clean(oldKeys.Values);
            }
        }

        /// <summary>
        /// Сравнить параметры ручного прокси без вывода реквизитов.
        /// </summary>
        /// <param name="a">Кандидат на сохранение.</param>
        /// <param name="b">Сохранённая ранее версия.</param>
        /// <returns>Истина при совпадении всех сохраняемых полей.</returns>
        static bool Same(ConnectionRecord a, ConnectionRecord b) =>
            a.Name == b.Name && a.Slot == b.Slot && a.Server.Scheme == b.Server.Scheme &&
            a.Server.Host == b.Server.Host && a.Server.Port == b.Server.Port &&
            a.Server.User == b.Server.User && a.Server.Password == b.Server.Password;

        /// <summary>
        /// Удалить только записи, на которые больше не ссылается действующий снимок.
        /// </summary>
        /// <param name="keys">Ключи устаревших записей.</param>
        void Clean(IEnumerable<string> keys)
        {
            foreach (var key in keys)
                try { forget(key); }
                catch (System.ComponentModel.Win32Exception) { CleanupFailed = true; }
        }

        /// <summary>
        /// Отметить сбой очистки отдельно от результата надёжно завершённого сохранения.
        /// </summary>
        public bool CleanupFailed { get; private set; }
    }
}
