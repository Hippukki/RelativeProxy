// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Net;

namespace RelativeProxy
{
    /// <summary>
    /// Проверенные сведения о внешнем адресе и стране выхода.
    /// </summary>
    internal sealed class ExitInfo
    {
        /// <summary>
        /// Нормализованный внешний IP-адрес.
        /// </summary>
        public readonly string Address;

        /// <summary>
        /// Распознанный код страны или <see langword="null"/>.
        /// </summary>
        public readonly string Country;

        /// <summary>
        /// Сохранить сведения о выходе.
        /// </summary>
        /// <param name="address">Проверенный IP-адрес.</param>
        /// <param name="country">Код страны при наличии.</param>
        ExitInfo(string address, string country)
        {
            Address = address;
            Country = country;
        }

        /// <summary>
        /// Подготовить сведения для канала сеанса.
        /// </summary>
        /// <returns>Адрес и код страны через запятую.</returns>
        public string Encode()
        {
            return Address + "," + Country;
        }

        /// <summary>
        /// Прочитать сообщение сетевого процесса.
        /// </summary>
        /// <param name="payload">Поля адреса и страны.</param>
        /// <returns>Сведения о выходе или <see langword="null"/> при ошибке.</returns>
        public static ExitInfo Decode(string payload)
        {
            if (string.IsNullOrEmpty(payload) || payload.Length > 48)
                return null;
            var parts = payload.Split(',');
            return parts.Length == 2 ? Create(parts[0], parts[1]) : null;
        }

        /// <summary>
        /// Проверить допустимость адреса и кода страны.
        /// </summary>
        /// <param name="raw">Строка IP-адреса.</param>
        /// <param name="location">Код страны сервиса.</param>
        /// <returns>Проверенные данные или <see langword="null"/> для неподходящего адреса.</returns>
        static ExitInfo Create(string raw, string location)
        {
            IPAddress ip;
            if (string.IsNullOrEmpty(raw) || raw.Length > 45 || raw.IndexOf('%') >= 0 ||
               !IPAddress.TryParse(raw, out ip) || !Profile.Allowed(ip))
                return null;
            if (!IsExitAddress(ip, raw))
                return null;
            string code = location != null && location.Length == 2 ? location.ToUpperInvariant() : null;
            return new ExitInfo(ip.ToString(), Countries.Name(code) != null ? code : null);
        }

        /// <summary>
        /// Отсеять локальные и общие адреса при чтении внешнего IP.
        /// </summary>
        /// <param name="ip">Проверенный IP-адрес.</param>
        /// <param name="raw">Исходная запись адреса в ответе.</param>
        /// <returns>Истина для допустимого адреса выхода.</returns>
        static bool IsExitAddress(IPAddress ip, string raw)
        {
            var bytes = ip.GetAddressBytes();
            if (bytes.Length != 4)
                return (bytes[0] & 0xe0) == 0x20;

            bool privateNetwork = bytes[0] == 10 ||
                (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168);
            bool carrierNetwork = bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
            return !privateNetwork && !carrierNetwork && ip.ToString() == raw;
        }

        /// <summary>
        /// Разобрать ответ сервиса проверки IP.
        /// </summary>
        /// <param name="body">Текст ответа с полями ip и loc.</param>
        /// <returns>Сведения о выходе либо <see langword="null"/> при неоднозначном ответе.</returns>
        internal static ExitInfo Parse(string body)
        {
            if (string.IsNullOrEmpty(body) || body.Length > 4096)
                return null;
            string ip = null, loc = null;
            foreach (string raw in body.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("ip=", StringComparison.Ordinal))
                {
                    if (ip != null)
                        return null;
                    ip = line.Substring(3);
                }
                else if (line.StartsWith("loc=", StringComparison.Ordinal))
                {
                    if (loc != null)
                        return null;
                    loc = line.Substring(4);
                }
            }
            return Create(ip, loc);
        }
    }
}
