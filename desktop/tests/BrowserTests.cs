// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <remarks>Передача правил Desktop в Chrome без реальных профилей и внешней сети.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Сформировать пример из тех же групп, что и у сетевого стенда.
    /// </summary>
    /// <param name="large">Включить большую таблицу доменов для проверки границ кадров.</param>
    /// <param name="catalog">Использовать выпуск B с точными условиями.</param>
    /// <returns>Два независимых региона, прямые исключения и вложенный домен.</returns>
    static string BrowserSample(bool large, bool catalog = false)
    {
        var settings = catalog ? ReleasePlan(BusinessPlan()) : BusinessPlan();
        if (large)
            for (int index = 0; index < 1850; index++)
                settings.Groups[0].Items.Add(new RouteMember("domain", "catalog-" + index + ".large.example"));
        return ProjectBrowser(settings);
    }

    /// <summary>
    /// Три категории из стартового выпуска с более чем тысячей точных хостов.
    /// </summary>
    /// <returns>Пакет с одним подтверждённым регионом и прямым общим маршрутом.</returns>
    static string BrowserCategories()
    {
        var settings = BusinessPlan();
        var video = settings.Groups.Single(group => group.Id == "video");
        settings.Groups.RemoveAll(group => group != video);
        video.Items.Clear();
        foreach (var id in new[] { "category-game-platforms-download", "category-stun", "category-public-tracker" })
            video.Items.Add(new RouteMember("service", id));
        settings.Catalog = null;
        settings.Catalog = CatalogDirectory.Seed.Value.Pin(settings);
        var plan = new SessionPlan(settings);
        Check(plan.Index.Entries.Count() == 1119, "All conditions from the pinned release reach the projection");
        return ProjectBrowser(settings);
    }

    /// <summary>
    /// Соединяет действующие правила и тестовые показания выходов.
    /// </summary>
    /// <param name="settings">Настройки стенда.</param>
    /// <returns>Сообщение Desktop для расширения.</returns>
    static string ProjectBrowser(ClientSettings settings)
    {
        var projection = new BrowserProjection(new SessionPlan(settings));
        var selected = new Dictionary<string, string>
        {
            ["video"] = "a",
            ["work"] = "paid",
            ["bank"] = ExitRoute.Direct,
            ["exception"] = ExitRoute.Direct,
            [ExitRoute.Default] = ExitRoute.Direct
        };
        var readings = new Dictionary<string, ExitReading>
        {
            ["a"] = new ExitReading(36, ExitInfo.Decode("203.0.113.42,NL")),
            ["paid"] = new ExitReading(62, ExitInfo.Decode("203.0.113.43,JP"))
        };
        var japan = SampleJson.Replace("NL", "JP").Replace("113.42", "113.43")
            .Replace("Europe/Amsterdam", "Asia/Tokyo").Replace("52.37", "35.67").Replace("4.895", "139.65");
        return projection.Packet(selected, readings, new Dictionary<string, RegionData>
        {
            ["a"] = SampleRegion(),
            ["paid"] = RegionData.Parse(Encoding.UTF8.GetBytes(japan), readings["paid"].Exit)
        });
    }

    /// <summary>
    /// Проверить границы сообщений, отсутствие секретов, отзыв координат и отключение связи.
    /// </summary>
    static void CheckBrowser()
    {
        CheckBrowserProjection();
        CheckBrowserRegionEvents();
        CheckBrowserSignals();
    }

    /// <summary>
    /// Сравнить опубликованные поля и собрать крупный ответ из кадров Native Messaging.
    /// </summary>
    static void CheckBrowserProjection()
    {
        var message = BrowserSample(false);
        Check(!message.Contains("203.0.") && !message.Contains(".exe") && !message.Contains("proxy.test") &&
            !message.Contains("password") && !message.Contains("demo") && !message.Contains("paid") &&
            !message.Contains("ignored"), "Chrome receives only the browser projection");
        using (var document = JsonDocument.Parse(message))
        {
            var browser = document.RootElement.GetProperty("browser");
            Check(browser.GetProperty("version").GetInt32() == 2 &&
                browser.GetProperty("routes").GetArrayLength() == 4, "No unrelated application rules");
            Check(document.RootElement.GetProperty("state").GetString() == "pending",
                "An older extension must not apply a global region");
        }
        var wide = BrowserSample(true);
        var parts = new BrowserMessage(wide);
        Check(parts.Frames.Length > 1 && parts.Frames.All(frame => frame.Length <= RegionWire.Limit + 4),
            "No Native Messaging frame exceeds the existing limit");
        var merged = new MemoryStream();
        foreach (var frame in parts.Frames)
        {
            using var document = JsonDocument.Parse(frame.AsMemory(4));
            merged.Write(document.RootElement.GetProperty("data").GetBytesFromBase64());
        }
        Check(Encoding.UTF8.GetString(merged.ToArray()) == wide, "Large projection is transferred intact");
    }

    /// <summary>
    /// Проверить обновление и очистку региона без возврата запоздалых результатов после смены выхода.
    /// </summary>
    static void CheckBrowserRegionEvents()
    {
        var browserPlan = BusinessPlan();
        var selected = new Dictionary<string, string>
        {
            ["video"] = "a",
            ["work"] = ExitRoute.Block,
            ["exception"] = ExitRoute.Direct,
            [ExitRoute.Default] = ExitRoute.Direct
        };
        var readings = new Dictionary<string, ExitReading>
        {
            ["a"] = new ExitReading(36, ExitInfo.Decode("203.0.113.42,NL"))
        };
        int generation = 0;
        var requests = new List<string>();
        var waiting = new TaskCompletionSource<byte[]>();
        Task<byte[]> Lookup(string tag, CancellationToken token)
        {
            requests.Add(tag);
            return requests.Count == 1 ? Task.FromResult(Encoding.UTF8.GetBytes(SampleJson)) : waiting.Task;
        }
        using var regions = new BrowserRegions(new SessionPlan(browserPlan), () => generation, Lookup);
        Check(regions.Update(true, 100, selected, readings) == null && requests.Count == 0,
            "No region lookup without a connected browser");
        generation = 1;
        Check(regions.Update(false, 101, selected, readings).Contains("Europe/Amsterdam") &&
            requests.SequenceEqual(new[] { "cap-a" }), "Only active, allowed browser exits receive checks");
        Check(regions.Update(true, 102, selected, readings) == null, "Stable readings do not re-register scripts");
        readings["a"] = new ExitReading(26, ExitInfo.Decode("203.0.113.44,NL"));
        Check(!regions.Update(true, 104, selected, readings).Contains("Europe/Amsterdam"),
            "IP rotation immediately revokes the previous region");
        selected["video"] = ExitRoute.Block;
        Check(regions.Update(true, 105, selected, readings).Contains("blocked"), "Stopped group retains its rule");
        waiting.SetResult(Encoding.UTF8.GetBytes(SampleJson));
        Check(regions.Update(false, 106, selected, readings) == null, "No stale reply after failover");
        generation = 0;
        Check(regions.Update(false, 107, selected, readings) == null, "Disconnect clears region state");
        browserPlan.Groups.Single(group => group.Id == "bank").Items.Add(new RouteMember("windows", "chrome.exe"));
        var direct = new BrowserProjection(new SessionPlan(browserPlan));
        selected["bank"] = ExitRoute.Direct;
        selected["video"] = "a";
        Check(direct.Outputs(selected).Count == 0, "An always-direct browser must not contact GeoJS");
        var packet = direct.Packet(selected, readings, new Dictionary<string, RegionData>());
        Check(!packet.Contains("youtube") && packet.Contains("always"), "Direct application priority removes dormant domains");
    }

    /// <summary>
    /// Отделить изменение интереса расширения к регионам от явной команды отключения.
    /// </summary>
    static void CheckBrowserSignals()
    {
        var signals = new List<bool>();
        using var commands = new MemoryStream(new[] { SessionProtocol.BrowserOn, SessionProtocol.BrowserOff, SessionProtocol.Stop });
        Check(SessionProtocol.ReadStop(commands, signals.Add) == SessionProtocol.Stop &&
            signals.SequenceEqual(new[] { true, false }), "Browser interest does not disconnect the tunnel");
        using var lost = new MemoryStream(new[] { SessionProtocol.BrowserOn });
        Check(SessionProtocol.ReadStop(lost, signals.Add) != SessionProtocol.Stop, "A browser event is never a manual disconnect");
    }
}
