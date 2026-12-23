// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Результат проверки региона по адресу выхода.
    /// </summary>
    internal sealed class RegionData
    {
        /// <summary>
        /// Результат при недоступных или некорректных данных.
        /// </summary>
        public static readonly RegionData Failed = new RegionData(RegionWire.Failed);

        /// <summary>
        /// Результат при расхождении адреса или страны.
        /// </summary>
        public static readonly RegionData Mismatch = new RegionData(RegionWire.Mismatch);

        /// <summary>
        /// Проверенный код страны.
        /// </summary>
        public readonly string Country;

        /// <summary>
        /// Проверенное имя часового пояса.
        /// </summary>
        public readonly string Zone;

        /// <summary>
        /// Сообщение для Chrome при неудачной проверке.
        /// </summary>
        readonly string failurePacket;

        /// <summary>
        /// Широта в градусах.
        /// </summary>
        readonly double latitude;

        /// <summary>
        /// Долгота в градусах.
        /// </summary>
        readonly double longitude;

        /// <summary>
        /// Радиус точности в метрах.
        /// </summary>
        readonly int accuracyMetres;

        /// <summary>
        /// Признак успешной проверки региона.
        /// </summary>
        public bool Ready => Zone != null;

        /// <summary>
        /// Сообщение региона для полного туннеля.
        /// </summary>
        public string Packet => PacketFor(TrafficPlan.All);

        /// <summary>
        /// Создать результат неудачной проверки.
        /// </summary>
        /// <param name="failurePacket">Сообщение о причине ошибки.</param>
        RegionData(string failurePacket)
        {
            this.failurePacket = failurePacket;
        }

        /// <summary>
        /// Сохранить проверенные параметры региона.
        /// </summary>
        /// <param name="data">Ответ GeoJS.</param>
        /// <param name="latitude">Широта в градусах.</param>
        /// <param name="longitude">Долгота в градусах.</param>
        /// <param name="accuracyMetres">Радиус точности в метрах.</param>
        RegionData(RegionReply data, double latitude, double longitude, int accuracyMetres)
        {
            Country = data.Country;
            Zone = data.Zone;
            this.latitude = latitude;
            this.longitude = longitude;
            this.accuracyMetres = accuracyMetres;
        }

        /// <summary>
        /// Подготовить сообщение региона с учётом правил Chrome.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <returns>JSON с состоянием и областью применения региона без IP и данных профиля.</returns>
        public string PacketFor(TrafficPlan plan)
        {
            if (!Ready)
                return failurePacket;
            if (!plan.BrowserUsed)
                return RegionWire.Direct;

            string scope = "\"state\":\"ready\"";
            if (plan.UseDomainRules)
            {
                var domains = plan.Domains
                    .Select(rule => "\"" + (rule.Proxy ? "+" : "-") + rule.Name + "\"");
                scope = "\"state\":\"scoped\",\"defaultProxy\":" + (plan.BrowserDefault ? "true" : "false") +
                    ",\"domains\":[" + string.Join(",", domains) + "]";
            }

            return string.Format(CultureInfo.InvariantCulture,
                "{{{0},\"country\":\"{1}\",\"zone\":\"{2}\",\"latitude\":{3:R},\"longitude\":{4:R},\"accuracy\":{5}}}",
                scope, Country, Zone, latitude, longitude, accuracyMetres);
        }

        /// <summary>
        /// Проверить формат и диапазон координаты.
        /// </summary>
        /// <param name="raw">Исходная строка.</param>
        /// <param name="max">Максимальный модуль координаты.</param>
        /// <param name="value">Результат разбора в градусах.</param>
        /// <returns>Истина при допустимой координате.</returns>
        static bool Coordinate(string raw, double max, out double value)
        {
            return double.TryParse(raw, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= max;
        }

        /// <summary>
        /// Сверить ответ GeoJS с подтверждённым выходом.
        /// </summary>
        /// <param name="body">Ответ сервиса в кодировке UTF-8.</param>
        /// <param name="expected">Ожидаемый выход.</param>
        /// <returns>Проверенный регион либо признак ошибки или расхождения.</returns>
        public static RegionData Parse(byte[] body, ExitInfo expected)
        {
            if (body == null || expected == null || body.Length < 2 || body.Length > 4096)
                return Failed;
            try
            {
                RegionReply data;
                using (var stream = new MemoryStream(body, false))
                    data = (RegionReply)new DataContractJsonSerializer(typeof(RegionReply)).ReadObject(stream);
                return Validate(data, expected);
            }
            catch (Exception) { return Failed; }
        }

        /// <summary>
        /// Проверить поля региона и согласованность с адресом выхода.
        /// </summary>
        /// <param name="data">Разобранный ответ GeoJS.</param>
        /// <param name="expected">Подтверждённые сведения о выходе.</param>
        /// <returns>Регион, признак несовпадения или ошибка формата.</returns>
        static RegionData Validate(RegionReply data, ExitInfo expected)
        {
            if (data == null || string.IsNullOrEmpty(data.Ip) || Countries.Name(data.Country) == null)
                return Failed;
            if (!IPAddress.TryParse(data.Ip, out var ip) || ip.ToString() != expected.Address ||
                (expected.Country != null && data.Country != expected.Country))
                return Mismatch;
            if (string.IsNullOrEmpty(data.Zone) || data.Zone.Length > 80 ||
                !Regex.IsMatch(data.Zone, @"\A(?:UTC|[A-Za-z_]+(?:/[A-Za-z0-9_+-]+)+)\z"))
                return Failed;
            if (!Coordinate(data.Latitude, 90, out double lat) || !Coordinate(data.Longitude, 180, out double lon))
                return Failed;
            double accuracy = data.Accuracy.GetValueOrDefault();
            int metres = accuracy > 0 && accuracy <= 20038 ? Math.Max(1, (int)Math.Round(accuracy * 1000)) : 50000;
            return new RegionData(data, lat, lon, metres);
        }

        /// <summary>
        /// Запросить регион через проверенный интерфейс.
        /// </summary>
        /// <param name="expected">Ожидаемый выход.</param>
        /// <param name="tunnel">Идентификатор интерфейса TUN.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Результат проверки ответа сервиса.</returns>
        public static RegionData Fetch(ExitInfo expected, ulong tunnel, CancellationToken cancel)
        {
            var url = new Uri("https://get.geojs.io/v1/ip/geo.json");
            cancel.ThrowIfCancellationRequested();
            if (tunnel == 0 || RouteCheck.InterfaceFor(TunnelConfig.Dns) != tunnel ||
                RouteCheck.InterfaceFor(TunnelConfig.Resolver) != tunnel)
                return Failed;
            var bytes = ExitLookup.Request(url, url.Host, IPAddress.Parse(TunnelConfig.V4), "application/json",
                address => address.AddressFamily == AddressFamily.InterNetwork &&
                    Profile.Allowed(address) && RouteCheck.InterfaceFor(address.ToString()) == tunnel, cancel);
            cancel.ThrowIfCancellationRequested();
            if (RouteCheck.InterfaceFor(TunnelConfig.Resolver) != tunnel)
                return Failed;
            return Parse(bytes, expected);
        }
    }
}
