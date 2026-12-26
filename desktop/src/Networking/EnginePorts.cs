// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using static RelativeProxy.JsonData;

namespace RelativeProxy
{
    /// <summary>
    /// Одноразовые адреса и ключи локальных служб ядра.
    /// </summary>
    internal sealed class EnginePorts
    {
        /// <summary>
        /// Порт gRPC-Web на loopback.
        /// </summary>
        public readonly int Api;

        /// <summary>
        /// Порт локального HTTP-входа для измерения выходов.
        /// </summary>
        public readonly int Probe;

        /// <summary>
        /// Ключ доступа к управляющему API.
        /// </summary>
        public readonly string ApiSecret = CreateSecret();

        /// <summary>
        /// Отдельный пароль для локальных запросов измерения.
        /// </summary>
        public readonly string ProbeSecret = CreateSecret();

        /// <summary>
        /// Подобрать два разных порта. При конфликте ядро откажется запускаться.
        /// </summary>
        public EnginePorts()
        {
            var api = new TcpListener(IPAddress.Loopback, 0);
            var probe = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                api.Start();
                probe.Start();
                Api = ((IPEndPoint)api.LocalEndpoint).Port;
                Probe = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                api.Stop();
                probe.Stop();
            }
        }

        /// <summary>
        /// Создать независимый ключ для одной локальной службы.
        /// </summary>
        /// <returns>Случайный ключ в Base64.</returns>
        static string CreateSecret()
        {
            var data = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(data);
            return Convert.ToBase64String(data);
        }

        /// <summary>
        /// Сформировать службу управления без веб-панели и без доступа извне.
        /// </summary>
        /// <returns>Настройки gRPC-Web текущего запуска.</returns>
        public Dictionary<string, object> Service() => Obj("type", "api", "listen", "127.0.0.1",
            "listen_port", Api, "secret", ApiSecret, "dashboard", false,
            "access_control_allow_origin", new[] { "https://relativeproxy.invalid" });
    }
}
