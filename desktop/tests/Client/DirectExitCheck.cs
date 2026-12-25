// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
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
            using (var engine = new Engine())
            {
                engine.Start(Encoding.UTF8.GetBytes(json.ToString(Formatting.None)));
                WaitForProbe(engine, ports.Probe);
                var result = ExitReading.Measure(ports, ExitRoute.Direct, CancellationToken.None).GetAwaiter().GetResult();
                if (!result.Available || result.Exit == null)
                    throw new InvalidOperationException("The production HTTPS measurement could not confirm the exit.");
                Console.WriteLine("Desktop .NET Framework direct HTTPS probe passed. IP received. Country known: " +
                    (result.Exit.Country != null));
            }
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
