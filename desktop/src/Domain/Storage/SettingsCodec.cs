// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace RelativeProxy
{
    /// <summary>
    /// Кодек проверяемых снимков. Никаких сведений о CLR-типах в переносимых данных.
    /// </summary>
    internal static class SettingsCodec
    {
        /// <summary>
        /// Предельный размер незашифрованного снимка в байтах.
        /// </summary>
        public const int MaxBytes = 16 * 1024 * 1024;

        /// <summary>
        /// Создать сериализатор для явно заданного типа с ограничением сложности.
        /// </summary>
        /// <returns>Сериализатор выбранного контракта.</returns>
        static DataContractJsonSerializer Serializer<T>() =>
            new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 500000 });

        /// <summary>
        /// Закодировать снимок в UTF-8. Очистка переданного буфера остаётся за вызывающим.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <returns>Буфер с данными ограниченного размера.</returns>
        public static byte[] Write<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                try
                {
                    Serializer<T>().WriteObject(stream, value);
                    if (stream.Length > MaxBytes)
                        throw new DisplayError("Слишком большой объём настроек. Сократите число подключений.");
                    return stream.ToArray();
                }
                finally { Array.Clear(stream.GetBuffer(), 0, (int)stream.Length); }
            }
        }

        /// <summary>
        /// Ограничить размер до разбора. Семантические правила проверяются после загрузки реквизитов.
        /// </summary>
        /// <param name="bytes">Снимок в формате UTF-8.</param>
        /// <returns>Восстановленное значение указанного типа.</returns>
        public static T Read<T>(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
                throw new InvalidDataException();
            using (var stream = new MemoryStream(bytes, false))
                return (T)Serializer<T>().ReadObject(stream);
        }

        /// <summary>
        /// Изолировать черновик от хранилища и действующего состояния.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <returns>Независимая копия объекта.</returns>
        public static T Clone<T>(T value)
        {
            var buffer = Write(value);
            try { return Read<T>(buffer); }
            finally { Array.Clear(buffer, 0, buffer.Length); }
        }
    }
}
