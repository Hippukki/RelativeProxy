// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Жизненный цикл управляемых выходов сохраняет ту же защиту при отказе TUN или процесса ядра.</remarks>
    internal sealed partial class Session
    {
        /// <summary>
        /// Запустить один адаптер, открыть временный доступ ядру и удерживать защиту до штатной остановки.
        /// </summary>
        /// <param name="plan">Проверенные назначения сеанса.</param>
        /// <param name="ports">Порты и временные ключи текущего запуска.</param>
        /// <param name="budgets">Данные расчётных периодов защищённых профилей.</param>
        /// <param name="stop">Задача чтения команды отключения.</param>
        /// <param name="report">Получатель безопасных сообщений о состоянии.</param>
        /// <param name="signals">Состояние подписки расширения и доступности архива.</param>
        /// <param name="adapterName">Свободное имя TUN для этого сеанса.</param>
        static void RunManaged(SessionPlan plan, EnginePorts ports, TrafficSeed[] budgets, Task<int> stop,
            Action<string, string> report, WorkerSignals signals, string adapterName)
        {
            try
            {
                report("GUARD", "Прямой выход приложений закрыт. Запускаем сетевое ядро…");
                using (Engine.OpenVerified())
                using (var engine = new Engine(report, adapterName))
                {
                    engine.Start(TunnelConfig.Managed(plan.Servers, plan.Routes, ports, adapterName));
                    var luid = engine.WaitAdapter(() => stop.IsCompleted);
                    if (stop.IsCompleted)
                        return;
                    using (Guard.AllowManaged(luid, Engine.PathToExe))
                    using (var api = new EngineControl(ports.Api, ports.ApiSecret))
                    using (var regions = new BrowserRegions(plan, signals.BrowserConnection,
                        (tag, token) => ExitReading.Request(ports, tag, true, token)))
                    using (var cancel = new CancellationTokenSource())
                    {
                        signals.RoutesReady = RouteCheck.UsesTunnel(luid, RouteCheck.InterfaceFor);
                        report("STARTING", "Проверяем каждый выход отдельно…");
                        var runtime = new ManagedRuntime(plan, ports, api, report, budgets);
                        var monitor = Task.Run(() => runtime.Run(cancel.Token, regions, signals));
                        try
                        {
                            var guard = Stopwatch.StartNew();
                            while (!stop.Wait(200))
                            {
                                if (!engine.Running)
                                    throw new DisplayError(engine.Error, EventId.EngineExited);
                                if (monitor.IsCompleted)
                                {
                                    monitor.GetAwaiter().GetResult();
                                    throw new DisplayError("Связь с сетевым ядром потеряна.", EventId.EngineExited);
                                }
                                engine.FlushDiagnostics();
                                if (guard.ElapsedMilliseconds < 2000)
                                    continue;
                                VerifyProtection(adapterName, luid);
                                signals.RoutesReady = RouteCheck.UsesTunnel(luid, RouteCheck.InterfaceFor);
                                guard.Restart();
                            }
                        }
                        finally
                        {
                            cancel.Cancel();
                            try { monitor.Wait(3000); }
                            catch (AggregateException) { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!stop.IsCompleted)
                    HoldProtectionUntilStop(ex, stop, report);
            }
        }
    }
}
