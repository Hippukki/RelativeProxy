// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Сервер одноразовой передачи профилей и правил на телефон.
    /// </summary>
    internal sealed class PairServer : IDisposable
    {
        /// <summary>
        /// Выбранная сеть обмена.
        /// </summary>
        readonly PairNetwork network;

        /// <summary>
        /// Слушающий сокет текущего сеанса.
        /// </summary>
        readonly TcpListener listener;

        /// <summary>
        /// Временный сертификат сеанса.
        /// </summary>
        readonly X509Certificate2 certificate;

        /// <summary>
        /// Одноразовый секрет из QR-кода.
        /// </summary>
        readonly byte[] ticket = RandomBytes(32);

        /// <summary>
        /// Время работы сервера.
        /// </summary>
        readonly Stopwatch clock = new Stopwatch();

        /// <summary>
        /// Решение пользователя о передаче.
        /// </summary>
        readonly TaskCompletionSource<bool> consent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Блокировка доступа к текущему соединению.
        /// </summary>
        readonly object gate = new object();

        /// <summary>
        /// Сокет подключившегося телефона.
        /// </summary>
        TcpClient pending;

        /// <summary>
        /// Таймер завершения сеанса.
        /// </summary>
        Timer timer;

        /// <summary>
        /// Признак прекращения обмена.
        /// </summary>
        volatile bool cancelled;

        /// <summary>
        /// Строка RP1 для отображения в QR-коде.
        /// </summary>
        public string Qr { get; private set; }

        /// <summary>
        /// Оставшееся время действия кода в секундах.
        /// </summary>
        public int Remaining => Math.Max(0, 120 - (int)clock.Elapsed.TotalSeconds);

        /// <summary>
        /// Создать случайную последовательность для сеанса.
        /// </summary>
        /// <param name="count">Количество байтов.</param>
        /// <returns>Буфер случайных данных.</returns>
        static byte[] RandomBytes(int count)
        {
            var data = new byte[count];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(data);
            return data;
        }

        /// <summary>
        /// Выпустить временный сертификат для соединения с телефоном.
        /// </summary>
        /// <returns>Сертификат сеанса с закрытым ключом.</returns>
        static X509Certificate2 Identity()
        {
            // Повторный импорт PFX позволяет Schannel открыть временный ключ в .NET Framework.
#if NETFRAMEWORK
            using(var rsa=new RSACng(2048))
#else
            using (var rsa = RSA.Create())
#endif
            {
                if (rsa.KeySize != 2048)
                    rsa.KeySize = 2048;
                var request = new CertificateRequest("CN=Relative Proxy", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var now = DateTimeOffset.UtcNow;
                using (var temp = request.CreateSelfSigned(now.AddMinutes(-5), now.AddMinutes(6)))
                {
                    var pass = Convert.ToBase64String(RandomBytes(24));
                    var bytes = temp.Export(X509ContentType.Pfx, pass);
                    try
                    {
#if NET9_0_OR_GREATER
                        return X509CertificateLoader.LoadPkcs12(bytes,pass,X509KeyStorageFlags.UserKeySet);
#else
                        return new X509Certificate2(bytes, pass, X509KeyStorageFlags.UserKeySet);
#endif
                    }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
            }
        }

        /// <summary>
        /// Открыть локальный порт и подготовить одноразовый QR-код.
        /// </summary>
        /// <param name="lan">Сеть для приёма соединений.</param>
        /// <param name="extended">Выдать приглашение RP2 только для расширенного набора.</param>
        public PairServer(PairNetwork lan, bool extended = false)
        {
            network = lan;
            certificate = Identity();
            listener = new TcpListener(lan.IP, 0);
            try
            {
                listener.ExclusiveAddressUse = true;
                listener.Start(3);
                using (var hash = SHA256.Create())
                    Qr = (extended ? "RP2|" : "RP1|") + lan.IP + "|" + ((IPEndPoint)listener.LocalEndpoint).Port + "|" +
                        Convert.ToBase64String(hash.ComputeHash(certificate.RawData)) + "|" + Convert.ToBase64String(ticket);
                clock.Start();
                timer = new Timer(_ => Dispose(), null, 120000, Timeout.Infinite);
            }
            catch
            {
                Dispose();
                certificate.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Подтвердить передачу до истечения срока действия кода.
        /// </summary>
        public void Allow()
        {
            if (Remaining > 0 && !cancelled)
                consent.TrySetResult(true);
        }

        /// <summary>
        /// Заполнить буфер из входного потока.
        /// </summary>
        /// <param name="stream">Поток соединения.</param>
        /// <param name="buffer">Буфер ожидаемой длины.</param>
        static void ReadAll(Stream stream, byte[] buffer)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                int bytesRead = stream.Read(buffer, read, buffer.Length - read);
                if (bytesRead <= 0)
                    throw new EndOfStreamException();
                read += bytesRead;
            }
        }

        /// <summary>
        /// Отправить сообщение с длиной в сетевом порядке байтов.
        /// </summary>
        /// <param name="stream">Поток соединения.</param>
        /// <param name="bytes">Содержимое сообщения.</param>
        static void Frame(Stream stream, byte[] bytes)
        {
            var prefix = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(bytes.Length));
            stream.Write(prefix, 0, 4);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        /// <summary>
        /// Дождаться телефона и передать данные после подтверждения.
        /// </summary>
        /// <param name="showCode">Обработчик отображения шестизначного кода.</param>
        /// <param name="build">Функция подготовки данных после подтверждения.</param>
        /// <returns>Истина при подтверждении получения пакета телефоном.</returns>
        public bool Serve(Action<string> showCode, Func<byte[]> build)
        {
            try
            {
                while (!cancelled && Remaining > 0)
                {
                    using (var client = listener.AcceptTcpClient())
                    {
                        lock (gate)
                        {
                            if (cancelled)
                                return false;
                            pending = client;
                        }
                        if (!network.Contains(((IPEndPoint)client.Client.RemoteEndPoint).Address))
                            continue;
                        client.ReceiveTimeout = 6000;
                        client.SendTimeout = 6000;
                        using (var tls = new SslStream(client.GetStream(), false))
                        {
                            if (AcceptTicket(tls))
                                return SendAfterConsent(tls, showCode, build);
                        }
                    }
                }
            }
            catch (Exception) { return false; }
            finally
            {
                Dispose();
                certificate.Dispose();
                Array.Clear(ticket, 0, ticket.Length);
            }
            return false;
        }

        /// <summary>
        /// Установить TLS и сверить одноразовый секрет.
        /// </summary>
        /// <param name="tls">Защищённый поток соединения с телефоном.</param>
        /// <returns>Истина, если телефон подтвердил секрет из QR-кода.</returns>
        bool AcceptTicket(SslStream tls)
        {
            try
            {
                tls.AuthenticateAsServer(certificate, false, SslProtocols.Tls12, false);
                var sent = new byte[ticket.Length];
                ReadAll(tls, sent);
                int diff = 0;
                for (int index = 0; index < ticket.Length; index++)
                    diff |= sent[index] ^ ticket[index];
                return diff == 0;
            }
            catch (IOException) { return false; }
            catch (AuthenticationException) { return false; }
        }

        /// <summary>
        /// Показать код и отправить выбранные данные после согласия.
        /// </summary>
        /// <param name="tls">Защищённый поток соединения с телефоном.</param>
        /// <param name="showCode">Обработчик отображения шестизначного кода.</param>
        /// <param name="build">Функция подготовки данных после подтверждения.</param>
        /// <returns>Истина при получении квитанции до закрытия соединения.</returns>
        bool SendAfterConsent(SslStream tls, Action<string> showCode, Func<byte[]> build)
        {
            // Закрываем вход для других телефонов до запроса подтверждения.
            listener.Stop();
            var code = (BitConverter.ToUInt32(RandomBytes(4), 0) % 1000000)
                .ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            Frame(tls, Encoding.ASCII.GetBytes(code));
            showCode(code);
            if (!consent.Task.GetAwaiter().GetResult() || cancelled || Remaining == 0)
                return false;
            var bytes = build();
            try
            {
                if (cancelled || Remaining == 0)
                    return false;
                Frame(tls, bytes);
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
            return tls.ReadByte() == 1;
        }

        /// <summary>
        /// Отменить ожидание подтверждения и закрыть сокеты.
        /// </summary>
        public void Dispose()
        {
            lock (gate)
            {
                if (cancelled)
                    return;
                cancelled = true;
                timer?.Dispose();
                consent.TrySetResult(false);
                try
                {
                    listener.Stop();
                }
                catch { }
                try
                {
                    pending?.Close();
                }
                catch { }
            }
        }
    }
}
