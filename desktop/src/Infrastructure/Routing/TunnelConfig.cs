// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.IO;
using System.Net;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <summary>
    /// Сборщик конфигурации sing-box для Windows.
    /// </summary>
    internal static partial class TunnelConfig
    {
        /// <summary>
        /// Имя виртуального адаптера Windows.
        /// </summary>
        public const string Adapter = "RelativeProxy";

        /// <summary>
        /// Локальный IPv4-адрес туннеля.
        /// </summary>
        public const string V4 = "172.30.217.1";

        /// <summary>
        /// Локальный IPv6-адрес туннеля.
        /// </summary>
        public const string V6 = "fd8a:f279:64be::1";

        /// <summary>
        /// Виртуальный адрес DNS в туннеле.
        /// </summary>
        public const string Dns = "172.30.217.2";

        /// <summary>
        /// Адрес удалённого DNS и проверки выхода.
        /// </summary>
        public const string Resolver = "1.1.1.1";

        /// <summary>
        /// Имя сервера для проверки сертификата DNS.
        /// </summary>
        public const string ResolverName = "cloudflare-dns.com";

        /// <summary>
        /// Метка выхода через прокси.
        /// </summary>
        const string ProxyOutbound = "upstream";

        /// <summary>
        /// Метка прямого выхода.
        /// </summary>
        const string DirectOutbound = "direct";

        /// <summary>
        /// Сформировать конфигурацию ядра для подключения.
        /// </summary>
        /// <param name="profile">Проверенный профиль.</param>
        /// <param name="proxyAddress">Фиксированный IP-адрес сервера.</param>
        /// <param name="plan">Правила или <see langword="null"/> для полного туннеля.</param>
        /// <param name="adapterName">Свободное имя TUN, выбранное перед запуском.</param>
        /// <returns>JSON в UTF-8 с данными входа для стандартного ввода ядра.</returns>
        public static byte[] Build(Profile profile, IPAddress proxyAddress, TrafficPlan plan = null,
            string adapterName = Adapter)
        {
            if (!Profile.Allowed(proxyAddress))
                throw new InvalidDataException("Proxy address");
            plan = plan ?? TrafficPlan.All;
            var inbound = TunInbound(adapterName);
            var upstream = HttpOutbound(ProxyOutbound, profile, proxyAddress.ToString());
            var resolver = ResolverFor("remote", ProxyOutbound);

            var outbounds = plan.Split
                ? new[] { upstream, Obj("type", "direct", "tag", DirectOutbound, "domain_resolver", "remote") }
                : new[] { upstream };
            return JsonData.Encode(Obj("log", Obj("level", "info", "timestamp", false),
                "inbounds", new[] { inbound }, "outbounds", outbounds,
                "dns", BuildDns(resolver, plan), "route", plan.Split ? SplitRoutes(plan) : FullRoutes()));
        }

        /// <summary>
        /// Сформировать вход виртуального сетевого адаптера Windows.
        /// </summary>
        /// <param name="adapterName">Имя интерфейса этого сеанса.</param>
        /// <returns>Настройки виртуального адаптера.</returns>
        static JsonObject TunInbound(string adapterName) => Obj("type", "tun", "tag", "tun-in",
            "interface_name", adapterName, "mtu", 1400,
            "address", new[] { V4 + "/30", V6 + "/126" }, "stack", "gvisor", "auto_route", true,
            "strict_route", true, "dns_mode", "hijack");

        /// <summary>
        /// Сохранить имя для проверки сертификата при подключении к выбранному адресу.
        /// </summary>
        /// <param name="tag">Метка в конфигурации ядра.</param>
        /// <param name="profile">Параметры подключения.</param>
        /// <param name="address">IP-адрес или имя сервера.</param>
        /// <returns>Конфигурация HTTP CONNECT.</returns>
        internal static JsonObject HttpOutbound(string tag, Profile profile, string address)
        {
            var upstream = Obj("type", "http", "tag", tag, "server", address, "server_port", profile.Port,
                "username", profile.User, "password", profile.Password, "connect_timeout", "12s");
            if (profile.Scheme == "https")
                upstream.Add("tls", Obj("enabled", true, "server_name", profile.Host));
            return upstream;
        }

        /// <summary>
        /// Сформировать правило перехвата DNS.
        /// </summary>
        /// <returns>Правило для TCP и UDP на порту 53.</returns>
        static JsonObject DnsRule() =>
            Obj("network", new[] { "udp", "tcp" }, "port", 53, "action", "hijack-dns");

        /// <summary>
        /// Направить весь поддерживаемый трафик через прокси.
        /// </summary>
        /// <returns>Правила полного туннеля.</returns>
        static JsonObject FullRoutes()
        {
            var rules = new[]
            {
                DnsRule(),
                Obj("network", new[] { "udp", "icmp" }, "action", "reject", "method", "default", "no_drop", true)
            };
            return Obj("auto_detect_interface", true, "rules", rules, "final", ProxyOutbound);
        }
    }
}
