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
        [DataMember(Name = "scheme", IsRequired = true)] public string Scheme { get; private set; }
        [DataMember(Name = "host", IsRequired = true)] public string Host { get; private set; }
        [DataMember(Name = "port", IsRequired = true)] public int Port { get; private set; }
        [DataMember(Name = "username")] public string User { get; private set; }
        [DataMember(Name = "password", IsRequired = true)] public string Password { get; private set; }
        [DataMember(Name = "sni")] public string Sni { get; private set; }
        [DataMember(Name = "publicKey")] public string PublicKey { get; private set; }
        [DataMember(Name = "shortId")] public string ShortId { get; private set; }
        [DataMember(Name = "fingerprint")] public string Fingerprint { get; private set; }
        [DataMember(Name = "flow")] public string Flow { get; private set; }
        [DataMember(Name = "serviceName")] public string ServiceName { get; private set; }
        [DataMember(Name = "obfsPassword")] public string ObfsPassword { get; private set; }

        /// <summary>Признак HTTP CONNECT, которому требуется ограничение UDP.</summary>
        public bool IsProxy => Scheme == "http" || Scheme == "https";

        /// <summary>Краткое название протокола без реквизитов.</summary>
        public string Description => IsProxy ? Scheme.ToUpperInvariant() : Scheme == "hysteria2"
            ? "Hysteria2" : "VLESS · " + (Scheme == "vless-grpc" ? "gRPC" : "TCP") + " · REALITY";

        /// <summary>Сохранить параметры прежнего HTTP-профиля без преобразования реквизитов.</summary>
        public ServerSpec(Profile p) : this(p.Scheme, p.Host, p.Port, p.Password, p.User) { }

        /// <summary>Проверить протокол, адрес и только поддерживаемые параметры транспорта.</summary>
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

        /// <summary>Повторить проверку после чтения из пакета и в сетевом процессе.</summary>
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
                !Regex.IsMatch(Fingerprint, @"\A[a-z0-9_]+\z") ||
                (!string.IsNullOrEmpty(Flow) && (Scheme != "vless-tcp" || Flow != "xtls-rprx-vision")) ||
                (Scheme == "vless-grpc" && !ValidText(ServiceName, 512)))
                throw new InvalidDataException("REALITY");
        }

        static bool ValidText(string value, int max) =>
            !string.IsNullOrEmpty(value) && value.Length <= max && !value.Any(char.IsControl);

        /// <summary>Восстановить прежнюю проверяемую модель HTTP или HTTPS.</summary>
        public Profile Proxy() => new Profile(Scheme, Host, Port.ToString(System.Globalization.CultureInfo.InvariantCulture), User, Password);

        /// <summary>Собрать исходящее подключение, не допуская подстановки произвольного JSON.</summary>
        /// <param name="tag">Метка подключения внутри конфигурации.</param>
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
