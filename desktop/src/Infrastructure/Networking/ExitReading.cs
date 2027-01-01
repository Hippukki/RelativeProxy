// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Результат реального HTTPS-запроса по конкретному выходу, включая время проверки.
    /// </summary>
    internal sealed class ExitReading
    {
        /// <summary>
        /// Общий предел времени HTTPS-проверки, включая возможный повтор прямого запроса.
        /// </summary>
        static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Данные выхода, если ответ сервиса прошёл проверку.
        /// </summary>
        public readonly ExitInfo Exit;

        /// <summary>
        /// Время контрольного обмена в миллисекундах или ноль при ошибке.
        /// </summary>
        public readonly int Milliseconds;

        /// <summary>
        /// Момент получения результата в секундах Unix.
        /// </summary>
        public readonly long Time;

        /// <summary>
        /// Признак успешного контрольного запроса.
        /// </summary>
        public bool Available => Milliseconds > 0;

        /// <summary>
        /// Категория сбоя проверки без текста исключения, имён и адресов.
        /// </summary>
        internal readonly string Failure;

        /// <summary>
        /// Код HTTP при ответе с ошибкой или ноль, если ответа нет.
        /// </summary>
        internal readonly int StatusCode;

        /// <summary>
        /// Запомнить время успешного или неудачного измерения.
        /// </summary>
        /// <param name="milliseconds">Время проверки в миллисекундах или ноль при ошибке.</param>
        /// <param name="exit">Данные проверенного выхода при наличии.</param>
        public ExitReading(int milliseconds = 0, ExitInfo exit = null)
        {
            Milliseconds = milliseconds;
            Exit = exit;
            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Failure = Available ? null : "other";
        }

        /// <summary>
        /// Принимать из канала только известные причины и трёхзначные коды ответов.
        /// </summary>
        /// <param name="failure">Категория неудачного измерения.</param>
        /// <param name="status">Код ответа HTTP.</param>
        ExitReading(string failure, int status = 0) : this()
        {
            if (failure is "timeout" or "dns" or "tls" or "proxy" or "http" or "response" or "transport")
                Failure = failure;
            if (Failure is "http" or "proxy" && status is >= 100 and <= 599)
                StatusCode = status;
        }

        /// <summary>
        /// Передать причину в поле результата только для нулевой задержки. Успешный ответ сохраняет прежний формат.
        /// </summary>
        /// <returns>Данные выхода или безопасная категория сбоя с необязательным статусом.</returns>
        internal string EncodeResult() => Available ? Exit?.Encode() ?? "-" :
            StatusCode == 0 ? Failure : Failure + "," + StatusCode.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Разобрать результат проверки, включая прежние сообщения без причины сбоя.
        /// </summary>
        /// <param name="milliseconds">Задержка измерения или ноль при сбое.</param>
        /// <param name="result">Сведения о выходе либо причина сбоя.</param>
        /// <returns>Проверенное измерение для активного сеанса.</returns>
        internal static ExitReading Decode(int milliseconds, string result)
        {
            if (milliseconds > 0)
                return new ExitReading(milliseconds, ExitInfo.Decode(result));
            int comma = result.IndexOf(',');
            if (comma < 0)
                return new ExitReading(result);
            return result.Length == comma + 4 &&
                int.TryParse(result.AsSpan(comma + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int status)
                ? new ExitReading(result[..comma], status) : new ExitReading();
        }

        /// <summary>
        /// Ответ HTTPS уже получен. Как и прежде, такой отказ не запускает повтор прямого транспортного запроса.
        /// </summary>
        internal sealed class ResponseError(HttpStatusCode status) : IOException("Exit check")
        {
            /// <summary>
            /// Статус сервиса проверки без тела ответа.
            /// </summary>
            internal readonly int Status = (int)status;
        }

        /// <summary>
        /// Разделить отказ локального CONNECT и ответ сервиса, не сохраняя исходные сообщения.
        /// </summary>
        /// <param name="error">Ошибка запроса после проверки отмены сеанса.</param>
        /// <returns>Неудачное измерение с категорией сбоя.</returns>
        internal static ExitReading Failed(Exception error) => error switch
        {
            OperationCanceledException or TimeoutException => new ExitReading("timeout"),
            ResponseError response => new ExitReading("http", response.Status),
            HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } proxy =>
                new ExitReading("proxy", (int)proxy.StatusCode.GetValueOrDefault()),
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => new ExitReading("dns"),
            HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => new ExitReading("tls"),
            HttpRequestException { HttpRequestError: HttpRequestError.InvalidResponse or
                HttpRequestError.ResponseEnded or HttpRequestError.ConfigurationLimitExceeded } => new ExitReading("response"),
            HttpRequestException or IOException => new ExitReading("transport"),
            _ => new ExitReading()
        };

        /// <summary>
        /// Проверить авторизацию, транспорт и ответ HTTPS через заданный локальный вход ядра.
        /// </summary>
        /// <param name="ports">Порты и временные ключи текущего запуска.</param>
        /// <param name="tag">Метка конкретного выхода для контрольного запроса.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Результат измерения выхода с отметкой времени.</returns>
        public static async Task<ExitReading> Measure(EnginePorts ports, string tag, CancellationToken cancel)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var response = await ReadTrace(tag, cancel,
                    (target, token) => Request(ports, target, false, token)).ConfigureAwait(false);
                var exit = ExitInfo.Parse(Encoding.ASCII.GetString(response));
                return new ExitReading((int)Math.Max(1L, watch.ElapsedMilliseconds), exit);
            }
            catch (Exception error)
            {
                cancel.ThrowIfCancellationRequested();
                return Failed(error);
            }
        }

        /// <summary>
        /// При транспортном сбое прямой сети повторить запрос через адрес служебного DNS-сервера.
        /// Прокси и VPN никогда не переходят на прямой выход.
        /// </summary>
        /// <param name="tag">Метка измеряемого выхода.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <param name="request">Запрос к одному и тому же имени HTTPS через авторизованный вход.</param>
        /// <returns>Ответ в пределах общего времени измерения.</returns>
        internal static async Task<byte[]> ReadTrace(string tag, CancellationToken cancel,
            Func<string, CancellationToken, Task<byte[]>> request)
        {
            cancel.ThrowIfCancellationRequested();
            if (tag != ExitRoute.Direct)
                return await request(tag, cancel).ConfigureAwait(false);

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(ProbeTimeout);
                try
                {
                    return await request(tag, deadline.Token).ConfigureAwait(false);
                }
                catch (HttpRequestException) when (!deadline.IsCancellationRequested)
                {
                    return await request(TunnelConfig.DirectProbeRetry, deadline.Token).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Выполнить один ограниченный запрос, привязанный к выходу по авторизации локального входа.
        /// </summary>
        /// <param name="ports">Порты и временные ключи текущего запуска.</param>
        /// <param name="tag">Метка конкретного выхода для контрольного запроса.</param>
        /// <param name="region">Запросить параметры региона вместо внешнего IP.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Проверенное по размеру тело ответа.</returns>
        internal static async Task<byte[]> Request(EnginePorts ports, string tag, bool region, CancellationToken cancel)
        {
            var proxy = new WebProxy("http://127.0.0.1:" + ports.Probe)
            {
                Credentials = new NetworkCredential(tag, ports.ProbeSecret)
            };
            using (var handler = new HttpClientHandler
            {
                Proxy = proxy, UseProxy = true, UseCookies = false, AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            })
            using (var client = new HttpClient(handler) { MaxResponseContentBufferSize = 4096, Timeout = ProbeTimeout })
            using (var request = new HttpRequestMessage(HttpMethod.Get,
                region ? "https://get.geojs.io/v1/ip/geo.json" : "https://" + TunnelConfig.TraceHost + "/cdn-cgi/trace"))
            {
                request.Headers.ConnectionClose = true;
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };
                using (var response = await client.SendAsync(request, cancel).ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new ResponseError(response.StatusCode);
                    return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Проверить один профиль вне сеанса без виртуального адаптера и изменения маршрутов Windows.
        /// </summary>
        /// <param name="server">Проверяемый сервер.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Последний результат проверки доступности профиля.</returns>
        public static async Task<ExitReading> Check(ServerSpec server, CancellationToken cancel)
        {
            var ports = new EnginePorts();
            using (var engine = new Engine())
            {
                engine.Start(TunnelConfig.Test(server, ports));
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 6000 && engine.Running)
                {
                    cancel.ThrowIfCancellationRequested();
                    using (var socket = new System.Net.Sockets.TcpClient())
                    {
                        try
                        {
                            await socket.ConnectAsync(IPAddress.Loopback, ports.Probe).ConfigureAwait(false);
                            return await Measure(ports, "test", cancel).ConfigureAwait(false);
                        }
                        catch (System.Net.Sockets.SocketException) { }
                    }
                    await Task.Delay(150, cancel).ConfigureAwait(false);
                }
                return new ExitReading();
            }
        }
    }
}
