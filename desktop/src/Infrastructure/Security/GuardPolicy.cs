// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace RelativeProxy
{
    /// <remarks>Условия разрешающих правил ограничивают подключения по протоколу, адресу, порту или интерфейсу.</remarks>
    internal static partial class Guard
    {
        /// <summary>
        /// Сформировать условие фильтра.
        /// </summary>
        /// <param name="field">Ключ проверяемого поля.</param>
        /// <param name="type">Тип значения WFP.</param>
        /// <param name="value">Число или адрес буфера.</param>
        /// <param name="match">Операция сравнения.</param>
        /// <returns>Условие сопоставления.</returns>
        static Condition MatchField(Guid field, uint type, ulong value, uint match = Equal)
        {
            return new Condition { Field = field, Match = match, Val = new Value { Type = type, Bits = value } };
        }

        /// <summary>
        /// Создать правило с заданными условиями.
        /// </summary>
        /// <param name="number">Номер правила.</param>
        /// <param name="layer">Слой WFP.</param>
        /// <param name="purpose">Назначение фильтра.</param>
        /// <param name="conditions">Условия разрешения.</param>
        /// <returns>Разрешение по условиям или блокировка всего слоя при их отсутствии.</returns>
        static GuardRule CreateRule(int number, Guid layer, string purpose, params Condition[] conditions)
        {
            return new GuardRule
            {
                Number = number,
                Layer = layer,
                Name = purpose,
                Allow = conditions.Length > 0,
                Conditions = conditions
            };
        }

        /// <summary>
        /// Подготовить начальную политику блокировки.
        /// </summary>
        /// <param name="address">Адрес прокси.</param>
        /// <param name="port">Порт прокси.</param>
        /// <returns>Запреты и исключения для обоих семейств адресов.</returns>
        internal static GuardRule[] Policy(IPAddress address, int port)
        {
            if (!Profile.Allowed(address) || port < 1 || port > 65535)
                throw new InvalidDataException();
            byte[] addressBytes = address.GetAddressBytes();
            bool isIPv4 = address.AddressFamily == AddressFamily.InterNetwork;
            uint ipv4Address = isIPv4
                ? ((uint)addressBytes[0] << 24) | ((uint)addressBytes[1] << 16) | ((uint)addressBytes[2] << 8) | addressBytes[3]
                : 0;
            var upstream = CreateRule(5, isIPv4 ? Layer4 : Layer6, "Proxy endpoint",
                MatchField(Peer, isIPv4 ? U32 : Array16, ipv4Address),
                    MatchField(Protocol, U8, 6), MatchField(RemotePort, U16, (ushort)port));
            if (!isIPv4)
                upstream.Indirect = addressBytes;
            var rules = new System.Collections.Generic.List<GuardRule>(BasePolicy());
            rules.Insert(4, upstream);
            return rules.ToArray();
        }

        /// <summary>
        /// Закрыть обе сети без общесистемных разрешений для адресов подписки.
        /// Номер 5 зарезервирован для проверки единственного HTTP-прокси прежнего клиента.
        /// </summary>
        /// <returns>Общие запреты и служебные исключения.</returns>
        internal static GuardRule[] BasePolicy()
        {
            return new[]
            {
                CreateRule(1, Layer4, "Block physical IPv4"),
                CreateRule(2, Layer6, "Block physical IPv6"),
                CreateRule(3, Layer4, "Local loopback", MatchField(Flags, U32, 1, FlagsAll)),
                CreateRule(4, Layer6, "Local loopback", MatchField(Flags, U32, 1, FlagsAll)),
                CreateRule(6, Layer4, "DHCPv4",
                    MatchField(Protocol, U8, 17), MatchField(LocalPort, U16, 68), MatchField(RemotePort, U16, 67)),
                CreateRule(7, Layer6, "DHCPv6",
                    MatchField(Protocol, U8, 17), MatchField(LocalPort, U16, 546), MatchField(RemotePort, U16, 547)),
                // На транспортном уровне WFP сопоставляет тип и код ICMP через поля портов.
                CreateRule(8, Layer6, "Router solicitation",
                    MatchField(Protocol, U8, 58), MatchField(LocalPort, U16, 133), MatchField(RemotePort, U16, 0)),
                CreateRule(9, Layer6, "Neighbor solicitation",
                    MatchField(Protocol, U8, 58), MatchField(LocalPort, U16, 135), MatchField(RemotePort, U16, 0)),
                CreateRule(10, Layer6, "Neighbor advertisement",
                    MatchField(Protocol, U8, 58), MatchField(LocalPort, U16, 136), MatchField(RemotePort, U16, 0))
            };
        }

        /// <summary>
        /// Подготовить разрешения для виртуального адаптера.
        /// </summary>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <returns>Пара правил IPv4 и IPv6.</returns>
        /// <exception cref="System.IO.InvalidDataException">Передан нулевой идентификатор интерфейса.</exception>
        internal static GuardRule[] TunnelRules(ulong luid)
        {
            if (luid == 0)
                throw new InvalidDataException();
            var ipv4 = CreateRule(11, Layer4, "TUN IPv4", MatchField(LocalInterface, U64, 0));
            var ipv6 = CreateRule(12, Layer6, "TUN IPv6", MatchField(LocalInterface, U64, 0));
            ipv4.Indirect = ipv6.Indirect = BitConverter.GetBytes(luid);
            return new[] { ipv4, ipv6 };
        }
    }
}
