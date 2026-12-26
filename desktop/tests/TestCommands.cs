// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.IO;
using System.Net;

/// <remarks>Вспомогательные команды подключения тестовых стендов к клиентским реализациям.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Выбрать сценарий локального стенда по форме аргументов.
    /// </summary>
    /// <param name="args">Аргументы запуска тестового процесса.</param>
    /// <returns>Код завершения команды или отсутствие для продолжения основного набора.</returns>
    static int? RunCommand(string[] args) => args switch
    {
        ["--business-config"] => WriteManaged(ReleasePlan(BusinessPlan())),
        ["--business-config", "recovery"] => WriteManaged(RecoveryPlan()),
        ["--business-control", var port, "recovery"] => BusinessControl(int.Parse(port), true).GetAwaiter().GetResult(),
        ["--site-config"] => WriteManaged(ReleasePlan(SitePlan())),
        ["--business-control", var port] => BusinessControl(int.Parse(port)).GetAwaiter().GetResult(),
        ["--probe-config"] => WritePacket(TunnelConfig.Test(DemoServers()["b"], new EnginePorts())),
        ["--settings-v2"] => WriteSettingsSample(),
        ["--check-guard", var path] when OperatingSystem.IsWindows() => CheckGuardTransactions(path),
        ["--managed-config"] => WritePacket(TunnelConfig.Managed(DemoServers(), DemoRoutes(false), new EnginePorts())),
        ["--managed-control", var port] => ManagedControl.Run(int.Parse(port)).GetAwaiter().GetResult(),
        ["--read-network-trace"] => ReadNetworkTrace(),
        ["--emit", var scheme, ..] => WriteLegacyConfig(scheme, args.Length > 2 ? args[2] : null),
        ["--probe", var scheme, var host, var port, ..] => RunProxyProbe(scheme, host, port),
        ["--local-trace", _, _, ..] => LocalTrace(args),
        ["--catalog-frames"] => WriteBrowserFrames(false, true),
        ["--browser-frames"] => WriteBrowserFrames(false),
        ["--large-browser-frames"] => WriteBrowserFrames(true),
        ["--region-frame"] => WritePacket(RegionWire.Frame(SampleRegion().PacketFor(TrafficPlan.All))),
        ["--scoped-frame"] => WritePacket(RegionWire.Frame(SampleRegion().PacketFor(TrafficPlan.Sample()))),
        _ => null
    };

    /// <summary>
    /// Передать двоичный результат без текстового оформления.
    /// </summary>
    /// <param name="packet">Данные для вызывающего стенда.</param>
    /// <returns>Ноль после успешной записи.</returns>
    static int WritePacket(byte[] packet)
    {
        Console.OpenStandardOutput().Write(packet);
        return 0;
    }

    /// <summary>
    /// Собрать рабочую конфигурацию ядра из вымышленного сценария.
    /// </summary>
    /// <param name="settings">Тестовые назначения и профили.</param>
    /// <returns>Ноль после успешной записи.</returns>
    static int WriteManaged(ClientSettings settings)
    {
        var plan = new SessionPlan(settings);
        return WritePacket(TunnelConfig.Managed(plan.Servers, plan.Routes, new EnginePorts()));
    }

    /// <summary>
    /// Подготовить настройки Windows для проверки совместимости с Android.
    /// </summary>
    /// <returns>Ноль после успешной записи.</returns>
    static int WriteSettingsSample()
    {
        var demo = ClientSettings.Migrate(new[] { new ProfileSlot(3, "Рабочий") },
            slot => Sample(), 3, TrafficPlan.Sample());
        demo.Limits.Add(new TrafficLimit { Profile = demo.ActiveId, Bytes = 10000000000L });
        var source = new SubscriptionRecord { Name = "Подписка", Url = "https://sub.example/test" };
        demo.Subscriptions.Add(source);
        foreach (var server in DemoServers())
            demo.Connections.Add(new ConnectionRecord { Name = server.Key, Source = source.Id, Server = server.Value });
        demo.Validate();
        return WritePacket(SettingsCodec.Write(demo));
    }

    /// <summary>
    /// Передать сообщения для теста Native Messaging в Chrome.
    /// </summary>
    /// <param name="large">Проверить разбиение большого сообщения на несколько кадров.</param>
    /// <returns>Ноль после успешной записи.</returns>
    /// <param name="catalog">Включить типизированные условия V2Fly.</param>
    static int WriteBrowserFrames(bool large, bool catalog = false)
    {
        var message = new BrowserMessage(BrowserSample(large, catalog));
        var output = Console.OpenStandardOutput();
        foreach (var frame in message.Frames)
            output.Write(frame);
        return 0;
    }

    /// <summary>
    /// Проверить макеты структур и принятие фильтров WFP с откатом транзакций.
    /// </summary>
    /// <param name="path">Путь к тестовой программе для условий разделения.</param>
    /// <returns>Ноль после успешных проверок.</returns>
    static int CheckGuardTransactions(string path)
    {
        Guard.ValidateLayout();
        ulong luid = 0;
        foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            if (Guard.ConvertInterfaceAliasToLuid(adapter.Name, out luid) == 0 && luid != 0)
                break;
        Check(luid != 0, "Test interface");
        Guard.CheckRules(luid);
        Guard.CheckSplit(luid, Path.GetFullPath(path));
        Console.WriteLine("WFP accepted the protected policies. Test transactions rolled back.");
        return 0;
    }

    /// <summary>
    /// Собрать прежний формат туннеля для проверки отдельных вариантов разделения.
    /// </summary>
    /// <param name="scheme">Протокол тестового прокси.</param>
    /// <param name="variant">Набор правил или отсутствие для полного туннеля.</param>
    /// <returns>Ноль после успешной записи.</returns>
    static int WriteLegacyConfig(string scheme, string variant)
    {
        var policy = variant switch
        {
            null => TrafficPlan.All,
            "twitch" => new TrafficPlan(true, new[] { new RouteEntry(false, false, "twitch.tv") }),
            "twitch-explicit" => new TrafficPlan(true, new[]
            {
                new RouteEntry(false, false, "twitch.tv"),
                new RouteEntry(false, true, "chatgpt.com")
            }),
            "twitch-direct" => new TrafficPlan(true, new[]
            {
                new RouteEntry(false, false, "twitch.tv"),
                new RouteEntry(false, false, "chatgpt.com"),
                new RouteEntry(false, true, "auth.openai.com")
            }),
            "sites" => new TrafficPlan(false, new[] { new RouteEntry(false, true, "пример.рф") }),
            "apps" => new TrafficPlan(true, new[] { new RouteEntry(true, false, "Video (x64)+.exe") }),
            _ => TrafficPlan.Sample()
        };
        return WritePacket(TunnelConfig.Build(Sample(scheme), IPAddress.Parse("192.0.2.35"), policy));
    }

    /// <summary>
    /// Проверить тестовый сервер через локальную петлю с безопасной диагностикой.
    /// </summary>
    /// <param name="scheme">Протокол прокси.</param>
    /// <param name="host">Имя в тестовом сертификате.</param>
    /// <param name="port">Локальный порт сервера.</param>
    /// <returns>Ноль при успехе и единица при отказе.</returns>
    static int RunProxyProbe(string scheme, string host, string port)
    {
        try
        {
            Probe.CheckProxy(Sample(scheme, host, port), IPAddress.Loopback);
            return 0;
        }
        catch (DisplayError ex)
        {
            Console.WriteLine(ex.Diagnostic.Format(DateTime.UtcNow));
            return 1;
        }
    }
}
