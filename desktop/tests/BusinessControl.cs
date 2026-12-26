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
    /// Совместить строгую группу и отдельный маршрут с явным платным резервом на одном VPN.
    /// </summary>
    /// <returns>Конфигурация тестового сеанса.</returns>
    static ClientSettings RecoveryPlan()
    {
        var data = ReleasePlan(BusinessPlan());
        data.Groups[0].Failure = "immediate";
        data.Groups.Add(new RouteGroup
        {
            Id = "reserve",
            Name = "С резервом",
            Target = "profile",
            Reference = "a",
            Failure = "backup",
            Backup = "paid",
            Items = { new RouteMember("domain", "fallback.test") }
        });
        return data;
    }

    /// <summary>
    /// Принимать результаты измерений из сценария и применить решения тем же контроллером, что в Desktop.
    /// </summary>
    /// <param name="port">Локальный порт API тестового ядра.</param>
    /// <param name="recovery">Проверить правила с немедленной остановкой и с платным резервом.</param>
    /// <returns>Код штатного завершения при закрытии сценария.</returns>
    static async Task<int> BusinessControl(int port, bool recovery = false)
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var api = new EngineControl(port, Console.ReadLine());
        var readings = new ConcurrentDictionary<string, int>();
        readings["cap-a"] = 20;
        readings["cap-b"] = 40;
        readings["cap-paid"] = 15;
        readings["direct"] = 10;
        long now = 100;
        var data = recovery ? RecoveryPlan() : ReleasePlan(BusinessPlan());
        data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 60, Warn = 80 });
        var plan = new SessionPlan(data);
        void Report(string key, string value)
        {
            if (key == "OBSERVED")
            {
                foreach (var hit in SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(value)))
                    Console.WriteLine("observed " + hit.Group + " " + hit.Exit + " " + hit.Domain);
            }
            else if (key == "USAGE")
            {
                var day = SettingsCodec.Read<TrafficDay>(Convert.FromBase64String(value));
                foreach (var mark in day.Alerts)
                    Console.WriteLine("warning " + mark);
            }
            else if (key == "CAPS" || key == "ROUTE" || key == "PARTIAL" || key == "ONLINE" || key == "DEGRADED")
                Console.WriteLine(key + " " + value.Replace('|', ' '));
        }
        var runtime = new ManagedRuntime(plan, api, Report,
            (tag, _) => Task.FromResult(new ExitReading(readings[tag])), () => Interlocked.Read(ref now),
            new[] { new TrafficSeed { Profile = "paid", Period = TrafficDates.Key(TrafficDates.Period(TrafficDates.Local(now), 1)) } });
        var signals = new WorkerSignals();
        var monitor = runtime.Run(cancel.Token, signals: signals);
        while (!monitor.IsCompleted)
        {
            var input = await Task.WhenAny(Task.Run(Console.ReadLine), monitor);
            if (input == monitor)
                break;
            var line = await (Task<string>)input;
            if (line == null)
                break;
            if (line == "route-lost" || line == "route-back")
            {
                signals.RoutesReady = line == "route-back";
                continue;
            }
            if (line == "storage-error")
            {
                signals.StopMetered();
                continue;
            }
            if (line == "new-period")
            {
                Interlocked.Add(ref now, 32 * 86400);
                continue;
            }
            var values = line.Split(' ');
            readings["cap-" + values[0]] = int.Parse(values[1]);
            Interlocked.Add(ref now, 60);
        }
        cancel.Cancel();
        try
        { await monitor; }
        catch (OperationCanceledException error) when (error.CancellationToken == cancel.Token) { }
        return 0;
    }
}
