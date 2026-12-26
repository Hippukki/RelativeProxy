// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Индекс фиксированного формата dlc.dat_plain.yml. Адреса раскрываются только для выбранного набора.
    /// </summary>
    internal sealed class V2FlyRelease
    {
        /// <summary>
        /// Верхняя граница сетевого ответа и локального снимка без распаковки.
        /// </summary>
        public const int MaxBytes = 8 * 1024 * 1024;

        /// <summary>
        /// Тег выпуска GitHub.
        /// </summary>
        public readonly string Tag;

        /// <summary>
        /// Метаданные и смещения наборов по исходному имени.
        /// </summary>
        public readonly Dictionary<string, V2FlySet> Sets = new Dictionary<string, V2FlySet>();

        /// <summary>
        /// Исходный текст, общий для всех диапазонов индекса.
        /// </summary>
        readonly string text;

        /// <summary>
        /// Формат сгенерированных имён, включая отрицательные признаки вроде !cn.
        /// </summary>
        static readonly Regex Name = new Regex(@"\A[a-z0-9!-]{1,64}\z");

        /// <summary>
        /// Признаки уже обработаны при сборке, их нельзя принимать за часть хоста.
        /// </summary>
        static readonly Regex Attributes = new Regex(@"\A:@[a-z0-9!-]+(?:,@[a-z0-9!-]+)*\z");

        /// <summary>
        /// Вычисляет контрольную сумму исходного файла до декодирования.
        /// </summary>
        /// <param name="bytes">Данные выпуска.</param>
        /// <returns>SHA-256 в представлении GitHub.</returns>
        public static string Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// Проверяет весь документ, включая те наборы, которые пользователь ещё не открывал.
        /// </summary>
        /// <param name="tag">Тег выпуска.</param>
        /// <param name="bytes">Байты без преобразования переводов строк.</param>
        /// <param name="digest">Опубликованная сумма.</param>
        public V2FlyRelease(string tag, byte[] bytes, string digest)
        {
            ClientSettings.Require(ValidTag(tag) && bytes.Length <= MaxBytes && Digest(bytes) == digest);
            Tag = tag;
            text = new UTF8Encoding(false, true).GetString(bytes);
            int cursor = 0;
            ClientSettings.Require(Line(ref cursor) == "lists:");
            int total = 0;
            while (cursor < text.Length)
            {
                string name = Quoted(Line(ref cursor), "  - name: \"");
                ClientSettings.Require(Sets.Count < 4096 && Name.IsMatch(name));
                string length = Line(ref cursor);
                ClientSettings.Require(length.StartsWith("    length: ", StringComparison.Ordinal));
                int count = int.Parse(length.Substring(12), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture);
                ClientSettings.Require(count > 0 && count <= 65536 && (total += count) <= 250000);
                ClientSettings.Require(Line(ref cursor) == "    rules:");
                var entry = new V2FlySet(name, cursor, count);
                for (int item = 0; item < count; item++)
                {
                    if (Condition(ref cursor) == null)
                        entry.Unsupported++;
                }
                Sets.Add(name, entry);
            }
            ClientSettings.Require(Sets.Count != 0);
        }

        /// <summary>
        /// Разрешает только цифровой тег, пригодный для пути выпуска.
        /// </summary>
        /// <param name="tag">Полученная версия.</param>
        /// <returns>Признак поддерживаемой версии.</returns>
        public static bool ValidTag(string tag) => Regex.IsMatch(tag ?? "", @"\A[0-9]{14}\z");

        /// <summary>
        /// Считывает одну ограниченную по длине строку.
        /// </summary>
        /// <param name="cursor">Начало следующей строки.</param>
        /// <returns>Строка без LF.</returns>
        string Line(ref int cursor)
        {
            int end = text.IndexOf('\n', cursor);
            if (end < 0)
                end = text.Length;
            ClientSettings.Require(end > cursor && end - cursor <= 4096);
            string value = text.Substring(cursor, end - cursor);
            cursor = end + 1;
            return value;
        }

        /// <summary>
        /// Принимает только ожидаемую форму строк генератора V2Fly.
        /// </summary>
        /// <param name="line">Строка документа.</param>
        /// <param name="prefix">Обязательные отступ и поле.</param>
        /// <returns>Содержимое строкового значения.</returns>
        static string Quoted(string line, string prefix)
        {
            ClientSettings.Require(line.StartsWith(prefix, StringComparison.Ordinal) && line.Length > prefix.Length + 1 &&
                line[line.Length - 1] == '"');
            return line.Substring(prefix.Length, line.Length - prefix.Length - 1);
        }

        /// <summary>
        /// Читает условие с сохранением типа. Регулярные выражения из сети никогда не исполняются.
        /// </summary>
        /// <param name="cursor">Позиция чтения.</param>
        /// <returns>Тип и имя хоста либо отсутствие для несовместимого условия.</returns>
        string Condition(ref int cursor)
        {
            var raw = Quoted(Line(ref cursor), "      - \"");
            int colon = raw.IndexOf(':');
            ClientSettings.Require(colon > 0 && colon < raw.Length - 1);
            string type = raw.Substring(0, colon);
            if (type == "regexp" || type == "keyword")
                return null;
            ClientSettings.Require(type == "domain" || type == "full");
            int suffix = raw.IndexOf(':', colon + 1);
            if (suffix >= 0)
            {
                ClientSettings.Require(Attributes.IsMatch(raw.Substring(suffix)));
                raw = raw.Substring(0, suffix);
            }
            string host = raw.Substring(colon + 1);
            if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal))
                return null;
            ClientSettings.Require(ValidHost(host));
            return raw;
        }

        /// <summary>
        /// Проверяет каноническое DNS-имя V2Fly, включая суффикс верхнего уровня.
        /// </summary>
        /// <param name="host">Имя без типа и признаков.</param>
        /// <returns>Имя можно использовать без нормализации или расширения.</returns>
        public static bool ValidHost(string host)
        {
            if (string.IsNullOrEmpty(host) || host.Length > 253 || host == "localhost" ||
                host.EndsWith(".localhost", StringComparison.Ordinal))
                return false;
            int length = 0;
            bool numeric = true;
            char previous = '.';
            foreach (char symbol in host)
            {
                if (symbol == '.')
                {
                    if (length == 0 || previous == '-')
                        return false;
                    length = 0;
                    numeric = true;
                }
                else
                {
                    bool digit = symbol >= '0' && symbol <= '9';
                    if (!digit && !(symbol >= 'a' && symbol <= 'z') && !(symbol == '-' && length > 0))
                        return false;
                    numeric &= digit;
                    if (++length > 63)
                        return false;
                }
                previous = symbol;
            }
            return !numeric && previous != '-';
        }

        /// <summary>
        /// Раскрывает диапазон, убирая повторы после фильтрации атрибутов в источнике.
        /// </summary>
        /// <param name="entry">Набор этого выпуска.</param>
        /// <returns>Различные типизированные условия.</returns>
        public IEnumerable<string> Rules(V2FlySet entry)
        {
            var seen = new HashSet<string>();
            int cursor = entry.Offset;
            for (int item = 0; item < entry.Count; item++)
            {
                string condition = Condition(ref cursor);
                if (condition != null && seen.Add(condition))
                    yield return condition;
            }
        }
    }
}
