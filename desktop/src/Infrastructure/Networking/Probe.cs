// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Служба проверки прокси, DNS и TLS.
    /// </summary>
    internal static class Probe
    {
        /// <summary>
        /// Зафиксировать IP перед установкой фильтров либо пробным входом в фоновом потоке.
        /// </summary>
        /// <param name="profile">Проверенный профиль.</param>
        /// <param name="cancel">Отмена проверки при закрытии формы.</param>
        /// <returns>Допустимый адрес с предпочтением IPv4.</returns>
        public static IPAddress Resolve(Profile profile, CancellationToken cancel = default)
        {
            cancel.ThrowIfCancellationRequested();
            if (IPAddress.TryParse(profile.Host, out var address)) return address;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(9));
            try
            {
                var addresses = Dns.GetHostAddressesAsync(profile.Host, timeout.Token).GetAwaiter().GetResult();
                address = addresses.Where(Profile.Allowed)
                    .OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
                if (address != null) return address;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
            catch (SocketException) { }
            throw new DisplayError("Не удалось определить IP прокси. Проверьте имя или укажите адрес вручную.",
                EventId.ProxyResolutionFailed);
        }

        /// <summary>
        /// Установить TCP-соединение с прокси.
        /// </summary>
        /// <param name="address">Адрес сервера.</param>
        /// <param name="port">Порт сервера.</param>
        /// <param name="timing">Сведения о задержке и локальном адресе.</param>
        /// <returns>Подключённый TCP-клиент.</returns>
        static TcpClient Open(IPAddress address, int port, out ProxyTiming timing)
        {
            var client = new TcpClient(address.AddressFamily) { ReceiveTimeout = 7000, SendTimeout = 7000 };
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                if (!client.ConnectAsync(address, port).Wait(8000))
                    throw new TimeoutException();
                watch.Stop();
                timing = new ProxyTiming((IPEndPoint)client.Client.LocalEndPoint, watch.ElapsedMilliseconds);
                return client;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Согласовать TLS и проверить сертификат сервера.
        /// </summary>
        /// <param name="plain">Открытый транспортный поток.</param>
        /// <param name="host">Ожидаемое имя узла.</param>
        /// <returns>Аутентифицированный поток TLS.</returns>
        static SslStream Secure(Stream plain, string host)
        {
            var tls = new SslStream(plain, false);
            tls.ReadTimeout = 7000;
            tls.WriteTimeout = 7000;
            tls.AuthenticateAsClient(host);
            return tls;
        }

        /// <summary>
        /// Проверить авторизацию и поддержку CONNECT.
        /// </summary>
        /// <param name="p">Проверяемый профиль.</param>
        /// <param name="endpoint">Адрес прокси.</param>
        /// <returns>Параметры первоначального TCP-соединения.</returns>
        /// <exception cref="DisplayError">Проверка прокси завершилась ошибкой.</exception>
        public static ProxyTiming CheckProxy(Profile p, IPAddress endpoint)
        {
            try
            {
                ProxyTiming timing;
                using (var client = Open(endpoint, p.Port, out timing))
                {
                    Stream link = client.GetStream();
                    if (p.Scheme == "https")
                        link = Secure(link, p.Host);
                    using (link)
                    {
                        SendConnect(link, p);
                        CheckResponse(link);
                    }
                }
                return timing;
            }
            catch (DisplayError) { throw; }
            catch (AuthenticationException)
            {
                throw new DisplayError(
                "Проверка TLS не пройдена. Проверьте имя прокси и его сертификат.", EventId.ProxyTlsFailed);
            }
            catch
            {
                throw new DisplayError("Прокси не ответил. Проверьте адрес, порт и протокол.", EventId.ProxyNoReply);
            }
        }

        /// <summary>
        /// Отправить запрос CONNECT с авторизацией.
        /// </summary>
        /// <param name="link">Поток подключения к прокси.</param>
        /// <param name="p">Профиль подключения.</param>
        static void SendConnect(Stream link, Profile p)
        {
            string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(p.User + ":" + p.Password));
            string target = TunnelConfig.Resolver + ":443";
            byte[] bytes = Encoding.ASCII.GetBytes("CONNECT " + target + " HTTP/1.1\r\nHost: " + target +
                "\r\nProxy-Authorization: Basic " + basic + "\r\n\r\n");
            try
            {
                link.Write(bytes, 0, bytes.Length);
                link.Flush();
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        /// <summary>
        /// Прочитать строку статуса и проверить ответ на CONNECT.
        /// </summary>
        /// <param name="link">Поток подключения к прокси.</param>
        static void CheckResponse(Stream link)
        {
            using (var reader = new StreamReader(link, Encoding.ASCII, false, 1024, true))
            {
                var s = new StringBuilder();
                var end = DateTime.UtcNow.AddSeconds(8);
                while (s.Length < 1024 && DateTime.UtcNow < end)
                {
                    int c = reader.Read();
                    if (c < 0 || c == 10)
                        break;
                    s.Append((char)c);
                }
                var parts = s.ToString().Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int code;
                if (parts.Length < 2 || !parts[0].StartsWith("HTTP/1.") || !int.TryParse(parts[1], out code))
                    throw new DisplayError("Не удалось прочитать HTTP-ответ. Проверьте протокол и порт.", EventId.BadProxyResponse);
                if (code == 407)
                    throw new DisplayError("Прокси отклонил вход (407). Проверьте логин, пароль и поддержку Basic.",
                        EventId.ProxyRejected, 407);
                if (code < 200 || code >= 300)
                    throw new DisplayError("CONNECT к 1.1.1.1:443 отклонён. Код HTTP " + code + ".",
                        EventId.ProxyRejected, code >= 100 && code <= 599 ? code : 0);
            }
        }

        /// <summary>
        /// Проверить ответ на запрос A через виртуальный DNS.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Истина при получении корректного ответа с записями.</returns>
        public static bool CheckDns(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                // Запрос A для cloudflare-dns.com.
                var id = Guid.NewGuid().ToByteArray();
                var packet = new List<byte> { id[0], id[1], 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                foreach (var label in TunnelConfig.ResolverName.Split('.'))
                {
                    packet.Add((byte)label.Length);
                    packet.AddRange(Encoding.ASCII.GetBytes(label));
                }
                packet.AddRange(new byte[] { 0, 0, 1, 0, 1 });
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                using (cancel.Register(udp.Close))
                {
                    udp.Client.ReceiveTimeout = 6000;
                    udp.Client.SendTimeout = 4000;
                    udp.Connect(IPAddress.Parse(TunnelConfig.Dns), 53);
                    udp.Send(packet.ToArray(), packet.Count);
                    var sender = new IPEndPoint(IPAddress.Any, 0);
                    var answer = udp.Receive(ref sender);
                    if (answer.Length < 12 || answer[0] != id[0] || answer[1] != id[1] ||
                        (answer[2] & 128) == 0 || (answer[3] & 15) != 0 || (answer[6] == 0 && answer[7] == 0))
                        return false;
                }
                return true;
            }
            catch
            {
                cancel.ThrowIfCancellationRequested();
                return false;
            }
        }

        /// <summary>
        /// Проверить TLS через маршрут к контрольному адресу.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Истина при успешной аутентификации сервера.</returns>
        public static bool CheckTls(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            using (var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 7000, SendTimeout = 7000 })
            using (cancel.Register(client.Close))
            {
                try
                {
                    if (!client.ConnectAsync(IPAddress.Parse(TunnelConfig.Resolver), 443).Wait(8000, cancel))
                        throw new TimeoutException();
                }
                catch (AggregateException ex) { throw ex.GetBaseException(); }
                cancel.ThrowIfCancellationRequested();
                using (var tls = Secure(client.GetStream(), TunnelConfig.ResolverName))
                    return tls.IsAuthenticated;
            }
        }
    }
}
