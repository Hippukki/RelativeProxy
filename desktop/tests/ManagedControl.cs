// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using RelativeProxy.EngineApi;
using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Тест одной сессии управления на .NET Framework и .NET.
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
                foreach (var e in batch.Events)
                {
                    if (e.Type == ConnectionEventType.Closed && e.Connection != null)
                        Console.WriteLine("closed " + string.Join("/", e.Connection.ChainList) +
                            " " + e.Connection.UplinkTotal + " " + e.Connection.DownlinkTotal);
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
                catch (Grpc.Core.RpcException e) when (e.StatusCode == Grpc.Core.StatusCode.NotFound)
                {
                    Console.WriteLine("denied");
                }
            }
            cancel.Cancel();
            try { await stream; }
            catch (Exception e) when (e is OperationCanceledException || e is Grpc.Core.RpcException) { }
            return 0;
        }
    }
}
