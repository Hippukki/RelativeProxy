// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Проверки служебного HTTP-входа из клиента .NET 10 без TUN и изменения сетевых правил.
    /// </summary>
    internal static class DirectExitCheck
    {
        /// <summary>
        /// Проверить на настоящем ядре, что запрос авторизации служебного входа не считается сетевым сбоем.
        /// </summary>
        public static void CheckLocalChallenge()
        {
            if (!File.Exists(Engine.PathToExe) && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            {
                Console.WriteLine("Local HTTP challenge check skipped, provide desktop/engine/sing-box.exe before the build.");
                return;
            }

            using var target = new TcpListener(IPAddress.Loopback, 0);
            target.Start();
            var ports = new EnginePorts();
            var records = new List<string>();
            using (var engine = new Engine((kind, message) =>
            {
                if (kind != "NET" || !NetworkTrace.IsRecord(message) || message.Contains(ports.ProbeSecret))
                    throw new InvalidOperationException("Unsafe diagnostic record from local probe.");
                records.Add(message);
            }))
            {
                engine.Start(LocalProbe(ports, ((IPEndPoint)target.LocalEndpoint).Port));
                WaitForProbe(engine, ports.Probe);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var request = ExitReading.Request(ports, ExitRoute.Direct, false, deadline.Token);
                using var client = target.AcceptTcpClientAsync(deadline.Token).AsTask().GetAwaiter().GetResult();
                client.ReceiveTimeout = 4000;
                // До повторного CONNECT с подходящими реквизитами ядро не пропускает TLS к приёмнику.
                if (client.GetStream().ReadByte() != 0x16)
                    throw new InvalidOperationException("No TLS handshake after local proxy authentication.");
                deadline.Cancel();
                try { request.GetAwaiter().GetResult(); }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
                catch (HttpRequestException) when (deadline.IsCancellationRequested) { }
                engine.FlushDiagnostics(includeTotals: true);
            }

            if (!records.Any(row => row.Contains(" INFO event=ProbeChallenge count=")) ||
                records.Any(row => row.Contains("event=Failed ") || row.Contains("event=ProbeAuthFailed ")))
                throw new InvalidOperationException("Expected an informational local authentication challenge without a network failure.");
            Console.WriteLine("Local HTTP challenge and authenticated CONNECT passed on loopback.");
        }

        /// <summary>
        /// Оставить штатный вход проверки и направить его единственный разрешённый запрос на локальный порт.
        /// </summary>
        /// <param name="ports">Одноразовые порт и пароль служебного входа.</param>
        /// <param name="destination">Порт приёмника первого TLS-пакета на этом же компьютере.</param>
        /// <returns>Конфигурация без TUN, внешних DNS и доступных внешних выходов.</returns>
        static byte[] LocalProbe(EnginePorts ports, int destination)
        {
            var plan = new SessionPlan(new ClientSettings { Rest = RouteGroup.Default(false) });
            var managed = JObject.Parse(Encoding.UTF8.GetString(TunnelConfig.Managed(plan.Servers, plan.Routes, ports)));
            var probe = managed["inbounds"].Single(entry => (string)entry["tag"] == "probe");
            var rule = new
            {
                inbound = "probe", auth_user = ExitRoute.Direct, domain = TunnelConfig.TraceHost, port = 443,
                action = "route", outbound = ExitRoute.Direct, override_address = "127.0.0.1", override_port = destination
            };
            var config = new
            {
                log = managed["log"],
                inbounds = new[] { probe },
                outbounds = new[] { new { type = "block", tag = ExitRoute.Block }, new { type = "direct", tag = ExitRoute.Direct } },
                route = new { rules = new[] { rule }, final = ExitRoute.Block }
            };
            return Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(config));
        }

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
                Console.WriteLine("Desktop .NET 10 direct HTTPS probe passed. IP received. Country known: " +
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
