// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <remarks>Из конфигураций провайдера берутся только параметры отдельных поддерживаемых выходов.</remarks>
    internal static partial class SubscriptionParser
    {
        /// <summary>
        /// Ограничить глубину разбора и не принимать дубликаты ключей.
        /// </summary>
        /// <param name="result">Результат предварительного просмотра.</param>
        /// <param name="text">Текст JSON без сетевого запроса.</param>
        static void ReadJson(SubscriptionPreview result, string text)
        {
            try
            {
                using (var input = new JsonTextReader(new StringReader(text)) { MaxDepth = 32, DateParseHandling = DateParseHandling.None })
                {
                    var value = JToken.ReadFrom(input,
                        new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (input.Read())
                        throw new JsonReaderException();
                    var items = value as JArray ?? (value as JObject)?["servers"] as JArray ?? new JArray(value);
                    foreach (var token in items)
                    {
                        if (token.Type == JTokenType.String)
                        {
                            result.Add(TryRead(() => Link(token.Value<string>())));
                            continue;
                        }
                        if (!(token is JObject root))
                        {
                            result.Add(Skip(Damaged, true));
                            continue;
                        }
                        var list = root["outbounds"] as JArray ?? new JArray(root);
                        foreach (var entry in list)
                        {
                            string type = Text(entry, "protocol") ?? Text(entry, "type");
                            if (type == "direct" || type == "freedom" || type == "dns" || type == "blackhole" || type == "block")
                                continue;
                            if (entry is JObject obj)
                                result.Add(TryRead(() => FromJson(root, obj)));
                            else
                                result.Add(Skip(Damaged, true));
                        }
                    }
                }
            }
            catch (JsonException)
            {
                result.Add(Skip(Damaged, true));
            }
        }

        /// <summary>
        /// Прочитать строку или простое значение параметра без преобразования вложенных объектов.
        /// </summary>
        /// <param name="item">Объект данных поставщика.</param>
        /// <param name="key">Имя требуемого поля.</param>
        /// <returns>Значение простого поля либо отсутствие данных.</returns>
        static string Text(JToken item, string key)
        {
            var value = (item as JObject)?[key] as JValue;
            return value?.Value == null ? null : Convert.ToString(value.Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Преобразовать один объект Xray или sing-box в типизированное подключение.
        /// </summary>
        /// <param name="root">Исходный объект с метаданными.</param>
        /// <param name="item">Объект данных поставщика.</param>
        /// <returns>Подключение для обзора или объяснение пропуска.</returns>
        static ImportItem FromJson(JObject root, JObject item)
        {
            string scheme = Text(item, "protocol") ?? Text(item, "type");
            string name = Text(root, "remarks") ?? Text(item, "remarks") ?? Text(item, "name") ?? Text(item, "tag");
            string country = Text(item, "country") ?? Text(root, "country");
            string external = Text(item, "server_id") ?? Text(root, "server_id");
            var tls = item["tls"] as JObject;
            var fields = TransportFields(item, tls);
            var settings = item["settings"] as JObject;
            string Get(string key) => fields.TryGetValue(key, out var value) ? value : null;
            if (fields["type"] == "xhttp" || fields["type"] == "splithttp" || scheme == "xhttp")
                return new ImportItem(name, country, null, null, XHttp);
            if (NeedsUnsupportedOptions(item, tls))
                return Skip("Составное подключение или дополнительные параметры TLS не поддерживаются.");
            string address = Text(item, "server");
            string port = Text(item, "server_port") ?? Text(item, "port");
            string auth = Text(item, "password") ?? Text(item, "uuid");
            if (settings?["vnext"] is JArray hosts)
            {
                if (hosts.Count != 1 || !(hosts[0] is JObject node) ||
                    !(node["users"] is JArray users) || users.Count != 1)
                    return Skip("Требуется одно подключение с одной учётной записью.");
                address = Text(node, "address");
                port = Text(node, "port");
                auth = Text(users[0], "id");
                fields["encryption"] = Text(users[0], "encryption");
                fields["flow"] = Text(users[0], "flow");
            }
            else
                fields["flow"] = Text(item, "flow");

            if (scheme != "vless" && scheme != "hysteria2" && scheme != "hy2")
                return Skip("Протокол этой записи не поддерживается.");
            if (!int.TryParse(port, out int number) || string.IsNullOrEmpty(address) || string.IsNullOrEmpty(auth))
                return Skip(Damaged, true);
            return ParseSpec(scheme, name, country, external, address, number, auth, Get);
        }

        /// <summary>
        /// Привести названия параметров двух форматов к полям общего разбора ссылок.
        /// </summary>
        /// <param name="item">Объект одного выхода sing-box или Xray.</param>
        /// <param name="tls">Необязательные параметры TLS.</param>
        /// <returns>Карта параметров до добавления полей учётной записи.</returns>
        static Dictionary<string, string> TransportFields(JObject item, JObject tls)
        {
            var stream = item["streamSettings"] as JObject;
            var reality = (stream?["realitySettings"] ?? tls?["reality"]) as JObject;
            var transport = item["transport"] as JObject;
            var grpc = stream?["grpcSettings"] as JObject;
            var obfs = item["obfs"] as JObject;
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["type"] = Text(stream, "network") ?? Text(transport, "type") ?? Text(item, "network") ?? "tcp",
                ["security"] = Text(stream, "security") ?? (string.Equals(Text(reality, "enabled"), "true",
                    StringComparison.OrdinalIgnoreCase) ? "reality" : null),
                ["sni"] = Text(reality, "serverName") ?? Text(tls, "server_name") ?? Text(item, "sni"),
                ["pbk"] = Text(reality, "publicKey") ?? Text(reality, "password") ?? Text(reality, "public_key"),
                ["sid"] = Text(reality, "shortId") ?? Text(reality, "short_id"),
                ["fp"] = Text(reality, "fingerprint") ?? Text(tls?["utls"], "fingerprint"),
                ["serviceName"] = Text(grpc, "serviceName") ?? Text(transport, "service_name"),
                ["mode"] = string.Equals(Text(grpc, "multiMode"), "true", StringComparison.OrdinalIgnoreCase) ? "multi" : null,
                ["obfs"] = Text(obfs, "type"),
                ["obfs-password"] = Text(obfs, "password"),
                ["insecure"] = Text(tls, "insecure") ?? Text(item, "insecure"),
                ["allowInsecure"] = Text(reality, "allowInsecure")
            };
        }

        /// <summary>
        /// Проверить, потребовалось бы отбросить важные ограничения поставщика.
        /// </summary>
        /// <param name="item">Объект одного выхода sing-box или Xray.</param>
        /// <param name="tls">Необязательные параметры TLS.</param>
        /// <returns>Истина, когда безопасное воспроизведение подключения недоступно.</returns>
        static bool NeedsUnsupportedOptions(JObject item, JObject tls) =>
            item["detour"] != null || item["server_ports"] != null ||
            item["multiplex"]?["enabled"]?.Value<bool>() == true || tls?["certificate"] != null ||
            tls?["certificate_public_key_sha256"] != null || tls?["ech"]?["enabled"]?.Value<bool>() == true;
    }
}
