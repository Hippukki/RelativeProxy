// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static RelativeProxy.JsonData;

namespace RelativeProxy
{
    /// <summary>
    /// Сериализатор пакета RP1 для импорта в Android.
    /// </summary>
    internal static class TransferPacket
    {
        /// <summary>
        /// Предельный размер передаваемого пакета в байтах.
        /// </summary>
        const int MaxBytes = 524288;

        /// <summary>
        /// Собрать пакет переноса с выбранными профилями.
        /// </summary>
        /// <param name="profiles">Имена профилей и параметры подключения.</param>
        /// <param name="rules">План или <see langword="null"/> для сохранения правил телефона.</param>
        /// <returns>Буфер JSON, который отправитель очищает после передачи.</returns>
        /// <exception cref="System.IO.InvalidDataException">Профиль удалён или пакет превышает лимит.</exception>
        public static byte[] Encode(IEnumerable<KeyValuePair<string, Profile>> profiles, TrafficPlan rules)
        {
            var data = Obj("version", 1, "profiles", profiles.Select(pair =>
            {
                var profile = pair.Value ?? throw new InvalidDataException();
                return Obj("name", pair.Key, "scheme", profile.Scheme, "host", profile.Host, "port", profile.Port,
                    "username", profile.User, "password", profile.Password);
            }).ToArray());
            if (rules != null)
            {
                var items = rules.Items.Select(entry =>
                    Obj("kind", entry.App ? "windows" : "domain", "name", entry.Name, "proxy", entry.Proxy));
                data["rules"] = Obj("defaultProxy", rules.DefaultProxy, "items", items.ToArray());
            }

            return CheckSize(JsonData.Encode(data));
        }

        /// <summary>
        /// Сериализовать расширенный пакет в тех же пределах, что и совместимую передачу.
        /// </summary>
        /// <param name="bundle">Отфильтрованный и подтверждённый набор RP2.</param>
        /// <returns>Данные для отправки внутри TLS.</returns>
        public static byte[] Encode(TransferBundle bundle) => CheckSize(SettingsCodec.Write(bundle));

        /// <summary>
        /// Отклонить слишком большой пакет целиком, не обрезая правила или профили.
        /// </summary>
        /// <param name="bytes">Сериализованный пакет.</param>
        /// <returns>Тот же массив при допустимом размере.</returns>
        static byte[] CheckSize(byte[] bytes)
        {
            if (bytes.Length <= MaxBytes)
                return bytes;
            Array.Clear(bytes, 0, bytes.Length);
            throw new DisplayError("Объём превышает 512 КиБ. Выберите меньше профилей и передайте их частями.");
        }
    }
}
