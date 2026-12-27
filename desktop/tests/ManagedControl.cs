// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using RelativeProxy.EngineApi;
using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Тест одной сессии управления через рабочий клиент .NET 10.
/// </summary>
internal static class ManagedControl
{
    /// <summary>
    /// Связать локальный тест Python с тем же клиентом gRPC-Web, что у Desktop.
    /// </summary>
    /// <param name="port">Номер порта службы.</param>
    /// <returns>Код завершения проверки.</returns>
    internal static async Task<int> Run(int port)
    {
        using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
        using (var api = new EngineControl(port, Console.ReadLine()))
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var stream = api.Observe(batch =>
            {
                if (batch.Reset)
                    ready.TrySetResult(true);
                foreach (var connectionEvent in batch.Events)
                {
                    if (connectionEvent.Type == ConnectionEventType.Closed && connectionEvent.Connection != null)
                        Console.WriteLine("closed " + string.Join("/", connectionEvent.Connection.ChainList) +
                            " " + connectionEvent.Connection.UplinkTotal + " " + connectionEvent.Connection.DownlinkTotal);
                }
            }, cancel.Token);
            await await Task.WhenAny(ready.Task, stream);
            Console.WriteLine("ready");
            string line;
            while ((line = Console.ReadLine()) != null)
            {
                var fields = line.Split(' ');
                try
                {
                    await api.Select(fields[0], fields[1], cancel.Token);
                    Console.WriteLine("ok");
                }
                catch (Grpc.Core.RpcException rpcError) when (rpcError.StatusCode == Grpc.Core.StatusCode.NotFound)
                {
                    Console.WriteLine("denied");
                }
            }
            cancel.Cancel();
            try { await stream; }
            catch (Exception error) when (error is OperationCanceledException || error is Grpc.Core.RpcException) { }
            return 0;
        }
    }
}
