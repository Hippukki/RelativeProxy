// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using static RelativeProxy.JsonData;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace RelativeProxy
{
    /// <summary>
    /// Проверенные параметры одного выхода. Данные провайдера не могут задавать DNS, маршруты или локальные службы.
    /// </summary>
    [DataContract]
    internal sealed class ServerSpec
    {
        /// <summary>
        /// Тип подключения с учётом транспорта VLESS.
        /// </summary>
        [DataMember(Name = "scheme", IsRequired = true)]
        public string Scheme { get; private set; }

        /// <summary>
        /// Адрес сервера в нормализованном виде.
        /// </summary>
        [DataMember(Name = "host", IsRequired = true)]
        public string Host { get; private set; }

        /// <summary>
        /// Номер порта сервера.
        /// </summary>
        [DataMember(Name = "port", IsRequired = true)]
        public int Port { get; private set; }

        /// <summary>
        /// Имя пользователя HTTP-прокси.
        /// </summary>
        [DataMember(Name = "username")]
        public string User { get; private set; }

        /// <summary>
        /// Пароль прокси или Hysteria2, для VLESS — идентификатор пользователя.
        /// </summary>
        [DataMember(Name = "password", IsRequired = true)]
        public string Password { get; private set; }

        /// <summary>
        /// Имя сервера TLS, если оно отличается от адреса подключения.
        /// </summary>
        [DataMember(Name = "sni")]
        public string Sni { get; private set; }

        /// <summary>
        /// Публичный ключ сервера REALITY.
        /// </summary>
        [DataMember(Name = "publicKey")]
        public string PublicKey { get; private set; }

        /// <summary>
        /// Короткий идентификатор REALITY в шестнадцатеричном виде.
        /// </summary>
        [DataMember(Name = "shortId")]
        public string ShortId { get; private set; }

        /// <summary>
        /// Выбранный провайдером профиль ClientHello для uTLS.
        /// </summary>
        [DataMember(Name = "fingerprint")]
        public string Fingerprint { get; private set; }

        /// <summary>
        /// Режим потока VLESS, например xtls-rprx-vision.
        /// </summary>
        [DataMember(Name = "flow")]
        public string Flow { get; private set; }

        /// <summary>
        /// Имя службы для транспорта gRPC.
        /// </summary>
        [DataMember(Name = "serviceName")]
        public string ServiceName { get; private set; }

        /// <summary>
        /// Пароль обфускации Salamander для Hysteria2.
        /// </summary>
        [DataMember(Name = "obfsPassword")]
        public string ObfsPassword { get; private set; }

        /// <summary>
        /// Признак HTTP CONNECT, которому требуется ограничение UDP.
        /// </summary>
        public bool IsProxy => Scheme == "http" || Scheme == "https";

        /// <summary>
        /// Краткое название протокола без реквизитов.
        /// </summary>
        public string Description => IsProxy ? Scheme.ToUpperInvariant() : Scheme == "hysteria2"
            ? "Hysteria2" : "VLESS · " + (Scheme == "vless-grpc" ? "gRPC" : "TCP") + " · REALITY";

        /// <summary>
        /// Сохранить параметры прежнего HTTP-профиля без преобразования реквизитов.
        /// </summary>
        /// <param name="profile">Ручной профиль, прошедший проверку.</param>
        public ServerSpec(Profile profile) : this(profile.Scheme, profile.Host, profile.Port, profile.Password, profile.User) { }

        /// <summary>
        /// Проверить протокол, адрес и только поддерживаемые параметры транспорта.
        /// </summary>
        /// <param name="scheme">Протокол и тип транспорта.</param>
        /// <param name="host">Имя сервера.</param>
        /// <param name="port">Номер порта службы.</param>
        /// <param name="password">Реквизиты выбранного протокола.</param>
        /// <param name="user">Логин ручного прокси.</param>
        /// <param name="sni">Имя сервера TLS, если оно отличается от адреса подключения.</param>
        /// <param name="publicKey">Публичный ключ сервера REALITY.</param>
        /// <param name="shortId">Короткий идентификатор REALITY в шестнадцатеричном виде.</param>
        /// <param name="fingerprint">Выбранный провайдером профиль ClientHello для uTLS.</param>
        /// <param name="flow">Режим потока VLESS, например xtls-rprx-vision.</param>
        /// <param name="serviceName">Имя службы для транспорта gRPC.</param>
        /// <param name="obfsPassword">Пароль обфускации Salamander для Hysteria2.</param>
        public ServerSpec(string scheme, string host, int port, string password, string user = null,
            string sni = null, string publicKey = null, string shortId = null, string fingerprint = null,
            string flow = null, string serviceName = null, string obfsPassword = null)
        {
            Scheme = scheme;
            Host = Profile.NormalizeHost(host);
            Port = port;
            Password = password;
            User = user;
            Sni = string.IsNullOrEmpty(sni) ? null : Profile.NormalizeHost(sni);
            PublicKey = publicKey;
            ShortId = shortId;
            Fingerprint = fingerprint;
            Flow = flow;
            ServiceName = serviceName;
            ObfsPassword = obfsPassword;
            Validate();
        }

        /// <summary>
        /// Сопоставить фактические параметры подключения независимо от названия, источника и избранного.
        /// </summary>
        /// <param name="other">Параметры профиля, для которого получен замер.</param>
        /// <returns>Истина, если замер относится к этому же серверу и той же учётной записи.</returns>
        public bool SameConnection(ServerSpec other)
        {
            if (other == null || Scheme != other.Scheme || Host != other.Host || Port != other.Port)
                return false;
            if (User != other.User || Password != other.Password || ObfsPassword != other.ObfsPassword)
                return false;
            return Sni == other.Sni && PublicKey == other.PublicKey && ShortId == other.ShortId &&
                Fingerprint == other.Fingerprint && Flow == other.Flow && ServiceName == other.ServiceName;
        }

        /// <summary>
        /// Повторить проверку после чтения из пакета и в сетевом процессе.
        /// </summary>
        public void Validate()
        {
            if (Port < 1 || Port > 65535 || Profile.NormalizeHost(Host) != Host || !ValidText(Password, 768) ||
                (Sni != null && Profile.NormalizeHost(Sni) != Sni))
                throw new InvalidDataException("Server");
            if (IsProxy)
            {
                Proxy();
                return;
            }
            if (Scheme == "hysteria2")
            {
                if (ObfsPassword != null && !ValidText(ObfsPassword, 512))
                    throw new InvalidDataException("Obfuscation");
                return;
            }
            if (Scheme != "vless-tcp" && Scheme != "vless-grpc")
                throw new InvalidDataException("Transport");
            if (!Guid.TryParseExact(Password, "D", out _) || string.IsNullOrEmpty(Sni) ||
                !Regex.IsMatch(PublicKey ?? "", @"\A[A-Za-z0-9_-]{43}\z") ||
                !Regex.IsMatch(ShortId ?? "", @"\A(?:[0-9a-fA-F]{2}){0,8}\z") ||
                !ValidText(Fingerprint, 40) ||
                !Regex.IsMatch(Fingerprint, @"\A(?:chrome|firefox|edge|safari|360|qq|ios|android|random|randomized)\z") ||
                (!string.IsNullOrEmpty(Flow) && (Scheme != "vless-tcp" || Flow != "xtls-rprx-vision")) ||
                (Scheme == "vless-grpc" && !ValidText(ServiceName, 512)))
                throw new InvalidDataException("REALITY");
        }

        /// <summary>
        /// Проверить непустое значение, длину и отсутствие управляющих символов.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <param name="max">Максимальная длина в символах.</param>
        /// <returns>Истина для допустимого значения.</returns>
        static bool ValidText(string value, int max) =>
            !string.IsNullOrEmpty(value) && value.Length <= max && !value.Any(char.IsControl);

        /// <summary>
        /// Восстановить прежнюю проверяемую модель HTTP или HTTPS.
        /// </summary>
        /// <returns>Проверенный профиль HTTP или HTTPS.</returns>
        public Profile Proxy() =>
            new Profile(Scheme, Host, Port.ToString(System.Globalization.CultureInfo.InvariantCulture), User, Password);

        /// <summary>
        /// Собрать исходящее подключение, не допуская подстановки произвольного JSON.
        /// </summary>
        /// <param name="tag">Метка подключения внутри конфигурации.</param>
        /// <returns>Параметры одного выхода sing-box.</returns>
        public JsonObject Outbound(string tag)
        {
            Validate();
            JsonObject result;
            if (IsProxy)
                result = TunnelConfig.HttpOutbound(tag, Proxy(), Host);
            else
            {
                var tls = Obj("enabled", true, "server_name", Sni ?? Host);
                var hy = Scheme == "hysteria2";
                result = Obj("type", hy ? "hysteria2" : "vless", "tag", tag,
                    "server", Host, "server_port", Port, "tls", tls, "connect_timeout", "12s");
                if (hy)
                {
                    result.Add("password", Password);
                    if (ObfsPassword != null)
                        result.Add("obfs", Obj("type", "salamander", "password", ObfsPassword));
                }
                else
                {
                    result.Add("uuid", Password);
                    tls.Add("utls", Obj("enabled", true, "fingerprint", Fingerprint));
                    tls.Add("reality", Obj("enabled", true, "public_key", PublicKey, "short_id", ShortId ?? ""));
                    if (!string.IsNullOrEmpty(Flow))
                        result.Add("flow", Flow);
                    if (Scheme == "vless-grpc")
                        result.Add("transport", Obj("type", "grpc", "service_name", ServiceName));
                }
            }
            if (!IPAddress.TryParse(Host, out _))
                result.Add("domain_resolver", "bootstrap");
            return result;
        }
    }
}
