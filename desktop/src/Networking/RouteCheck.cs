// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Проверка готовности маршрутов Windows и доступности DNS и TLS.
    /// </summary>
    internal static class RouteCheck
    {
        /// <summary>
        /// Найти маршрут к адресу IPv4.
        /// </summary>
        /// <param name="address">Адрес в сетевом порядке байтов.</param>
        /// <param name="index">Индекс выбранного интерфейса.</param>
        /// <returns>Код результата Windows.</returns>
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern uint GetBestInterface(uint address, out uint index);

        /// <summary>
        /// Получить локальный идентификатор интерфейса.
        /// </summary>
        /// <param name="index">Индекс адаптера.</param>
        /// <param name="luid">Полученный идентификатор.</param>
        /// <returns>Код результата Windows.</returns>
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern uint ConvertInterfaceIndexToLuid(uint index, out ulong luid);

        /// <summary>
        /// Определить интерфейс назначения по таблице маршрутов.
        /// </summary>
        /// <param name="destination">Адрес IPv4.</param>
        /// <returns>Идентификатор интерфейса или ноль при ошибке.</returns>
        internal static ulong InterfaceFor(string destination)
        {
            uint index;
            ulong luid;
            uint address = BitConverter.ToUInt32(IPAddress.Parse(destination).GetAddressBytes(), 0);
            if (GetBestInterface(address, out index) != 0 || ConvertInterfaceIndexToLuid(index, out luid) != 0)
                return 0;
            return luid;
        }

        /// <summary>
        /// Проверить маршрут Windows к внутреннему DNS и внешнему контрольному адресу без отправки пакетов.
        /// </summary>
        /// <param name="tunnel">Локальный ключ активного адаптера.</param>
        /// <param name="route">Определение интерфейса для IPv4.</param>
        /// <returns>Оба назначения используют ожидаемый TUN.</returns>
        internal static bool UsesTunnel(ulong tunnel, Func<string, ulong> route) =>
            tunnel != 0 && route(TunnelConfig.Dns) == tunnel && route(TunnelConfig.Resolver) == tunnel;

        /// <summary>
        /// Проверить маршруты и доступность контрольных служб.
        /// </summary>
        /// <param name="tunnel">Идентификатор интерфейса TUN.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Итоговая стадия проверки.</returns>
        public static RouteResult Run(ulong tunnel, CancellationToken cancel)
        {
            return Evaluate(tunnel, InterfaceFor, () => Probe.CheckDns(cancel), () => Probe.CheckTls(cancel));
        }

        /// <summary>
        /// Проверить последовательность маршрута, DNS и TLS.
        /// </summary>
        /// <param name="tunnel">Идентификатор TUN.</param>
        /// <param name="route">Поиск маршрута по адресу.</param>
        /// <param name="dns">Проверка DNS.</param>
        /// <param name="tls">Проверка TLS.</param>
        /// <returns>Первый неудачный этап или признак готовности.</returns>
        internal static RouteResult Evaluate(ulong tunnel, Func<string, ulong> route, Func<bool> dns, Func<bool> tls)
        {
            try
            {
                if (!UsesTunnel(tunnel, route))
                    return RouteResult.WaitingForRoutes;
                if (!dns())
                    return RouteResult.Dns;
                if (route(TunnelConfig.Resolver) != tunnel)
                    return RouteResult.WaitingForRoutes;
                return tls() ? RouteResult.Ready : RouteResult.Tls;
            }
            catch (AuthenticationException) { return RouteResult.TlsHandshake; }
            catch (System.Net.Sockets.SocketException) { return RouteResult.Tcp; }
            catch (TimeoutException) { return RouteResult.Tcp; }
            catch (System.IO.IOException) { return RouteResult.Tls; }
            catch (OperationCanceledException) { throw; }
            catch { return RouteResult.LocalError; }
        }
    }
}
