// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Измеритель времени установки TCP-соединения с прокси.
    /// </summary>
    internal sealed class ProxyTiming
    {
        /// <summary>
        /// Локальный адрес физического подключения.
        /// </summary>
        readonly IPAddress source;

        /// <summary>
        /// Длительность первого подключения в миллисекундах.
        /// </summary>
        public readonly int Milliseconds;

        /// <summary>
        /// Зафиксировать параметры первого соединения.
        /// </summary>
        /// <param name="local">Локальная конечная точка до запуска TUN.</param>
        /// <param name="ms">Задержка в миллисекундах.</param>
        public ProxyTiming(IPEndPoint local, long ms)
        {
            source = local.Address;
            Milliseconds = (int)Math.Min(int.MaxValue, Math.Max(1L, ms));
        }

        /// <summary>
        /// Найти интерфейс первоначального подключения.
        /// </summary>
        /// <param name="tunnelName">Интерфейс текущего туннеля, исключённый из поиска.</param>
        /// <returns>Индекс интерфейса или ноль, если он недоступен.</returns>
        int OutgoingInterface(string tunnelName)
        {
            if (source.Equals(IPAddress.Parse(TunnelConfig.V4)) || source.Equals(IPAddress.Parse(TunnelConfig.V6)))
                return 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || tunnelName.Equals(nic.Name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var props = nic.GetIPProperties();
                if (!props.UnicastAddresses.Any(entry => entry.Address.Equals(source)))
                    continue;
                return source.AddressFamily == AddressFamily.InterNetwork
                    ? props.GetIPv4Properties().Index : props.GetIPv6Properties().Index;
            }
            return 0;
        }

        /// <summary>
        /// Измерить задержку на исходном интерфейсе.
        /// </summary>
        /// <param name="endpoint">IP-адрес прокси.</param>
        /// <param name="port">Порт прокси.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Время подключения в миллисекундах или ноль при недоступном интерфейсе.</returns>
        /// <param name="tunnelName">Имя интерфейса TUN этого сеанса.</param>
        public int Measure(IPAddress endpoint, int port, string tunnelName, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            int index = OutgoingInterface(tunnelName);
            if (index <= 0)
                return 0;
            using (var client = new TcpClient(endpoint.AddressFamily))
            using (cancel.Register(client.Close))
            {
                // Winsock ожидает разный порядок байтов для IP_UNICAST_IF и IPV6_UNICAST_IF.
                const SocketOptionName unicastInterface = (SocketOptionName)31;
                bool v4 = endpoint.AddressFamily == AddressFamily.InterNetwork;
                client.Client.SetSocketOption(v4 ? SocketOptionLevel.IP : SocketOptionLevel.IPv6, unicastInterface,
                    v4 ? IPAddress.HostToNetworkOrder(index) : index);
                client.Client.Bind(new IPEndPoint(source, 0));
                return Connect(client, endpoint, port, cancel);
            }
        }

        /// <summary>
        /// Измерить время TCP-подключения без отправки данных.
        /// </summary>
        /// <param name="client">Подготовленный клиент.</param>
        /// <param name="ip">Адрес прокси.</param>
        /// <param name="port">Порт сервера.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Задержка в миллисекундах или ноль при превышении времени ожидания.</returns>
        internal static int Connect(TcpClient client, IPAddress ip, int port, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var timer = Stopwatch.StartNew();
            if (!client.ConnectAsync(ip, port).Wait(5000, cancel))
                return 0;
            return Math.Max(1, (int)timer.ElapsedMilliseconds);
        }
    }
}
