// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RelativeProxy
{
    /// <summary>
    /// Разбор списков ссылок, Base64 и JSON без применения произвольных настроек из сети.
    /// </summary>
    internal static partial class SubscriptionParser
    {
        /// <summary>
        /// Верхняя граница ответа в байтах, включая распакованное содержимое.
        /// </summary>
        public const int MaxBytes = 4 * 1024 * 1024;

        /// <summary>
        /// Пропущенная запись неизвестного формата.
        /// </summary>
        const string Damaged = "Неполная или повреждённая запись.";

        /// <summary>
        /// Отдельное пояснение для распространённого неподдерживаемого транспорта.
        /// </summary>
        const string XHttp = "Транспорт XHTTP не поддерживается ядром 1.14.10.";

        /// <summary>
        /// Разобрать ответ независимо от пользовательского профиля и активного подключения.
        /// </summary>
        /// <param name="content">Тело ответа подписки в UTF-8.</param>
        /// <param name="usage">Значение заголовка subscription-userinfo или отсутствие данных.</param>
        /// <returns>Предварительный список с причинами пропусков.</returns>
        public static SubscriptionPreview Parse(string content, string usage = null)
        {
            var result = new SubscriptionPreview();
            if (content == null || Encoding.UTF8.GetByteCount(content) > MaxBytes)
                throw new DisplayError("Ответ поставщика слишком большой.");
            string text = content.Trim().TrimStart('\uFEFF').Trim();
            if (!text.Contains("://") && text.IndexOfAny(new[] { '[', '{', '#' }) < 0 && text.Length != 0)
            {
                try
                {
                    string encoded = string.Concat(text.Where(character => !char.IsWhiteSpace(character)))
                        .Replace('-', '+').Replace('_', '/');
                    text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(
                        encoded.PadRight((encoded.Length + 3) / 4 * 4, '='))).Trim().TrimStart('\uFEFF').Trim();
                }
                catch (Exception error) when (error is FormatException || error is DecoderFallbackException)
                {
                    throw new DisplayError("Ответ не распознан. Попросите у поставщика обычную ссылку подписки.");
                }
            }
            if (text.StartsWith("[") || text.StartsWith("{"))
                ReadJson(result, text);
            else
                using (var input = new StringReader(text))
                {
                    string raw;
                    while ((raw = input.ReadLine()) != null)
                    {
                        var line = raw.Trim();
                        if (line.Length == 0)
                            continue;
                        if (line.StartsWith("#"))
                        {
                            if (line.StartsWith("#subscription-userinfo:", StringComparison.OrdinalIgnoreCase))
                                result.ReadUsage(line.Substring(line.IndexOf(':') + 1));
                            continue;
                        }
                        if (line.StartsWith("{") || line.StartsWith("["))
                            ReadJson(result, line);
                        else
                            result.Add(TryRead(() => Link(line)));
                    }
                }
            result.ReadUsage(usage);
            return result;
        }

        /// <summary>
        /// Отклонить одну неверную запись без передачи текста исключения в журнал.
        /// </summary>
        /// <param name="parse">Функция проверки одной записи.</param>
        /// <returns>Результат проверки записи.</returns>
        static ImportItem TryRead(Func<ImportItem> parse)
        {
            try
            { return parse(); }
            catch (Exception error) when (error is ArgumentException || error is InvalidDataException || error is FormatException ||
                error is DisplayError || error is OverflowException || error is JsonException || error is InvalidOperationException)
            {
                return Skip(Damaged, true);
            }
        }

        /// <summary>
        /// Создать пропущенную запись без сохранения исходной ссылки.
        /// </summary>
        /// <param name="reason">Безопасная причина пропуска записи.</param>
        /// <param name="damaged">Признак неполного ответа.</param>
        /// <returns>Запись без параметров подключения.</returns>
        static ImportItem Skip(string reason, bool damaged = false) =>
            new ImportItem(null, null, null, null, reason, damaged);

        /// <summary>
        /// Прочитать строку подключения, сохраняя специальные символы паролей.
        /// </summary>
        /// <param name="line">Одна ссылка на сервер.</param>
        /// <returns>Проверенная строка списка серверов.</returns>
        static ImportItem Link(string line)
        {
            if (line.Length > 16384 || line.Any(char.IsControl) || !Uri.TryCreate(line, UriKind.Absolute, out var uri))
                return Skip(Damaged, true);
            bool vless = uri.Scheme == "vless";
            bool hy = uri.Scheme == "hy2" || uri.Scheme == "hysteria2";
            if (!hy && !vless)
                return Skip("Протокол этой записи не поддерживается.");
            string name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
            if (string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath.Trim('/').Length != 0)
                return Skip(Damaged, true);
            string auth = Uri.UnescapeDataString(uri.UserInfo);
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in uri.Query.TrimStart('?').Split('&'))
            {
                if (part.Length == 0)
                    continue;
                int at = part.IndexOf('=');
                if (at <= 0)
                    return Skip(Damaged, true);
                fields.Add(Uri.UnescapeDataString(part.Substring(0, at)), Uri.UnescapeDataString(part.Substring(at + 1)));
            }
            string Get(string key) => fields.TryGetValue(key, out var value) ? value : null;
            var scheme = hy ? "hysteria2" : "vless";
            return ParseSpec(scheme, name, Get("country"), null, uri.Host, uri.Port < 0 ? 443 : uri.Port, auth, Get);
        }

        /// <summary>
        /// Применить одинаковые проверки транспорта к записям URI и JSON.
        /// </summary>
        /// <param name="scheme">Поддерживаемый тип подключения.</param>
        /// <param name="name">Название элемента.</param>
        /// <param name="country">Двухбуквенный код, если он указан поставщиком.</param>
        /// <param name="externalId">Идентификатор узла у поставщика.</param>
        /// <param name="host">Имя сервера.</param>
        /// <param name="port">Номер порта службы.</param>
        /// <param name="auth">Реквизиты доступа к выходу.</param>
        /// <param name="field">Получение значения параметра по имени.</param>
        /// <returns>Доступное подключение или причина несовместимости.</returns>
        static ImportItem ParseSpec(string scheme, string name, string country, string externalId, string host,
            int port, string auth, Func<string, string> field)
        {
            bool Set(string key) => !string.IsNullOrEmpty(field(key));
            bool Unsafe(string key) =>
                Set(key) && field(key) != "0" && !string.Equals(field(key), "false", StringComparison.OrdinalIgnoreCase);
            var transport = (field("type") ?? "tcp").ToLowerInvariant();
            if (transport == "xhttp" || transport == "splithttp")
                return new ImportItem(name, country, null, null, XHttp);
            if (Unsafe("insecure") || Unsafe("allowInsecure") || Set("pinSHA256") || Set("peerCert") || Set("ech"))
                return Skip("Запись требует неподдерживаемых параметров проверки TLS.");
            ServerSpec spec;
            if (scheme == "hysteria2" || scheme == "hy2")
            {
                if (Set("obfs") && field("obfs") != "salamander")
                    return Skip("Этот тип обфускации Hysteria2 не поддерживается.");
                if (Set("obfs") != Set("obfs-password"))
                    return Skip(Damaged, true);
                if (Set("mport") || Set("ports") || Set("hopInterval"))
                    return Skip("Для Hysteria2 требуется один фиксированный порт.");
                spec = new ServerSpec("hysteria2", host, port, auth, sni: field("sni"),
                    obfsPassword: field("obfs-password"));
            }
            else if (scheme == "vless")
            {
                if (transport == "raw")
                    transport = "tcp";
                if (transport == "grpc" && field("mode") == "multi")
                    return new ImportItem(name, country, null, null, "Режим gRPC multi не поддерживается. Нужен режим gun.");
                if (transport != "tcp" && transport != "grpc" || field("security") != "reality" ||
                    Set("encryption") && field("encryption") != "none" ||
                    Set("headerType") && field("headerType") != "none" || Set("mode") && field("mode") != "gun")
                    return Skip("Поддерживаются VLESS TCP REALITY и VLESS gRPC REALITY в режиме gun.");
                spec = new ServerSpec("vless-" + transport, host, port, auth, sni: field("sni"),
                    publicKey: field("pbk"), shortId: field("sid"), fingerprint: field("fp") ?? "chrome",
                    flow: field("flow"), serviceName: field("serviceName"));
            }
            else
                return Skip("Протокол этой записи не поддерживается.");
            return new ImportItem(name, country, externalId, spec);
        }
    }
}
