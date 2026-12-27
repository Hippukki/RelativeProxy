// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Net;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <summary>
    /// Преобразование модели сервера в формат конфигурации sing-box.
    /// </summary>
    internal static class ServerOutbound
    {
        /// <summary>
        /// Собрать исходящее подключение, не допуская подстановки произвольного JSON.
        /// </summary>
        /// <param name="server">Проверенная модель подключения.</param>
        /// <param name="tag">Метка подключения внутри конфигурации.</param>
        /// <returns>Параметры одного выхода sing-box.</returns>
        public static JsonObject Outbound(this ServerSpec server, string tag)
        {
            server.Validate();
            JsonObject result;
            if (server.IsProxy)
                result = TunnelConfig.HttpOutbound(tag, server.Proxy(), server.Host);
            else
            {
                var tls = Obj("enabled", true, "server_name", server.Sni ?? server.Host);
                var hy = server.Scheme == "hysteria2";
                result = Obj("type", hy ? "hysteria2" : "vless", "tag", tag,
                    "server", server.Host, "server_port", server.Port, "tls", tls, "connect_timeout", "12s");
                if (hy)
                {
                    result.Add("password", server.Password);
                    if (server.ObfsPassword != null)
                        result.Add("obfs", Obj("type", "salamander", "password", server.ObfsPassword));
                }
                else
                {
                    result.Add("uuid", server.Password);
                    tls.Add("utls", Obj("enabled", true, "fingerprint", server.Fingerprint));
                    tls.Add("reality", Obj("enabled", true, "public_key", server.PublicKey, "short_id", server.ShortId ?? ""));
                    if (!string.IsNullOrEmpty(server.Flow))
                        result.Add("flow", server.Flow);
                    if (server.Scheme == "vless-grpc")
                        result.Add("transport", Obj("type", "grpc", "service_name", server.ServiceName));
                }
            }
            if (!IPAddress.TryParse(server.Host, out _))
                result.Add("domain_resolver", "bootstrap");
            return result;
        }
    }
}
