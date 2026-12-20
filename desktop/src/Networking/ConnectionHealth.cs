using System;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Threading;

namespace RelativeProxy
{
    internal enum RouteResult
    {
        Ready, WaitingForRoutes, Dns, Tcp, Tls, TlsHandshake, LocalError
    }

    internal static class RouteCheck
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern uint GetBestInterface(uint address, out uint index);
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern uint ConvertInterfaceIndexToLuid(uint index, out ulong luid);

        // These are the two IPv4 destinations used by the existing health check.
        // Querying the local routing table does not send any traffic.
        internal static ulong InterfaceFor(string destination)
        {
            uint index;
            ulong luid;
            uint address = BitConverter.ToUInt32(IPAddress.Parse(destination).GetAddressBytes(), 0);
            if (GetBestInterface(address, out index) != 0 || ConvertInterfaceIndexToLuid(index, out luid) != 0)
                return 0;
            return luid;
        }

        public static RouteResult Run(ulong tunnel, CancellationToken cancel)
        {
            return Evaluate(tunnel, InterfaceFor, () => Probe.CheckDns(cancel), () => Probe.CheckTls(cancel));
        }

        internal static RouteResult Evaluate(ulong tunnel, Func<string, ulong> route, Func<bool> dns, Func<bool> tls)
        {
            try
            {
                if (tunnel == 0 || route(TunnelConfig.Dns) != tunnel || route(TunnelConfig.Resolver) != tunnel)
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

    // One instance per tunnel. Uses elapsed milliseconds, independent of the PC clock.
    internal sealed class ConnectionHealth
    {
        const int StartupMs = 15000;
        const int NormalMs = 60000, RetryMs = 15000;
        bool starting = true;
        int failures;
        public long NextMs
        {
            get; private set;
        }
        public string Code
        {
            get; private set;
        }
        public string Message
        {
            get; private set;
        }

        public bool Record(RouteResult result, long now)
        {
            string code, text;
            if (result == RouteResult.Ready)
            {
                code = "ONLINE";
                text = "Маршрут к 1.1.1.1 через RelativeProxy подтверждён. DNS и TLS работают.";
                starting = false;
                NextMs = now + NormalMs;
            }
            else if (starting && now < StartupMs && result != RouteResult.TlsHandshake && result != RouteResult.LocalError)
            {
                code = "STARTING";
                switch (result)
                {
                    case RouteResult.WaitingForRoutes:
                        text = "Ожидаем маршруты Windows для виртуального адаптера.";
                        break;
                    case RouteResult.Dns:
                        text = "Ожидаем ответ DNS через туннель.";
                        break;
                    case RouteResult.Tcp:
                        text = "Проверяем доступность контрольного адреса по TCP.";
                        break;
                    default:
                        text = "Ждём завершения проверки TLS через туннель.";
                        break;
                }
                int delay = result == RouteResult.WaitingForRoutes ? 500 : Math.Min(3000, 1000 * (++failures));
                NextMs = Math.Min(StartupMs, now + delay);
            }
            else
            {
                starting = false;
                code = "DEGRADED";
                NextMs = now + RetryMs;
                switch (result)
                {
                    case RouteResult.WaitingForRoutes:
                        text = "Контрольные адреса недоступны через TUN. Проверьте другие VPN и маршруты Windows.";
                        break;
                    case RouteResult.Dns:
                        text = "Нет корректного ответа DNS через TUN. Повтор через 15 с.";
                        break;
                    case RouteResult.Tcp:
                        text = "DNS работает. Не удалось открыть TCP к 1.1.1.1:443. Повтор через 15 с.";
                        break;
                    case RouteResult.TlsHandshake:
                        text = "Ошибка TLS для cloudflare-dns.com. Проверьте сертификат и время на ПК.";
                        break;
                    case RouteResult.Tls:
                        text = "DNS работает. Нет подтверждения TLS для cloudflare-dns.com. Повтор через 15 с.";
                        break;
                    default:
                        text = "Не удалось проверить маршруты Windows. Повтор через 15 с.";
                        break;
                }
            }
            bool changed = Code != code || Message != text;
            Code = code;
            Message = text;
            return changed;
        }
    }
}
