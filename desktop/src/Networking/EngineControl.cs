// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Web;
using RelativeProxy.EngineApi;

namespace RelativeProxy
{
    /// <summary>
    /// Канал управления одним экземпляром ядра. Сокеты и ключ живут только в сетевом процессе.
    /// </summary>
    internal sealed class EngineControl : IDisposable
    {
        /// <summary>
        /// Канал HTTP/1.1 для команд и одностороннего потока событий ядра.
        /// </summary>
        readonly GrpcChannel channel;

        /// <summary>
        /// Клиент ограниченного набора команд sing-box.
        /// </summary>
        readonly StartedService.StartedServiceClient client;

        /// <summary>
        /// Заголовок авторизации текущего процесса. Не передаётся в интерфейс или журнал.
        /// </summary>
        readonly string authorization;

        /// <summary>
        /// Открыть gRPC-Web по HTTP/1.1 для совместимости с .NET Framework и Windows 10.
        /// </summary>
        /// <param name="port">Порт API на IPv4 loopback.</param>
        /// <param name="secret">Случайный ключ текущего запуска.</param>
        public EngineControl(int port, string secret)
        {
            if (string.IsNullOrEmpty(secret) || port < 1 || port > 65535)
                throw new ArgumentException("Engine API settings");
            authorization = "Bearer " + secret;
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                UseCookies = false,
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 8
            };
            channel = GrpcChannel.ForAddress("http://127.0.0.1:" + port, new GrpcChannelOptions
            {
                HttpHandler = new GrpcWebHandler(GrpcWebMode.GrpcWeb, handler),
                HttpVersion = HttpVersion.Version11,
                DisposeHttpClient = true,
                MaxReceiveMessageSize = 16 * 1024 * 1024
            });
            client = new StartedService.StartedServiceClient(channel);
        }

        /// <summary>
        /// Создать метаданные для одного вызова API.
        /// </summary>
        /// <returns>Метаданные с одноразовым ключом доступа.</returns>
        Metadata Headers() => new Metadata { { "authorization", authorization } };

        /// <summary>
        /// Дождаться готовности API, который может начать приём запросов позднее появления TUN.
        /// </summary>
        /// <param name="initial">Разрешённое начальное назначение общего маршрута.</param>
        /// <param name="cancel">Сигнал отмены сеанса.</param>
        /// <returns>Подтверждение исходного безопасного выбора.</returns>
        public async Task Ready(string initial, CancellationToken cancel)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    await Select("via-default", initial, cancel).ConfigureAwait(false);
                    return;
                }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable && elapsed.ElapsedMilliseconds < 8000)
                {
                    await Task.Delay(250, cancel).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Переключить группу на один из перечисленных в её конфигурации выходов.
        /// </summary>
        /// <param name="group">Внутренняя метка управляемой группы.</param>
        /// <param name="outbound">Метка выхода или блокировки.</param>
        /// <param name="cancel">Сигнал завершения сеанса.</param>
        /// <returns>Задача, завершающаяся после подтверждения ядром.</returns>
        public async Task Select(string group, string outbound, CancellationToken cancel)
        {
            try
            {
                using (var call = client.SelectOutboundAsync(
                    new SelectOutboundRequest { GroupTag = group, OutboundTag = outbound },
                    Headers(), DateTime.UtcNow.AddSeconds(4), cancel))
                    await call.ResponseAsync.ConfigureAwait(false);
            }
            catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled && cancel.IsCancellationRequested)
            {
                // Отменённый вызов не подтверждает переключение. Ошибки ядра и тайм-ауты уходят вызывающему коду.
                throw new OperationCanceledException("Переключение выхода отменено.", error, cancel);
            }
        }

        /// <summary>
        /// Читать начальное состояние, изменения счётчиков и окончательные значения при закрытии.
        /// </summary>
        /// <param name="receive">Обработчик пакета соединений без записи необработанных данных в журнал.</param>
        /// <param name="cancel">Сигнал окончания наблюдения.</param>
        /// <returns>Задача, работающая до отмены или ошибки канала.</returns>
        public async Task Observe(Action<ConnectionEvents> receive, CancellationToken cancel)
        {
            using (var call = client.SubscribeConnections(
                new SubscribeConnectionsRequest { Interval = 250000000 }, Headers(), cancellationToken: cancel))
            {
                while (await call.ResponseStream.MoveNext(cancel).ConfigureAwait(false))
                    receive(call.ResponseStream.Current);
            }
            if (!cancel.IsCancellationRequested)
                throw new System.IO.IOException("Connection events ended");
        }

        /// <summary>
        /// Закрыть канал после завершения измерений.
        /// </summary>
        public void Dispose() => channel.Dispose();
    }
}
