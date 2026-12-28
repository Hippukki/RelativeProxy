// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Text;
using System.Text.Json.Nodes;

namespace RelativeProxy
{
    /// <summary>
    /// Согласованная передача большого списка правил без увеличения предела одного кадра Native Messaging.
    /// </summary>
    internal sealed class BrowserMessage
    {
        /// <summary>
        /// Размер одной исходной порции с запасом на Base64 и заголовки.
        /// </summary>
        const int ChunkBytes = 30000;

        /// <summary>
        /// Максимум порций для каталога и ручных правил с доменами предельной длины.
        /// </summary>
        const int MaxParts = 192;

        /// <summary>
        /// Полный набор кадров для одной ревизии.
        /// </summary>
        public readonly byte[][] Frames;

        /// <summary>
        /// Короткое подтверждение актуальности уже переданной ревизии.
        /// </summary>
        public readonly byte[] Heartbeat;

        /// <summary>
        /// Идентификатор переданной таблицы, общий для последовательных замеров той же политики.
        /// </summary>
        readonly string batch;

        /// <summary>
        /// Только для крупных пакетов сравниваем все данные, кроме текущей задержки.
        /// </summary>
        readonly string policy;

        /// <summary>
        /// Сохранить прежнее представление коротких сообщений и передать крупные только целиком.
        /// </summary>
        /// <param name="json">Проверенное представление для Chrome без данных авторизации.</param>
        /// <param name="previous">Последний пакет для этого подключения браузера.</param>
        public BrowserMessage(string json, BrowserMessage previous = null)
        {
            if (Encoding.UTF8.GetByteCount(json) <= RegionWire.Limit)
            {
                Heartbeat = RegionWire.Frame(json);
                Frames = new[] { Heartbeat };
                return;
            }
            var data = Encoding.UTF8.GetBytes(json);
            int count = (data.Length + ChunkBytes - 1) / ChunkBytes;
            if (count > MaxParts)
            {
                Heartbeat = RegionWire.Frame(RegionWire.Failed);
                Frames = new[] { Heartbeat };
                return;
            }
            // При новом регионе или наборе правил Chrome снимает старую политику с первой части.
            // Обновление одной задержки оставляет её в силе до получения всех частей.
            var snapshot = JsonNode.Parse(data);
            if (snapshot?["browser"]?["routes"] is JsonArray routes)
            {
                foreach (var route in routes) route.AsObject().Remove("latencyMs");
                policy = snapshot.ToJsonString();
            }
            batch = policy != null && previous?.policy == policy ? previous.batch : Guid.NewGuid().ToString("N");
            Heartbeat = RegionWire.Frame("{\"state\":\"pending\",\"keep\":\"" + batch + "\"}");
            Frames = new byte[count][];
            for (int index = 0; index < count; index++)
            {
                int offset = index * ChunkBytes;
                var encoded = Convert.ToBase64String(data, offset, Math.Min(ChunkBytes, data.Length - offset));
                Frames[index] = RegionWire.Frame(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{{\"state\":\"pending\",\"batch\":\"{0}\",\"index\":{1},\"count\":{2},\"data\":\"{3}\"}}",
                    batch, index, count, encoded));
            }
        }
    }
}
