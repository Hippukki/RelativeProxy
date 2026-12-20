using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    internal sealed class TrafficPlan
    {
        public const int Limit = 128, MaxBytes = 65536;
        public static readonly TrafficPlan All = new TrafficPlan(true, new RouteEntry[0]);
        public readonly bool DefaultProxy;
        public readonly IReadOnlyList<RouteEntry> Items;
        public bool Split => !DefaultProxy || Items.Any(rule => !rule.Proxy);
        public string Label => !Split ? "Всё через прокси" : DefaultProxy ? "С исключениями" : "Только выбранные";

        public TrafficPlan(bool useProxy, IEnumerable<RouteEntry> items)
        {
            var entries = items.ToArray();
            if (entries.Length > Limit)
                throw new DisplayError("Для обоих списков действует общий лимит в 128 правил.");
            if (entries.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Length)
                throw new DisplayError("Для этого сайта или приложения уже есть правило. Перенесите его в нужный список.");
            if (!useProxy && !entries.Any(x => x.Proxy))
                throw new DisplayError("Добавьте хотя бы один сайт или приложение в список «Через прокси».");
            Items = Array.AsReadOnly(entries);
            DefaultProxy = useProxy;
        }

        public RouteEntry Match(string app, string domain)
        {
            if (!string.IsNullOrEmpty(domain))
            {
                var match = Items.Where(x => !x.App && (domain.Equals(x.Name, StringComparison.OrdinalIgnoreCase) ||
                    domain.EndsWith("." + x.Name, StringComparison.OrdinalIgnoreCase))).OrderByDescending(x => x.Depth).FirstOrDefault();
                if (match != null)
                    return match;
            }
            return Items.FirstOrDefault(x => x.App && x.Name.Equals(app, StringComparison.OrdinalIgnoreCase));
        }

        public bool BrowserDefault => Match("chrome.exe", null)?.Proxy ?? DefaultProxy;
        public bool BrowserUsed => BrowserDefault || Items.Any(rule => !rule.App && rule.Proxy);

        public byte[] Encode() => TrafficPlanCodec.Encode(this);

        public static TrafficPlan Decode(byte[] data) => TrafficPlanCodec.Decode(data);

        public static TrafficPlan Sample()
        {
            return new TrafficPlan(false, new[]
            {
                new RouteEntry(true, true, "chrome.exe"),
                new RouteEntry(true, false, "player.exe"),
                new RouteEntry(false, true, "example.test"),
                new RouteEntry(false, false, "files.example.test"),
                new RouteEntry(false, true, "secure.files.example.test"),
                new RouteEntry(false, false, "local.test")
            });
        }
    }
}
