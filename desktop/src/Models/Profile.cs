// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Проверенные параметры подключения к прокси.
    /// </summary>
    internal sealed class Profile
    {
        /// <summary>
        /// Протокол соединения с прокси.
        /// </summary>
        public readonly string Scheme;

        /// <summary>
        /// Нормализованное имя сервера или IP-адрес.
        /// </summary>
        public readonly string Host;

        /// <summary>
        /// Имя пользователя прокси.
        /// </summary>
        public readonly string User;

        /// <summary>
        /// Пароль для авторизации на прокси.
        /// </summary>
        public readonly string Password;

        /// <summary>
        /// TCP-порт сервера.
        /// </summary>
        public readonly int Port;

        /// <summary>
        /// Адрес прокси с протоколом и портом без данных входа.
        /// </summary>
        public string Address
        {
            get
            {
                return Scheme + "://" + (Host.Contains(":") ? "[" + Host + "]" : Host) + ":" + Port;
            }
        }

        /// <summary>
        /// Проверить и сохранить параметры подключения.
        /// </summary>
        /// <param name="scheme">Протокол HTTP или HTTPS в нижнем регистре.</param>
        /// <param name="host">Имя сервера или IP-адрес.</param>
        /// <param name="port">Номер порта в десятичной записи.</param>
        /// <param name="user">Логин без двоеточия.</param>
        /// <param name="pass">Пароль без управляющих символов.</param>
        /// <exception cref="DisplayError">Недопустимый протокол, адрес, порт или данные входа.</exception>
        public Profile(string scheme, string host, string port, string user, string pass)
        {
            if (scheme != "http" && scheme != "https")
                throw new DisplayError("Выберите HTTP или HTTPS.", EventId.InvalidProfile);
            host = NormalizeHost(host);
            if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int portNumber) ||
                portNumber < 1 || portNumber > 65535)
                throw new DisplayError("Порт должен быть от 1 до 65535.", EventId.InvalidProfile);
            ValidateCredentials(user, pass);
            Scheme = scheme;
            Host = host;
            Port = portNumber;
            User = user;
            Password = pass;
        }

        /// <summary>
        /// Привести адрес прокси к форме для подключения.
        /// </summary>
        /// <param name="host">Адрес без протокола и порта.</param>
        /// <returns>Канонический IP-адрес или домен в ASCII.</returns>
        internal static string NormalizeHost(string host)
        {
            host = (host ?? "").Trim();
            if (host.StartsWith("[") && host.EndsWith("]") && host.Contains(":"))
                host = host.Substring(1, host.Length - 2);
            if (host.Length == 0 || host.Length > 253 || host.IndexOfAny(new[] { '/', '@', '#', '?', '%', '\\' }) >= 0 ||
                host.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
                throw BadHost();
            if (IPAddress.TryParse(host, out var ip))
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() != host)
                    throw BadHost();
                if (ip.IsIPv4MappedToIPv6)
                    ip = ip.MapToIPv4();
                if (!Allowed(ip))
                    throw BadHost();
                return ip.ToString();
            }

            var name = DnsName.Normalize(host);
            if (name == null || name == "localhost" || name.All(character => char.IsDigit(character) || character == '.'))
                throw BadHost();
            return name;
        }

        /// <summary>
        /// Проверить длину и допустимые символы данных входа.
        /// </summary>
        /// <param name="user">Имя пользователя.</param>
        /// <param name="pass">Пароль прокси.</param>
        static void ValidateCredentials(string user, string pass)
        {
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(pass) || user.Contains(":") ||
                user.Any(char.IsControl) || pass.Any(char.IsControl) || user.Length > 256 || pass.Length > 768)
                throw new DisplayError("Проверьте логин и пароль. В логине нельзя использовать двоеточие.", EventId.InvalidProfile);
        }

        /// <summary>
        /// Подготовить подсказку о формате адреса прокси.
        /// </summary>
        /// <returns>Ошибка проверки профиля.</returns>
        static DisplayError BadHost()
        {
            return new DisplayError("Введите IP или домен прокси без протокола, порта и пути. Локальный адрес не поддерживается.",
                EventId.InvalidProfile);
        }

        /// <summary>
        /// Проверить пригодность IP-адреса для прокси.
        /// </summary>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <returns>Истина для адреса, разрешённого политикой клиента.</returns>
        public static bool Allowed(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv4MappedToIPv6)
                return false;
            byte[] bytes = ip.GetAddressBytes();
            if (bytes.Length == 4)
                return bytes[0] != 0 && bytes[0] < 224 && !(bytes[0] == 169 && bytes[1] == 254) &&
                !(bytes[0] == 172 && bytes[1] == 30 && bytes[2] == 217 && bytes[3] < 4);
            return ip.ScopeId == 0 && !ip.ToString().StartsWith("fd8a:f279:64be:", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Выбрать адрес прокси перед установкой сетевой блокировки.
        /// </summary>
        /// <returns>Зафиксированный на сеанс IP-адрес с предпочтением IPv4.</returns>
        /// <exception cref="DisplayError">Не удалось получить подходящий IP-адрес за отведённое время.</exception>
        public IPAddress Resolve()
        {
            IPAddress ip;
            if (IPAddress.TryParse(Host, out ip))
                return ip;
            try
            {
                var job = Dns.GetHostAddressesAsync(Host);
                if (job.Wait(9000))
                {
                    ip = job.Result.Where(Allowed)
                        .OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                        .FirstOrDefault();
                    if (ip != null)
                        return ip;
                }
            }
            catch (Exception) { }
            throw new DisplayError("Не удалось определить IP прокси. Проверьте имя или укажите адрес вручную.",
                EventId.ProxyResolutionFailed);
        }

        /// <summary>
        /// Упаковать профиль для защищённого хранилища или канала.
        /// </summary>
        /// <returns>Буфер с данными входа, который вызывающий код очищает после использования.</returns>
        public byte[] Encode()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Scheme);
                writer.Write(Host);
                writer.Write(Port.ToString(CultureInfo.InvariantCulture));
                writer.Write(User);
                writer.Write(Password);
                return stream.ToArray();
            }
        }

        /// <summary>
        /// Прочитать и проверить упакованный профиль.
        /// </summary>
        /// <param name="data">Бинарные данные профиля.</param>
        /// <returns>Восстановленные параметры подключения.</returns>
        public static Profile Decode(byte[] data)
        {
            if (data.Length > 6000)
                throw new InvalidDataException();
            using (var stream = new MemoryStream(data))
            using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var profile = new Profile(reader.ReadString(), reader.ReadString(), reader.ReadString(),
                    reader.ReadString(), reader.ReadString());
                if (stream.Position != stream.Length)
                    throw new InvalidDataException();
                return profile;
            }
        }
    }
}
