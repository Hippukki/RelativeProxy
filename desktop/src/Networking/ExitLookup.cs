// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Клиент проверки внешнего IP через заданный интерфейс.
    /// </summary>
    internal static class ExitLookup
    {
        /// <summary>
        /// Имя узла для HTTPS-запроса.
        /// </summary>
        const string Host = "one.one.one.one";

        /// <summary>
        /// Локальный адрес адаптера TUN.
        /// </summary>
        static readonly IPAddress Local = IPAddress.Parse(TunnelConfig.V4);

        /// <summary>
        /// Адрес сервиса проверки выхода.
        /// </summary>
        static readonly Uri Url = new Uri("https://" + TunnelConfig.Resolver + "/cdn-cgi/trace");

        /// <summary>
        /// Определить внешний IP через активный туннель.
        /// </summary>
        /// <param name="tunnel">Идентификатор интерфейса TUN.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Результат запроса или <see langword="null"/> при смене маршрута.</returns>
        public static ExitInfo Run(ulong tunnel, CancellationToken cancel)
        {
            return ThroughTunnel(tunnel, RouteCheck.InterfaceFor,
                () => Fetch(Url, Host, Local, cancel), cancel);
        }

        /// <summary>
        /// Проверить маршрут до и после запроса.
        /// </summary>
        /// <param name="tunnel">Идентификатор TUN.</param>
        /// <param name="route">Поиск интерфейса назначения.</param>
        /// <param name="fetch">Запрос сведений о выходе.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Сведения о выходе при сохранении маршрута, иначе <see langword="null"/>.</returns>
        internal static ExitInfo ThroughTunnel(ulong tunnel, Func<string, ulong> route,
            Func<ExitInfo> fetch, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (tunnel == 0 || route(TunnelConfig.Resolver) != tunnel)
                return null;
            var info = fetch();
            cancel.ThrowIfCancellationRequested();
            return route(TunnelConfig.Resolver) == tunnel ? info : null;
        }

        /// <summary>
        /// Прочитать текстовый ответ сервиса и проверить его поля.
        /// </summary>
        /// <param name="url">HTTPS-адрес запроса.</param>
        /// <param name="host">Имя сервера.</param>
        /// <param name="local">Локальный адрес TUN.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Сведения о выходе или <see langword="null"/> при некорректном ответе.</returns>
        internal static ExitInfo Fetch(Uri url, string host, IPAddress local, CancellationToken cancel)
        {
            var bytes = Request(url, host, local, "text/plain", remote => remote.Equals(IPAddress.Parse(url.Host)), cancel);
            return bytes == null ? null : ExitInfo.Parse(Encoding.ASCII.GetString(bytes));
        }

        /// <summary>
        /// Получить ограниченный по размеру ответ HTTPS через заданный интерфейс.
        /// </summary>
        /// <param name="url">Адрес сервиса.</param>
        /// <param name="host">Имя узла.</param>
        /// <param name="local">Локальный адрес привязки.</param>
        /// <param name="accept">Ожидаемый тип содержимого.</param>
        /// <param name="allowed">Проверка адреса назначения.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Тело ответа либо <see langword="null"/> при неподходящем статусе или размере.</returns>
        internal static byte[] Request(Uri url, string host, IPAddress local, string accept,
            Func<IPAddress, bool> allowed, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (url.Scheme != Uri.UriSchemeHttps)
                throw new IOException();
#pragma warning disable SYSLIB0014
            var request = WebRequest.CreateHttp(url);
#pragma warning restore SYSLIB0014
            request.Proxy = null;
            request.Host = host;
            request.Accept = accept;
            request.AllowAutoRedirect = false;
            request.KeepAlive = false;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Timeout = request.ReadWriteTimeout = 6500;
            request.MaximumResponseHeadersLength = 16;
            request.ServicePoint.BindIPEndPointDelegate = (point, remote, retry) =>
            {
                if (retry != 0 || !allowed(remote.Address))
                    throw new IOException();
                return new IPEndPoint(local, 0);
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(8500);
                using (var response = (HttpWebResponse)request.GetResponseAsync().GetAwaiter().GetResult())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 4096)
                        return null;
                    using (var body = response.GetResponseStream())
                    {
                        byte[] buffer = new byte[4097];
                        int used = 0, n;
                        while (used < buffer.Length)
                        {
                            n = body.ReadAsync(buffer, used, buffer.Length - used, deadline.Token).GetAwaiter().GetResult();
                            if (n == 0)
                                break;
                            used += n;
                        }
                        if (used > 4096 || (response.ContentLength >= 0 && used != response.ContentLength))
                            return null;
                        Array.Resize(ref buffer, used);
                        return buffer;
                    }
                }
            }
        }
    }
}
