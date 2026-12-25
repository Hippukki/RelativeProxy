// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Безопасная строка предварительного просмотра. У пропущенной записи нет исполняемых параметров.
    /// </summary>
    internal sealed class ImportItem
    {
        /// <summary>
        /// Подпись без ссылок и реквизитов из ответа поставщика.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// Код страны по метаданным или флагу в названии, если доступен.
        /// </summary>
        public readonly string Country;

        /// <summary>
        /// Устойчивый внешний ключ при наличии в ответе провайдера.
        /// </summary>
        public readonly string ExternalId;

        /// <summary>
        /// Проверенное подключение или отсутствие поддержки.
        /// </summary>
        public readonly ServerSpec Server;

        /// <summary>
        /// Объяснение пропуска без исходных параметров.
        /// </summary>
        public readonly string Reason;

        /// <summary>
        /// Неполная запись не подтверждает удаление серверов из прежнего списка.
        /// </summary>
        public readonly bool Damaged;

        /// <summary>
        /// Извлечь метаданные, сохраняя секреты только в параметрах подключения.
        /// </summary>
        /// <param name="name">Название элемента.</param>
        /// <param name="country">Двухбуквенный код, если он указан поставщиком.</param>
        /// <param name="externalId">Идентификатор узла у поставщика.</param>
        /// <param name="server">Проверенные параметры подключения либо отсутствие поддержки.</param>
        /// <param name="reason">Безопасная причина пропуска записи.</param>
        /// <param name="damaged">Признак неполного ответа.</param>
        public ImportItem(string name, string country, string externalId, ServerSpec server, string reason = null,
            bool damaged = false)
        {
            name = (name ?? "").Trim();
            if (name.Length > 128 ||
                name.Any(character => char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format) ||
                Regex.IsMatch(name, @"(?i)://|@|[?&#=]|[a-z0-9_-]{28,}") ||
                server != null && new[] { server.Password, server.User, server.ObfsPassword, server.PublicKey, server.ShortId }
                    .Any(secret => !string.IsNullOrEmpty(secret) && secret.Length >= 4 && name.Contains(secret)))
                name = "";
            Country = GuessCountry(name, country);
            Name = name.Length == 0 ? Countries.Name(Country) ?? server?.Description ?? "Запись" : name;
            ExternalId = string.IsNullOrWhiteSpace(externalId) ? null : externalId;
            if (ExternalId != null)
                ClientSettings.CheckLabel(ExternalId, 256);
            Server = server;
            Reason = reason;
            Damaged = damaged;
        }

        /// <summary>
        /// Получить страну без сетевого обращения к внешнему сервису.
        /// </summary>
        /// <param name="name">Название элемента.</param>
        /// <param name="country">Двухбуквенный код, если он указан поставщиком.</param>
        /// <returns>Распознанный код либо отсутствие данных.</returns>
        static string GuessCountry(string name, string country)
        {
            var code = country?.ToUpperInvariant();
            if (Countries.Name(code) != null)
                return code;
            for (int index = 0; index + 3 < name.Length; index++)
            {
                if (!char.IsSurrogatePair(name, index) || !char.IsSurrogatePair(name, index + 2))
                    continue;
                int firstLetter = char.ConvertToUtf32(name, index) - 0x1F1E6, secondLetter = char.ConvertToUtf32(name, index + 2) - 0x1F1E6;
                if (firstLetter >= 0 && firstLetter < 26 && secondLetter >= 0 && secondLetter < 26)
                {
                    code = new string(new[] { (char)('A' + firstLetter), (char)('A' + secondLetter) });
                    if (Countries.Name(code) != null)
                        return code;
                }
            }
            var prefix = Regex.Match(name, @"^\[?([A-Z]{2})(?:\]|$|[\s_·-])");
            if (prefix.Success && Countries.Name(prefix.Groups[1].Value) != null)
                return prefix.Groups[1].Value;
            return Countries.Find(name);
        }
    }
}
