// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.Net;
using System.Linq;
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
        var settings = TransferSample();
        var before = SettingsCodec.Write(settings);
        var ids = new[] { "paid", "a" };
        var bundle = new TransferBundle(settings, ids, true, Array.Empty<string>(), true);
        var text = Encoding.UTF8.GetString(TransferPacket.Encode(bundle));
        Check(!text.Contains("private-source-token") && !text.Contains("not-selected") && !text.Contains("source-warning"),
            "No access URL, unselected credentials or diagnostics");
        Check(bundle.Settings.Subscriptions.Single().Url == null && !bundle.Settings.Subscriptions.Single().Auto,
            "Offline copy is not allowed to refresh");
        Check(bundle.Missing.Single().Id == "b" && bundle.Settings.Limits.Single().Profile == "paid" &&
            bundle.Settings.ExcludedApps.Count == 0, "Manual mapping and local-only exclusions");
        Check(SettingsCodec.Write(settings).SequenceEqual(before) && settings.Revision != bundle.Settings.Revision,
            "Projection does not change the original");
        var approved = new TransferBundle(settings, ids, false, new[] { "source" }, false);
        Check(approved.Settings.Groups.Count == 0 && approved.Settings.Pools.Count == 0 && approved.Settings.Limits.Count == 0 &&
            approved.Settings.Subscriptions.Single().Url == settings.Subscriptions.Single().Url && approved.Missing.Length == 0,
            "Explicit link access is independent from rules and caps");
        Check(Rejected(() => new TransferBundle(settings, Array.Empty<string>(), false, Array.Empty<string>(), false)),
            "No empty transfer");
        Check(Rejected(() => new TransferBundle(settings, new[] { "gone" }, true, Array.Empty<string>(), false)),
            "Changed selection cannot send another profile");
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
    /// Подготовить вымышленную подписку, оплачиваемый профиль, правила и ограничение.
    /// </summary>
    /// <returns>Данные до согласования состава пакета.</returns>
    static ClientSettings TransferSample()
    {
        var data = BusinessPlan();
        data.Subscriptions.Add(new SubscriptionRecord
        {
            Id = "source", Name = "Север", Url = "https://provider.example/private-source-token",
            Auto = true, Result = "source-warning"
        });
        foreach (var c in data.Connections.Where(c => c.Id != "paid"))
        {
            c.Source = "source";
            c.Server = new ServerSpec("hysteria2", c.Id + ".example", 443, c.Id == "a" ? "fixture" : "not-selected");
            c.Name = c.Id == "a" ? "Берлин" : "Хельсинки";
            c.Favorite = c.Id == "a";
        }
        data.Active.Name = "Рабочий";
        data.Active.Server = new ServerSpec(Sample());
        data.Active.Slot = 1;
        data.ExcludedApps.Add("custom.local");
        data.Limits.Add(new TrafficLimit { Profile = "paid", Bytes = 10000000000 });
        return data;
    }

    /// <summary>
    /// Провести обмен с тестовым телефоном через локальный интерфейс.
    /// </summary>
    /// <returns>Ноль при передаче и единица при отказе.</returns>
    /// <param name="extended">Проверить передачу расширенного пакета с отдельным доступом к источнику.</param>
    static int LocalPair(bool extended)
    {
        using (var session = new PairServer(new PairNetwork("local", IPAddress.Loopback, IPAddress.Parse("255.0.0.0")), extended))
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
                if (extended)
                    return TransferPacket.Encode(new TransferBundle(TransferSample(), new[] { "a", "paid" }, true,
                        new[] { "source" }, true));
                return PortableSample(true);
            });
            Console.WriteLine("built=" + builds);
            return ok ? 0 : 1;
        }
    }
}
