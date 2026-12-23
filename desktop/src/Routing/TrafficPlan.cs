using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    internal sealed class TrafficPlan
    {
        public const int Limit = 128, MaxBytes = 65536;
        public static readonly TrafficPlan All = new TrafficPlan(true, Array.Empty<RouteEntry>());
        public readonly bool DefaultProxy, Split;

        // The editor, stored plan and Chrome packet preserve the user's order.
        public readonly IReadOnlyList<RouteEntry> Items, Domains, Applications;
        public readonly IReadOnlyList<RouteEntry> DomainsByPriority;
        public readonly bool BrowserDefault, BrowserUsed;
        public readonly bool AllAppsProxied, ProxyForUnknownApp;
        public bool UseDomainRules => Split && Domains.Count > 0;
        public string Label => !Split ? "Всё через прокси" : DefaultProxy ? "С исключениями" : "Только выбранные";

        internal static void CheckLimit(int count)
        {
            if (count > Limit)
                throw new DisplayError("Для обоих списков действует общий лимит в " + Limit + " правил.");
        }

        public TrafficPlan(bool useProxy, IEnumerable<RouteEntry> items)
        {
            var entries = items.ToArray();
            CheckLimit(entries.Length);
            if (entries.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Length)
                throw new DisplayError("Для этого сайта или приложения уже есть правило. Перенесите его в нужный список.");
            if (!useProxy && !entries.Any(x => x.Proxy))
                throw new DisplayError("Добавьте хотя бы один сайт или приложение в список «Через прокси».");

            Items = Array.AsReadOnly(entries);
            Domains = Array.AsReadOnly(entries.Where(rule => !rule.App).ToArray());
            Applications = Array.AsReadOnly(entries.Where(rule => rule.App).ToArray());
            DomainsByPriority = Array.AsReadOnly(Domains.OrderByDescending(rule => rule.Depth).ToArray());
            DefaultProxy = useProxy;
            Split = !DefaultProxy || Items.Any(rule => !rule.Proxy);
            AllAppsProxied = DefaultProxy && Applications.All(app => app.Proxy);
            ProxyForUnknownApp = DefaultProxy || Applications.Any(app => app.Proxy);
            BrowserDefault = Match("chrome.exe", null)?.Proxy ?? DefaultProxy;
            BrowserUsed = BrowserDefault || Domains.Any(rule => rule.Proxy);
        }

        public RouteEntry Match(string app, string domain)
        {
            if (!string.IsNullOrEmpty(domain))
            {
                var match = DomainsByPriority.FirstOrDefault(rule => rule.MatchesDomain(domain));
                if (match != null)
                    return match;
            }
            return app == null ? null :
                Applications.FirstOrDefault(rule => rule.Name.Equals(app, StringComparison.OrdinalIgnoreCase));
        }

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
