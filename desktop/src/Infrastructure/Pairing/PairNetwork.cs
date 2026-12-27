// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Linq;
using System.Net;
using System.Net.NetworkInformation;

namespace RelativeProxy
{
    /// <summary>
    /// Локальная сеть для обмена с телефоном.
    /// </summary>
    internal sealed class PairNetwork
    {
        /// <summary>
        /// Адрес интерфейса компьютера.
        /// </summary>
        public readonly IPAddress IP;

        /// <summary>
        /// Маска подсети IPv4.
        /// </summary>
        public readonly IPAddress Mask;

        /// <summary>
        /// Отображаемое имя адаптера.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// Описать доступный интерфейс.
        /// </summary>
        /// <param name="name">Имя адаптера.</param>
        /// <param name="ip">Локальный IPv4-адрес.</param>
        /// <param name="mask">Маска подсети.</param>
        public PairNetwork(string name, IPAddress ip, IPAddress mask)
        {
            IP = ip;
            Mask = mask;
            Name = name;
        }

        /// <summary>
        /// Сформировать подпись интерфейса.
        /// </summary>
        /// <returns>Название и адрес для окна передачи.</returns>
        public override string ToString()
        {
            return Name + "   ·   " + IP;
        }

        /// <summary>
        /// Проверить принадлежность адреса к частному диапазону IPv4.
        /// </summary>
        /// <param name="ip">Проверяемый адрес.</param>
        /// <returns>Истина для частного IPv4-адреса.</returns>
        public static bool Private(IPAddress ip)
        {
            var a = ip.GetAddressBytes();
            return a.Length == 4 && (a[0] == 10 || a[0] == 192 && a[1] == 168 || a[0] == 172 && a[1] >= 16 && a[1] < 32);
        }

        /// <summary>
        /// Проверить доступность обмена с указанным узлом.
        /// </summary>
        /// <param name="ip">Адрес подключившегося устройства.</param>
        /// <returns>Истина для другого узла этой подсети или локальной пары в тесте.</returns>
        public bool Contains(IPAddress ip)
        {
            if (IPAddress.IsLoopback(IP))
                return IPAddress.IsLoopback(ip); // Только для локального теста обмена.
            if (!Private(ip) || IP.Equals(ip))
                return false;
            var a = IP.GetAddressBytes();
            var b = ip.GetAddressBytes();
            var m = Mask.GetAddressBytes();
            return Enumerable.Range(0, 4).All(i => (a[i] & m[i]) == (b[i] & m[i]));
        }

        /// <summary>
        /// Найти доступные проводные и беспроводные сети.
        /// </summary>
        /// <returns>Частные IPv4-сети с предпочтением интерфейсов со шлюзом.</returns>
        public static PairNetwork[] List()
        {
            return (from nic in NetworkInterface.GetAllNetworkInterfaces()
                    where nic.OperationalStatus == OperationalStatus.Up && (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet || nic.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)
                    let props = nic.GetIPProperties()
                    from ip in props.UnicastAddresses
                    where Private(ip.Address) && ip.IPv4Mask != null && !ip.IPv4Mask.Equals(IPAddress.Any)
                    orderby props.GatewayAddresses.Count > 0 descending, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 descending
                    select new PairNetwork(nic.Name, ip.Address, ip.IPv4Mask)).ToArray();
        }
    }
}
