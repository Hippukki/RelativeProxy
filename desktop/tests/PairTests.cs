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
        CheckTransferSelection();
        CheckExtendedTransfer();
        CheckPairNetwork();
        CheckLegacyTransfer();
    }

    /// <summary>
    /// Проверить, что разрешённый состав нельзя расширить или заменить после просмотра.
    /// </summary>
    static void CheckTransferSelection()
    {
        var data = TransferSample();
        var manual = new[] { "paid" };
        var chosen = new[] { "paid", "a" };
        var access = new[] { "source" };
        var none = Array.Empty<string>();

        Check(Rejected(() => new TransferSelection(data, none, true, false, none, false)),
            "No transfer without any profiles or rules");
        Check(Rejected(() => new TransferSelection(data, manual, true, true, access, false)),
            "A link requires a selected server of the same subscription");
        Check(Rejected(() => new TransferSelection(data, chosen, true, false, new[] { "missing" }, false)),
            "No implicit replacement of an unknown source");
        Check(Rejected(() => new TransferSelection(data, manual, false, true, none, false)),
            "RP1 rejects incompatible routing rules instead of discarding them");
        Check(Rejected(() => new TransferSelection(data, chosen, false, false, none, false)),
            "RP1 cannot include subscription servers");
        Check(Rejected(() => new TransferSelection(data, manual, false, false, access, false)),
            "RP1 cannot include a link");
        Check(Rejected(() => new TransferSelection(data, manual, false, false, none, true)),
            "RP1 cannot include limits");

        var styled = new ClientSettings();
        styled.Rest.GroupColor = "mint";
        Check(Rejected(() => new TransferSelection(styled, none, false, true, none, false)),
            "RP1 cannot discard manual group colors");

        var legacy = new TransferSelection(data, manual, false, false, none, false);
        using (var packet = JsonDocument.Parse(legacy.Encode(data)))
        {
            var root = packet.RootElement;
            Check(root.GetProperty("version").GetInt32() == 1 && root.GetProperty("profiles").GetArrayLength() == 1 &&
                !root.TryGetProperty("rules", out _), "Old phones can receive a manual profile without unsupported groups");
        }

        var extended = new TransferSelection(data, chosen, true, true, access, true);
        chosen[1] = "b";
        access[0] = "another";
        Check(extended.Selected(data).Any(server => server.Id == "a") &&
            !extended.Selected(data).Any(server => server.Id == "b"), "Later UI edits cannot change the approved servers");
        Check(Encoding.UTF8.GetString(extended.Encode(data)).Contains("private-source-token") &&
            !extended.Summary.Contains("private-source-token"), "Only the approved RP2 packet includes the URL");

        data.Revision = ClientSettings.NewId();
        Check(Rejected(() => extended.Encode(data)) && Rejected(() => legacy.Encode(data)),
            "A different revision after code verification cancels both transfers");
    }

    /// <summary>
    /// Проверить передачу связей, лимитов и ссылки подписки по отдельному согласию.
    /// </summary>
    static void CheckExtendedTransfer()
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
        var old = settings.Copy();
        old.Single = true;
        var migrated = new TransferBundle(old, ids, true, Array.Empty<string>(), false);
        Check(migrated.Settings.ActiveId == null && !migrated.Settings.Single && migrated.Settings.Rest.Reference == "paid" &&
            migrated.Settings.Groups.Single().AlwaysDirect && migrated.Missing.Length == 0,
            "The confirmed transfer includes the effective default and exceptions without reviving dormant rules");
        var approved = new TransferBundle(settings, ids, false, new[] { "source" }, false);
        Check(!approved.Settings.Subscriptions.Single().SendDeviceId && settings.Subscriptions.Single().SendDeviceId,
            "The phone needs its own device binding consent even when receiving the URL");
        Check(approved.Settings.Groups.Count == 0 && approved.Settings.Pools.Count == 0 && approved.Settings.Limits.Count == 0 &&
            approved.Settings.Subscriptions.Single().Url == settings.Subscriptions.Single().Url && approved.Missing.Length == 0,
            "Explicit link access is independent from rules and caps");
        Check(Rejected(() => new TransferBundle(settings, Array.Empty<string>(), false, Array.Empty<string>(), false)),
            "No empty transfer");
        Check(Rejected(() => new TransferBundle(settings, new[] { "gone" }, true, Array.Empty<string>(), false)),
            "Changed selection cannot send another profile");
    }

    /// <summary>
    /// Проверить, что получатель находится в той же частной подсети.
    /// </summary>
    static void CheckPairNetwork()
    {
        var addr = new PairNetwork("Home", IPAddress.Parse("192.168.10.13"), IPAddress.Parse("255.255.255.0"));
        Check(addr.Contains(IPAddress.Parse("192.168.10.17")), "same network");
        foreach (var ip in new[] { "192.168.11.17", "192.168.10.13", "10.1.1.3", "172.32.0.3", "8.8.8.8", "127.0.0.1", "::1" })
            Check(!addr.Contains(IPAddress.Parse(ip)), "not this LAN");
    }

    /// <summary>
    /// Проверить совместимость отправителя с первой версией протокола.
    /// </summary>
    static void CheckLegacyTransfer()
    {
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
        var data = ReleasePlan(BusinessPlan());
        var video = data.Groups.Single(group => group.Id == "video");
        video.GroupIcon = "rocket";
        video.GroupColor = "mint";
        data.Rest.GroupColor = "blue";
        data.PreviousCatalog = Fixture("catalog-v1.json");
        data.Subscriptions.Add(new SubscriptionRecord
        {
            Id = "source",
            Name = "Север",
            Url = "https://provider.example/private-source-token",
            Auto = true,
            SendDeviceId = true,
            Result = "source-warning"
        });
        foreach (var connection in data.Connections.Where(record => record.Id != "paid"))
        {
            connection.Source = "source";
            connection.Server = new ServerSpec("hysteria2", connection.Id + ".example", 443,
                connection.Id == "a" ? "fixture" : "not-selected");
            connection.Name = connection.Id == "a" ? "Берлин" : "Хельсинки";
            connection.Favorite = connection.Id == "a";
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
