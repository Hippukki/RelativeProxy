// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <remarks>Проверки переноса используют локальный адрес и демонстрационные профили.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Подготовить пакет для тестового телефона.
    /// </summary>
    /// <param name="withRules">Признак включения правил.</param>
    /// <returns>Байты пакета RP1.</returns>
    static byte[] PortableSample(bool withRules)
    {
        return TransferPacket.Encode(new[]
        {
            new KeyValuePair<string, Profile>("Рабочий", Sample()),
            new KeyValuePair<string, Profile>("Второй", Sample("http", "10.0.2.2", "8081", "alice", "sample"))
        }, withRules ? TrafficPlan.Sample() : null);
    }

    /// <summary>
    /// Проверить допустимые сети и состав пакета передачи.
    /// </summary>
    static void CheckPair()
    {
        var addr = new PairNetwork("Home", IPAddress.Parse("192.168.10.13"), IPAddress.Parse("255.255.255.0"));
        Check(addr.Contains(IPAddress.Parse("192.168.10.17")), "same network");
        foreach (var ip in new[] { "192.168.11.17", "192.168.10.13", "10.1.1.3", "172.32.0.3", "8.8.8.8", "127.0.0.1", "::1" })
            Check(!addr.Contains(IPAddress.Parse(ip)), "not this LAN");
        using (var json = JsonDocument.Parse(PortableSample(true)))
        {
            var root = json.RootElement;
            Check(root.GetProperty("version").GetInt32() == 1, "v1");
            Check(root.GetProperty("profiles")[0].GetProperty("password").GetString() == Sample().Password, "password preserved");
            Check(root.GetProperty("rules").GetProperty("items").GetArrayLength() == 6, "all routes");
        }
        Check(!Encoding.UTF8.GetString(PortableSample(false)).Contains("rules"), "opt out of routes");
        var noProfiles = Array.Empty<KeyValuePair<string, Profile>>();
        using (var json = JsonDocument.Parse(TransferPacket.Encode(noProfiles, TrafficPlan.All)))
        {
            var root = json.RootElement;
            var rules = root.GetProperty("rules");
            Check(root.GetProperty("profiles").GetArrayLength() == 0 && rules.GetProperty("defaultProxy").GetBoolean() &&
                rules.GetProperty("items").GetArrayLength() == 0, "An explicit empty plan replaces the phone's routes");
        }
        Check(Rejected(() => TransferPacket.Encode(new[] { new KeyValuePair<string, Profile>("Missing", null) }, null)),
            "A deleted profile cancels the transfer");
    }

    /// <summary>
    /// Провести обмен с тестовым телефоном через локальный интерфейс.
    /// </summary>
    /// <returns>Ноль при передаче и единица при отказе.</returns>
    static int LocalPair()
    {
        using (var session = new PairServer(new PairNetwork("local", IPAddress.Loopback, IPAddress.Parse("255.0.0.0"))))
        {
            Console.WriteLine(session.Qr.Replace("127.0.0.1", "10.0.2.2"));
            int builds = 0;
            var ok = session.Serve(code =>
            {
                Console.WriteLine(code);
                if (Console.ReadLine() == code)
                    session.Allow();
                else
                    session.Dispose();
            }, () =>
            {
                builds++;
                return PortableSample(true);
            });
            Console.WriteLine("built=" + builds);
            return ok ? 0 : 1;
        }
    }
}
