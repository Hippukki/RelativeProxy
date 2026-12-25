// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

/// <remarks>Сквозной прогон контроллера с настоящим API и детерминированными измерениями.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Принимать результаты измерений из сценария и применить решения тем же контроллером, что в Desktop.
    /// </summary>
    /// <param name="port">Локальный порт API тестового ядра.</param>
    /// <returns>Код штатного завершения при закрытии сценария.</returns>
    static async Task<int> BusinessControl(int port)
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var api = new EngineControl(port, Console.ReadLine());
        var readings = new ConcurrentDictionary<string, int>();
        readings["cap-a"] = 20;
        readings["cap-b"] = 40;
        readings["cap-paid"] = 15;
        readings["direct"] = 10;
        long now = 100;
        var plan = new SessionPlan(BusinessPlan());
        void Report(string key, string value)
        {
            if (key == "OBSERVED")
            {
                foreach (var hit in SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(value)))
                    Console.WriteLine("observed " + hit.Group + " " + hit.Exit + " " + hit.Domain);
            }
            else if (key == "ROUTE" || key == "PARTIAL" || key == "ONLINE")
                Console.WriteLine(key + " " + value.Replace('|', ' '));
        }
        var runtime = new ManagedRuntime(plan, api, Report,
            (tag, _) => Task.FromResult(new ExitReading(readings[tag])), () => Interlocked.Read(ref now));
        var monitor = runtime.Run(cancel.Token);
        while (!monitor.IsCompleted)
        {
            var input = await Task.WhenAny(Task.Run(Console.ReadLine), monitor);
            if (input == monitor)
                break;
            var line = await (Task<string>)input;
            if (line == null)
                break;
            var values = line.Split(' ');
            readings["cap-" + values[0]] = int.Parse(values[1]);
            Interlocked.Add(ref now, 60);
        }
        cancel.Cancel();
        try { await monitor; }
        catch (OperationCanceledException) { }
        return 0;
    }
}
