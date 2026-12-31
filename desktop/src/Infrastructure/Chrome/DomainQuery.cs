// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace RelativeProxy;

/// <summary>
/// Запрос локального каталога или открытия черновика. Расширение не может передать
/// произвольный URL, идентификатор назначения или команду сохранения.
/// </summary>
/// <param name="Site">Основной домен вкладки.</param>
/// <param name="Hosts">Уникальные имена из этой вкладки.</param>
/// <param name="Preview">Открыть выбор группы в Desktop.</param>
/// <param name="Service">Необязательный ключ набора, проверяемый по его домену.</param>
internal sealed record DomainQuery(string Site, string[] Hosts, bool Preview, string Service)
{
    /// <summary>
    /// Ограничивает объём одного запроса и ответа в пределах кадра моста.
    /// </summary>
    internal const int Maximum = 64;

    /// <summary>
    /// Проверить команду одинаково в мосте и в Desktop до передачи на поток интерфейса.
    /// </summary>
    /// <param name="bytes">Содержимое одного кадра без заголовка длины.</param>
    /// <returns>Разобранная команда либо null для неизвестного формата.</returns>
    public static DomainQuery Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > RegionWire.Limit) return null;
        try
        {
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("domains", out var action) ||
                !root.TryGetProperty("site", out var page) ||
                !root.TryGetProperty("hosts", out var items)) return null;
            var command = action.GetString();
            var site = page.GetString();
            if (command is not ("lookup" or "preview") || !RegionWire.IsSite(site) ||
                items.GetArrayLength() is 0 or > Maximum) return null;
            var hosts = new List<string>();
            foreach (var item in items.EnumerateArray())
            {
                var host = item.GetString();
                if (!RegionWire.IsSite(host) || hosts.Contains(host)) return null;
                hosts.Add(host);
            }
            string service = null;
            if (root.TryGetProperty("service", out var key))
            {
                service = key.GetString();
                if (command != "preview" || hosts.Count != 1 || service == null || service.Length is 0 or > 64 ||
                    !service.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_')) return null;
            }
            if (root.EnumerateObject().Count() != (service == null ? 3 : 4)) return null;
            return new DomainQuery(site, hosts.ToArray(), command == "preview", service);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}
