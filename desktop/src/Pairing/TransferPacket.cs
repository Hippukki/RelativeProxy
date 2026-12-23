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
                var p = pair.Value ?? throw new InvalidDataException();
                return Obj("name", pair.Key, "scheme", p.Scheme, "host", p.Host, "port", p.Port,
                    "username", p.User, "password", p.Password);
            }).ToArray());
            if (rules != null)
            {
                var items = rules.Items.Select(r =>
                    Obj("kind", r.App ? "windows" : "domain", "name", r.Name, "proxy", r.Proxy));
                data["rules"] = Obj("defaultProxy", rules.DefaultProxy, "items", items.ToArray());
            }

            var bytes = JsonData.Encode(data);
            if (bytes.Length <= MaxBytes)
                return bytes;
            Array.Clear(bytes, 0, bytes.Length);
            throw new InvalidDataException();
        }
    }
}
