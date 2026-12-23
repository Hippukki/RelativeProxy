// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Сериализатор JSON для настроек ядра и пакетов переноса.
    /// </summary>
    /// <remarks>Явная запись словарей сохраняет объекты JSON при работе с .NET Framework 4.8.</remarks>
    internal static class JsonData
    {
        /// <summary>
        /// Собрать объект из пар ключей и значений.
        /// </summary>
        /// <param name="entries">Чередующиеся строковые ключи и значения.</param>
        /// <returns>Словарь свойств объекта.</returns>
        public static Dictionary<string, object> Obj(params object[] entries)
        {
            var obj = new Dictionary<string, object>();
            for (int i = 0; i < entries.Length; i += 2)
                obj.Add((string)entries[i], entries[i + 1]);
            return obj;
        }

        /// <summary>
        /// Сериализовать значение в UTF-8.
        /// </summary>
        /// <param name="value">Дерево данных.</param>
        /// <returns>Байты JSON без метки порядка байтов.</returns>
        public static byte[] Encode(object value) => Encoding.UTF8.GetBytes(Json(value));

        /// <summary>
        /// Записать значение JSON с экранированием строк.
        /// </summary>
        /// <param name="value">Строка, число, логическое значение, словарь или массив.</param>
        /// <returns>Текст JSON.</returns>
        static string Json(object value)
        {
            if (value is string)
            {
                using (var stream = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(string)).WriteObject(stream, value);
                    return Encoding.UTF8.GetString(stream.ToArray());
                }
            }
            if (value is bool)
                return (bool)value ? "true" : "false";
            if (value is int)
                return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (value is Dictionary<string, object> dict)
                return "{" + string.Join(",", dict.Select(kv => Json(kv.Key) + ":" + Json(kv.Value))) + "}";
            if (value is object[] array)
                return "[" + string.Join(",", array.Select(Json)) + "]";
            throw new InvalidDataException("Unsupported JSON value");
        }
    }
}
