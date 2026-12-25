// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Необязательная внешняя проверка клиента .NET Framework без TUN и изменения сетевых правил.
    /// </summary>
    internal static class DirectExitCheck
    {
        /// <summary>
        /// Оставить только локальный порт измерения и получить ответ через штатный код клиента.
        /// </summary>
        public static void Run()
        {
            var ports = new EnginePorts();
            var plan = new SessionPlan(new ClientSettings { Rest = RouteGroup.Default(false) });
            var json = JObject.Parse(Encoding.UTF8.GetString(TunnelConfig.Managed(plan.Servers, plan.Routes, ports)));
            var probe = json["inbounds"].Single(entry => (string)entry["tag"] == "probe");
            json["inbounds"] = new JArray(probe);
            json.Remove("services");
            json["route"]["auto_detect_interface"] = false;
            var events = new HashSet<string>();
            using (var engine = new Engine((kind, message) => Collect(events, kind, message)))
            {
                engine.Start(Encoding.UTF8.GetBytes(json.ToString(Formatting.None)));
                WaitForProbe(engine, ports.Probe);
                var result = ExitReading.Measure(ports, ExitRoute.Direct, CancellationToken.None).GetAwaiter().GetResult();
                if (!result.Available)
                {
                    engine.FlushDiagnostics();
                    string reason = events.Count == 0 ? "no engine event" : string.Join(", ", events);
                    throw new InvalidOperationException("HTTPS exit check failed (" + reason + ").");
                }
                if (result.Exit == null)
                    throw new InvalidOperationException("HTTPS succeeded but the trace did not include a valid exit address.");
                Console.WriteLine("Desktop .NET Framework direct HTTPS probe passed. IP received. Country known: " +
                    (result.Exit.Country != null));
            }
        }

        /// <summary>
        /// Сохранить только категории событий ядра без узлов, адресов, имён процессов и содержимого ответа.
        /// </summary>
        /// <param name="events">Отдельный набор категорий текущей пробы.</param>
        /// <param name="kind">Тип отчёта сетевого процесса.</param>
        /// <param name="message">Очищенная запись диагностики.</param>
        static void Collect(ISet<string> events, string kind, string message)
        {
            if (kind != "NET" || !NetworkTrace.IsRecord(message))
                return;
            foreach (var field in message.Split(' '))
                if (field.StartsWith("event=", StringComparison.Ordinal))
                    events.Add(field.Substring("event=".Length));
        }

        /// <summary>
        /// Дождаться приёма соединений в пределах ограниченного времени.
        /// </summary>
        /// <param name="engine">Запущенный экземпляр ядра.</param>
        /// <param name="port">Тестовый порт на loopback.</param>
        static void WaitForProbe(Engine engine, int port)
        {
            var elapsed = Stopwatch.StartNew();
            while (engine.Running && elapsed.ElapsedMilliseconds < 8000)
            {
                using (var socket = new TcpClient())
                {
                    try
                    {
                        socket.Connect(IPAddress.Loopback, port);
                        return;
                    }
                    catch (SocketException) { Thread.Sleep(120); }
                }
            }
            throw new TimeoutException("Local probe did not start");
        }
    }
}
