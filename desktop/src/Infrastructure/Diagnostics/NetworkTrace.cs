// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Обработчик диагностических сообщений sing-box в сетевом процессе.
    /// </summary>
    /// <remarks>События связываются по номеру соединения. Исходные строки ядра не передаются в журнал.</remarks>
    internal sealed class NetworkTrace
    {
        /// <summary>
        /// Предельное число записей в очереди и соединений в памяти.
        /// </summary>
        const int Capacity = 4096;

        /// <summary>
        /// Единый формат чисел и времени.
        /// </summary>
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// Шаблон уровня, идентификатора и возраста соединения.
        /// </summary>
        static readonly Regex Header = new Regex(
            @"^(?<level>INFO|WARN|ERROR|FATAL|PANIC)\[[^\]]{0,32}\] (?:\[(?<id>[0-9]{1,10}) (?<age>[0-9a-z.µ]{1,20})\] )?(?<body>.*)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Допустимая форма домена в журнале.
        /// </summary>
        static readonly Regex Host = new Regex(
            @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Шаблон числового кода ответа прокси.
        /// </summary>
        static readonly Regex HttpStatus = new Regex(@"\bunexpected status: ([1-5][0-9]{2})(?: |$)");

        /// <summary>
        /// Шаблон номера правила маршрутизации.
        /// </summary>
        static readonly Regex RuleIndex = new Regex(@"^router: (?:pre-)?match\[([0-9]{1,6})\]");

        /// <summary>
        /// Только первый запрос CONNECT к служебному HTTP-входу. При неверных реквизитах
        /// ядро возвращает другое сообщение, которое может содержать секрет целиком.
        /// </summary>
        static readonly Regex ProbeChallenge = new Regex(
            @"\Ainbound/http\[probe\]: process connection from 127\.0\.0\.1:([0-9]{1,5}): " +
            @"http: authentication failed, no Proxy-Authorization header\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// Разрешённые поля и значения сетевой записи в канале связи.
        /// </summary>
        static readonly Regex Record = new Regex(
            @"\A[0-9-]{10} [0-9:.]{12}Z (?:INFO event=ProbeChallenge count=[1-9][0-9]{0,9}|(?:ERROR|WARNING|INFO) " +
            @"event=(?:RouteRejected|DnsNameError|DnsServerFailure|DnsRefused|DnsFailure|HttpStatus|Timeout|Reset|" +
            @"Refused|Unreachable|Certificate|Closed|MissingDnsMapping|Failed|EngineMessage|Overflow|" +
                @"TraceError|Aborted|BrokenPipe|Cancelled|TlsHandshake|Traffic|ProbeAuthFailed|" +
                @"AccessDenied|AddressInUse|AddressUnavailable|NoBuffers)" +
            @"(?: proxyAttempts=[0-9]+ directAttempts=[0-9]+(?: vpnAttempts=[0-9]+)?" +
                @" openErrors=[0-9]+ streamErrors=[0-9]+ timeouts=[0-9]+ httpErrors=[0-9]+ affectedFlows=[0-9]+)?" +
            @"(?: count=[0-9]{1,10})?(?: code=[0-9]{3})?(?: id=[0-9]{1,10})?(?: age=[0-9a-z.]{1,20})?" +
            @"(?: phase=(?:open|handshake|upload|download|read|write|resolve|transfer|setup))?" +
            @"(?: component=(?:dns|router|connection|inbound|outbound|engine))?(?: app=(?:chrome|edge|firefox|other))?" +
            @"(?: network=(?:tcp|udp))?(?: protocol=(?:http|tls|quic|dns))?(?: query=(?:A|AAAA|HTTPS|SVCB|PTR))?" +
            @"(?: route=(?:proxy|vpn|direct|reject))?" +
            @"(?: rule=[0-9]{1,6})?(?: domain=[a-z0-9.-]{1,253})?(?: source=(?:dns|sniff))?" +
            @"(?: inbound=[a-z0-9.\[\]:-]{1,263})?(?: target=[a-z0-9.\[\]:-]{1,263})?" +
            @"(?: input=(?:probe|tun))?)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Контекст соединений по идентификаторам ядра.
        /// </summary>
        readonly Dictionary<uint, NetworkFlow> flows = new Dictionary<uint, NetworkFlow>();

        /// <summary>
        /// Очередь вытеснения старых соединений.
        /// </summary>
        readonly Queue<uint> order = new Queue<uint>();

        /// <summary>
        /// Проверенные записи для отправки в интерфейс.
        /// </summary>
        readonly Queue<string> pending = new Queue<string>();

        /// <summary>
        /// Блокировка параллельного чтения потоков ядра и выгрузки событий.
        /// </summary>
        readonly object sync = new object();

        /// <summary>
        /// Число пропущенных при переполнении записей.
        /// </summary>
        int dropped;

        /// <summary>
        /// Запросы авторизации локальной проверки за текущий интервал.
        /// </summary>
        int challenges;

        /// <summary>
        /// Служебные запросы попадают в журнал одной сводкой за минуту и при остановке.
        /// </summary>
        readonly Stopwatch challengeWindow = new Stopwatch();

        /// <summary>
        /// Попытки подключения через прокси.
        /// </summary>
        long proxyAttempts;

        /// <summary>
        /// Попытки через выходы VLESS и Hysteria2 без идентификаторов профилей.
        /// </summary>
        long vpnAttempts;

        /// <summary>
        /// Попытки прямого подключения.
        /// </summary>
        long directAttempts;

        /// <summary>
        /// Сбои при открытии соединений.
        /// </summary>
        long openErrors;

        /// <summary>
        /// Сбои передачи данных.
        /// </summary>
        long streamErrors;

        /// <summary>
        /// Соединения с превышением времени ожидания.
        /// </summary>
        long timeouts;

        /// <summary>
        /// Соединения с ошибками HTTP.
        /// </summary>
        long httpErrors;

        /// <summary>
        /// Число соединений с предупреждениями или ошибками.
        /// </summary>
        long affectedFlows;

        /// <summary>
        /// Признак новых данных с последней сводки.
        /// </summary>
        bool activity;

        /// <summary>
        /// Найти контекст или создать его при первом сообщении.
        /// </summary>
        /// <param name="rawId">Идентификатор из заголовка.</param>
        /// <returns>Контекст соединения или отдельный объект для строки без номера.</returns>
        NetworkFlow Context(string rawId)
        {
            if (!uint.TryParse(rawId, NumberStyles.None, Inv, out uint id))
                return new NetworkFlow();

            if (!flows.TryGetValue(id, out var flow))
            {
                if (order.Count == Capacity)
                    flows.Remove(order.Dequeue());
                order.Enqueue(id);
                flow = new NetworkFlow();
                flows.Add(id, flow);
            }
            return flow;
        }

        /// <summary>
        /// Извлечь первое слово после маркера.
        /// </summary>
        /// <param name="text">Исходная строка.</param>
        /// <param name="prefix">Искомый маркер.</param>
        /// <returns>Значение поля или <see langword="null"/> при отсутствии маркера.</returns>
        static string WordAfter(string text, string prefix)
        {
            int start = text.IndexOf(prefix, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += prefix.Length;
            int end = text.IndexOfAny(new[] { ' ', ',', '\t' }, start);
            return end < 0 ? text.Substring(start) : text.Substring(start, end - start);
        }

        /// <summary>
        /// Проверить домен перед записью.
        /// </summary>
        /// <param name="name">Имя из сообщения ядра.</param>
        /// <returns>Допустимый домен или <see langword="null"/>.</returns>
        static string Domain(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 254)
                return null;
            name = name.TrimEnd('.').ToLowerInvariant();
            return Host.IsMatch(name) ? name : null;
        }

        /// <summary>
        /// Проверить адрес и порт назначения.
        /// </summary>
        /// <param name="value">Конечная точка из сообщения ядра.</param>
        /// <returns>Нормализованный адрес с портом или <see langword="null"/>.</returns>
        static string Endpoint(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 263)
                return null;
            int colon = value.LastIndexOf(':');
            if (colon < 1 || !ushort.TryParse(value.Substring(colon + 1), NumberStyles.None, Inv, out var port))
                return null;
            string host = value.Substring(0, colon);
            if (host.Contains("%"))
                return null;

            if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
                host = ip.GetAddressBytes().Length == 16 ? "[" + ip + "]" : ip.ToString();
            else
                host = Domain(host);

            return host == null ? null : host + ":" + port.ToString(Inv);
        }

        /// <summary>
        /// Определить браузер без сохранения пути.
        /// </summary>
        /// <param name="text">Сообщение с именем процесса.</param>
        /// <returns>Краткий код браузера или категория прочих программ.</returns>
        static string Browser(string text)
        {
            if (text.EndsWith(@"\chrome.exe", StringComparison.OrdinalIgnoreCase))
                return "chrome";
            if (text.EndsWith(@"\msedge.exe", StringComparison.OrdinalIgnoreCase))
                return "edge";
            if (text.EndsWith(@"\firefox.exe", StringComparison.OrdinalIgnoreCase))
                return "firefox";
            return "other";
        }

        /// <summary>
        /// Обновить контекст по источнику сообщения.
        /// </summary>
        /// <param name="flow">Сведения о соединении.</param>
        /// <param name="body">Текст сообщения без заголовка.</param>
        void Remember(NetworkFlow flow, string body)
        {
            if (body.StartsWith("inbound/", StringComparison.Ordinal))
            {
                if (body.StartsWith("inbound/http[probe]: ", StringComparison.Ordinal))
                    flow.Input = "probe";
                else if (body.StartsWith("inbound/tun[tun-in]: ", StringComparison.Ordinal))
                    flow.Input = "tun";
                if (body.Contains("inbound connection to ") || body.Contains("inbound packet connection to "))
                {
                    flow.Network = body.Contains("packet connection") ? "udp" : "tcp";
                    flow.Inbound = Endpoint(WordAfter(body, "connection to "));
                }
            }
            else if (body.StartsWith("router: found process path: ", StringComparison.Ordinal))
                flow.Application = Browser(body);
            else if (body.StartsWith("router: found fakeip domain: ", StringComparison.Ordinal))
            {
                flow.Domain = Domain(WordAfter(body, "domain: "));
                flow.Source = "dns";
            }
            else if (body.StartsWith("router: sniffed ", StringComparison.Ordinal))
            {
                RememberProtocol(flow, body);
            }
            else if (body.StartsWith("router: ", StringComparison.Ordinal))
            {
                RememberRule(flow, body);
            }
            else if (body.StartsWith("dns: ", StringComparison.Ordinal))
            {
                RememberDns(flow, body);
            }

            if (body.StartsWith("outbound/", StringComparison.Ordinal) ||
                body.StartsWith("connection: open ", StringComparison.Ordinal))
            {
                RememberOutbound(flow, body);
            }
        }

        /// <summary>
        /// Запомнить распознанные протокол и домен.
        /// </summary>
        /// <param name="flow">Сведения о соединении.</param>
        /// <param name="body">Текст сообщения без заголовка.</param>
        static void RememberProtocol(NetworkFlow flow, string body)
        {
            string protocol = WordAfter(body, "protocol: ");
            if (protocol == "tls" || protocol == "http" || protocol == "quic" || protocol == "dns")
                flow.Protocol = protocol;
            if (protocol == "quic")
                flow.Network = "udp";
            string domain = Domain(WordAfter(body, "domain: "));
            if (domain != null)
            {
                flow.Domain = domain;
                flow.Source = "sniff";
            }
        }

        /// <summary>
        /// Запомнить совпавшее правило и его действие.
        /// </summary>
        /// <param name="flow">Сведения о соединении.</param>
        /// <param name="body">Текст сообщения без заголовка.</param>
        static void RememberRule(NetworkFlow flow, string body)
        {
            var rule = RuleIndex.Match(body);
            if (rule.Success)
            {
                flow.Rule = rule.Groups[1].Value;
                if (body.Contains("network=udp"))
                    flow.Network = "udp";
                if (body.Contains("=> reject"))
                    flow.Route = "reject";
                else if (body.Contains("=> route(direct)"))
                    flow.Route = "direct";
                else if (body.Contains("=> route(upstream)"))
                    flow.Route = "proxy";
            }
        }

        /// <summary>
        /// Запомнить имя и тип DNS-запроса.
        /// </summary>
        /// <param name="flow">Сведения о соединении.</param>
        /// <param name="body">Текст сообщения без заголовка.</param>
        static void RememberDns(NetworkFlow flow, string body)
        {
            flow.Protocol = "dns";
            string name = WordAfter(body, "dns: exchange failed for ") ??
                WordAfter(body, "dns: exchange ") ?? WordAfter(body, "dns: exchanged ");
            flow.Domain = Domain(name) ?? flow.Domain;
            string query = WordAfter(body, " IN ")?.TrimEnd(':');
            if (query == "A" || query == "AAAA" || query == "HTTPS" || query == "SVCB" || query == "PTR")
                flow.Query = query;
        }

        /// <summary>
        /// Запомнить конечную точку и учесть попытку подключения.
        /// </summary>
        /// <param name="flow">Сведения о соединении.</param>
        /// <param name="body">Текст сообщения без заголовка.</param>
        void RememberOutbound(NetworkFlow flow, string body)
        {
            if (body.Contains("outbound/http[upstream]") || body.Contains("outbound/http[out-"))
                flow.Route = "proxy";
            else if (body.Contains("outbound/vless[out-") || body.Contains("outbound/hysteria2[out-"))
                flow.Route = "vpn";
            else if (body.Contains("[direct]"))
                flow.Route = "direct";
            flow.Target = Endpoint(WordAfter(body, "connection to ")) ?? flow.Target;
            if (body.StartsWith("outbound/", StringComparison.Ordinal) &&
                (body.Contains("outbound connection to ") || body.Contains("outbound packet connection to ")))
            {
                if (flow.Route == "proxy")
                    proxyAttempts++;
                if (flow.Route == "direct")
                    directAttempts++;
                if (flow.Route == "vpn")
                    vpnAttempts++;
                activity = true;
            }
        }

        /// <summary>
        /// Определить причину отказа или ошибки.
        /// </summary>
        /// <param name="body">Текст сообщения ядра.</param>
        /// <param name="error">Признак уровня выше INFO.</param>
        /// <param name="status">Извлечённый код HTTP.</param>
        /// <returns>Код события или <see langword="null"/> для штатного сообщения.</returns>
        static string Failure(string body, bool error, out string status)
        {
            status = null;
            if (body.StartsWith("router: ", StringComparison.Ordinal) && body.Contains("=> reject"))
                return "RouteRejected";
            var http = HttpStatus.Match(body);
            if (error && http.Success)
            {
                status = http.Groups[1].Value;
                return "HttpStatus";
            }
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
            {
                if (body.Contains(" NXDOMAIN "))
                    return "DnsNameError";
                if (body.Contains(" SERVFAIL "))
                    return "DnsServerFailure";
                if (body.Contains(" REFUSED "))
                    return "DnsRefused";
                if (error || body.Contains("exchange failed") || body.Contains("response rejected"))
                    return "DnsFailure";
            }
            if (!error)
                return null;

            return TransportFailure(body);
        }

        /// <summary>
        /// Классифицировать сбой транспорта по тексту ошибки.
        /// </summary>
        /// <param name="body">Сообщение сетевого ядра.</param>
        /// <returns>Безопасный код причины.</returns>
        static string TransportFailure(string body)
        {
            // Отделяем ошибку от адреса, который сам может содержать слово timeout.
            int marker = body.IndexOf(" using outbound/", StringComparison.Ordinal);
            int separator = marker < 0 ? -1 : body.IndexOf(": ", marker, StringComparison.Ordinal);
            string text = (separator < 0 ? body : body.Substring(separator + 2)).ToLowerInvariant();
            if (text.Contains("context canceled") || text.Contains("operation was canceled"))
                return "Cancelled";
            if (text.Contains("aborted") || text.Contains("wsaeconnaborted") || text.Contains("прервано"))
                return "Aborted";
            if (text.Contains("broken pipe") || text.Contains("closed pipe"))
                return "BrokenPipe";
            if (text.Contains("timeout") || text.Contains("timed out") || text.Contains("deadline exceeded") ||
                text.Contains("did not properly respond") || text.Contains("period of time") ||
                text.Contains("время ожидания") || text.Contains("срок ожидания"))
                return "Timeout";
            if (text.Contains("connection reset") || text.Contains("forcibly closed") || text.Contains("принудительно разорван"))
                return "Reset";
            if (text.Contains("refused"))
                return "Refused";
            if (text.Contains("unreachable") || text.Contains("no route"))
                return "Unreachable";
            if (text.Contains("permission denied") || text.Contains("forbidden by its access permissions") ||
                text.Contains("wsaeacces") || text.Contains("отказано в доступе"))
                return "AccessDenied";
            if (text.Contains("address already in use") || text.Contains("wsaeaddrinuse") ||
                text.Contains("only one usage of each socket address"))
                return "AddressInUse";
            if (text.Contains("cannot assign requested address") || text.Contains("wsaeaddrnotavail"))
                return "AddressUnavailable";
            if (text.Contains("no buffer space available") || text.Contains("wsaenobufs"))
                return "NoBuffers";
            if (text.Contains("no such host") || text.Contains("unknown host"))
                return "DnsFailure";
            if (text.Contains("x509:") || text.Contains("certificate"))
                return "Certificate";
            if (text.Contains("eof") || text.Contains("closed by") || text.Contains("closed network connection"))
                return "Closed";
            if (text.Contains("tls handshake"))
                return "TlsHandshake";
            if (body.IndexOf("missing fakeip", StringComparison.OrdinalIgnoreCase) >= 0)
                return "MissingDnsMapping";
            if (body.Contains("connection download closed:") || body.Contains("connection upload closed:"))
                return "Closed";
            if (text.Contains("failed"))
                return "Failed";
            return "EngineMessage";
        }

        /// <summary>
        /// Определить этап сбоя.
        /// </summary>
        /// <param name="body">Сообщение ядра.</param>
        /// <returns>Код этапа подключения.</returns>
        static string Phase(string body)
        {
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
                return "resolve";
            if (body.StartsWith("connection: report handshake success:", StringComparison.Ordinal))
                return "handshake";
            if (body.Contains("open connection") || body.Contains("open packet connection"))
                return "open";
            if (body.Contains("upload"))
                return "upload";
            if (body.Contains("download"))
                return "download";
            if (body.Contains("wsarecv") || body.Contains("read tcp"))
                return "read";
            if (body.Contains("wsasend") || body.Contains("write tcp"))
                return "write";
            return body.StartsWith("connection: ", StringComparison.Ordinal) ? "transfer" : "setup";
        }

        /// <summary>
        /// Определить важность события для журнала.
        /// </summary>
        /// <param name="reason">Причина события.</param>
        /// <param name="level">Исходный уровень ядра.</param>
        /// <returns>Уровень INFO, WARNING или ERROR.</returns>
        static string Severity(string reason, string level)
        {
            if (reason == "RouteRejected" || reason == "Cancelled")
                return "INFO";
            if (reason == "Closed" || reason == "Reset" || reason == "Aborted" ||
                reason == "BrokenPipe" || reason == "DnsNameError" || level == "WARN")
                return "WARNING";
            return "ERROR";
        }

        /// <summary>
        /// Определить источник сообщения.
        /// </summary>
        /// <param name="body">Сообщение ядра.</param>
        /// <returns>Краткий код компонента.</returns>
        static string Component(string body)
        {
            if (body.StartsWith("dns: ", StringComparison.Ordinal))
                return "dns";
            if (body.StartsWith("router: ", StringComparison.Ordinal))
                return "router";
            if (body.StartsWith("connection: ", StringComparison.Ordinal))
                return "connection";
            if (body.StartsWith("inbound/", StringComparison.Ordinal))
                return "inbound";
            if (body.StartsWith("outbound/", StringComparison.Ordinal))
                return "outbound";
            return "engine";
        }

        /// <summary>
        /// Обработать сообщение без прерывания чтения потока при ошибке.
        /// </summary>
        /// <param name="line">Строка вывода ядра.</param>
        public void Observe(string line)
        {
            try
            {
                ObserveLine(line);
            }
            catch (Exception)
            {
                lock (sync)
                {
                    if (pending.Count < Capacity)
                        pending.Enqueue(Timestamp() + " WARNING event=TraceError");
                    else
                        dropped++;
                }
            }
        }

        /// <summary>
        /// Извлечь поля и поставить событие в очередь.
        /// </summary>
        /// <param name="line">Строка вывода ядра.</param>
        void ObserveLine(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;
            if (line.Length > 4096)
                line = line.Substring(0, 4096);
            var match = Header.Match(line);
            if (!match.Success)
                return;
            string id = match.Groups["id"].Value;
            string body = match.Groups["body"].Value;
            string level = match.Groups["level"].Value;
            lock (sync)
            {
                // HttpClient согласует авторизацию с локальным входом перед повторным CONNECT.
                // Не связываем отсутствие заголовка с успехом или отказом внешнего сервера.
                if (level == "ERROR" && body.StartsWith("inbound/http[probe]: ", StringComparison.Ordinal))
                {
                    var challenge = ProbeChallenge.Match(body);
                    if (challenge.Success && ushort.TryParse(challenge.Groups[1].Value, NumberStyles.None, Inv, out var port)
                        && port != 0)
                    {
                        if (challenges++ == 0) challengeWindow.Restart();
                        return;
                    }
                }

                // Не разбираем поля и не ищем другие причины в тексте с реквизитами.
                bool refused = body.StartsWith("inbound/http", StringComparison.Ordinal) &&
                    body.Contains("http: authentication failed");
                if (refused)
                    body = body.StartsWith("inbound/http[probe]: ", StringComparison.Ordinal)
                        ? "inbound/http[probe]: authentication failed" : "inbound/http: authentication failed";
                var flow = Context(id);
                Remember(flow, body);
                var reason = Failure(body, level != "INFO", out string status);
                if (refused && level != "INFO" && flow.Input == "probe") reason = "ProbeAuthFailed";
                if (reason == null)
                    return;

                string phase = Phase(body);
                string severity = Severity(reason, level);
                string component = Component(body);
                CountFailure(flow, id, reason, phase, component, severity);
                if (pending.Count == Capacity)
                {
                    dropped++;
                    return;
                }
                var age = match.Groups["age"].Value.Replace("µ", "u");
                pending.Enqueue(FormatRecord(flow, id, age, reason, phase, component, severity, status));
            }
        }

        /// <summary>
        /// Учесть каждую категорию сбоя один раз на соединение.
        /// </summary>
        /// <param name="flow">Контекст соединения.</param>
        /// <param name="id">Номер соединения.</param>
        /// <param name="reason">Код причины.</param>
        /// <param name="phase">Этап сбоя.</param>
        /// <param name="component">Источник сообщения.</param>
        /// <param name="severity">Уровень журнала.</param>
        void CountFailure(NetworkFlow flow, string id, string reason, string phase, string component, string severity)
        {
            if (severity != "INFO" && id.Length != 0 && !flow.HasIssue)
            {
                affectedFlows++;
                flow.HasIssue = true;
            }
            if (reason == "HttpStatus" && !flow.HttpError)
            {
                httpErrors++;
                flow.HttpError = true;
            }
            if (reason == "Timeout" && !flow.TimedOut)
            {
                timeouts++;
                flow.TimedOut = true;
            }
            if (phase == "open" && !flow.OpenError && severity != "INFO")
            {
                openErrors++;
                flow.OpenError = true;
            }
            else if (phase != "open" && component == "connection" &&
                severity != "INFO" && !flow.StreamError)
            {
                streamErrors++;
                flow.StreamError = true;
            }
            activity = true;
        }

        /// <summary>
        /// Собрать строку из разрешённых полей.
        /// </summary>
        /// <param name="flow">Контекст соединения.</param>
        /// <param name="id">Номер соединения.</param>
        /// <param name="age">Возраст соединения.</param>
        /// <param name="reason">Код причины.</param>
        /// <param name="phase">Этап сбоя.</param>
        /// <param name="component">Источник сообщения.</param>
        /// <param name="severity">Важность события.</param>
        /// <param name="status">Код ответа HTTP при наличии.</param>
        /// <returns>Строка для передачи главному процессу.</returns>
        static string FormatRecord(NetworkFlow flow, string id, string age, string reason, string phase,
            string component, string severity, string status)
        {
            var record = new StringBuilder(Timestamp()).Append(' ').Append(severity);
            void Field(string name, string value)
            {
                if (!string.IsNullOrEmpty(value))
                    record.Append(' ').Append(name).Append('=').Append(value);
            }
            Field("event", reason);
            Field("code", status);
            Field("id", id);
            Field("age", age);
            Field("phase", phase);
            Field("component", component);
            Field("app", flow.Application);
            Field("network", flow.Network);
            Field("protocol", flow.Protocol);
            Field("query", flow.Query);
            Field("route", flow.Route);
            Field("rule", flow.Rule);
            Field("domain", flow.Domain);
            Field("source", flow.Source);
            Field("inbound", flow.Inbound);
            Field("target", flow.Target);
            Field("input", flow.Input);
            return record.ToString();
        }

        /// <summary>
        /// Получить текущее время события.
        /// </summary>
        /// <returns>Метка UTC с миллисекундами.</returns>
        static string Timestamp() => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", Inv);

        /// <summary>
        /// Проверить формат записи перед сохранением.
        /// </summary>
        /// <param name="record">Сообщение сетевого процесса.</param>
        /// <returns>Истина при допустимой длине, составе и порядке полей.</returns>
        public static bool IsRecord(string record) =>
            !string.IsNullOrEmpty(record) && record.Length <= 1200 && Record.IsMatch(record);

        /// <summary>
        /// Передать накопленные события и сведения о потерях.
        /// </summary>
        /// <param name="report">Получатель типа и текста записи.</param>
        /// <param name="includeTotals">Добавить сводку при наличии новых данных.</param>
        public void Flush(Action<string, string> report, bool includeTotals = false)
        {
            if (report == null)
                return;
            string[] records;
            int lost;
            lock (sync)
            {
                if (challenges > 0 && (includeTotals || challengeWindow.Elapsed >= TimeSpan.FromMinutes(1)))
                {
                    pending.Enqueue(Timestamp() + " INFO event=ProbeChallenge count=" + challenges.ToString(Inv));
                    challenges = 0;
                    challengeWindow.Reset();
                }
                if (includeTotals && activity)
                {
                    pending.Enqueue(string.Format(Inv, "{0} INFO event=Traffic proxyAttempts={1} directAttempts={2} vpnAttempts={3} " +
                        "openErrors={4} streamErrors={5} timeouts={6} httpErrors={7} affectedFlows={8}",
                        Timestamp(), proxyAttempts, directAttempts, vpnAttempts, openErrors, streamErrors,
                            timeouts, httpErrors, affectedFlows));
                    activity = false;
                }
                if (pending.Count == 0 && dropped == 0)
                    return;
                records = pending.ToArray();
                pending.Clear();
                lost = dropped;
                dropped = 0;
            }
            foreach (string record in records)
                report("NET", record);
            if (lost != 0)
                report("NET", Timestamp() + " WARNING event=Overflow count=" + lost.ToString(Inv));
        }
    }
}
