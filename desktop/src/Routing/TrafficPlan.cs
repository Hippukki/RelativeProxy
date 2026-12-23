// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Неизменяемый набор проверенных правил маршрутизации.
    /// </summary>
    internal sealed class TrafficPlan
    {
        /// <summary>
        /// Общий предел числа правил в обоих списках.
        /// </summary>
        public const int Limit = 128;

        /// <summary>
        /// Предельный размер бинарного представления в байтах.
        /// </summary>
        public const int MaxBytes = 65536;

        /// <summary>
        /// Полный туннель без исключений.
        /// </summary>
        public static readonly TrafficPlan All = new TrafficPlan(true, Array.Empty<RouteEntry>());

        /// <summary>
        /// Признак проксирования трафика по умолчанию.
        /// </summary>
        public readonly bool DefaultProxy;

        /// <summary>
        /// Признак наличия прямого маршрута.
        /// </summary>
        public readonly bool Split;

        /// <summary>
        /// Правила в порядке редактора.
        /// </summary>
        public readonly IReadOnlyList<RouteEntry> Items;

        /// <summary>
        /// Доменные правила в порядке передачи браузеру.
        /// </summary>
        public readonly IReadOnlyList<RouteEntry> Domains;

        /// <summary>
        /// Правила для программ.
        /// </summary>
        public readonly IReadOnlyList<RouteEntry> Applications;

        /// <summary>
        /// Домены в порядке уменьшения числа меток.
        /// </summary>
        public readonly IReadOnlyList<RouteEntry> DomainsByPriority;

        /// <summary>
        /// Маршрут Chrome при отсутствии подходящего домена.
        /// </summary>
        public readonly bool BrowserDefault;

        /// <summary>
        /// Признак наличия у Chrome хотя бы одного пути через прокси.
        /// </summary>
        public readonly bool BrowserUsed;

        /// <summary>
        /// Признак проксирования всех приложений вне доменных правил.
        /// </summary>
        public readonly bool AllAppsProxied;

        /// <summary>
        /// Выбор прокси при невозможности определить процесс.
        /// </summary>
        public readonly bool ProxyForUnknownApp;

        /// <summary>
        /// Признак применения доменных правил в раздельном режиме.
        /// </summary>
        public bool UseDomainRules => Split && Domains.Count > 0;

        /// <summary>
        /// Краткое название режима для главного окна.
        /// </summary>
        public string Label => !Split ? "Всё через прокси" : DefaultProxy ? "С исключениями" : "Только выбранные";

        /// <summary>
        /// Проверить суммарное число правил.
        /// </summary>
        /// <param name="count">Размер набора после изменения.</param>
        internal static void CheckLimit(int count)
        {
            if (count > Limit)
                throw new DisplayError("Для обоих списков действует общий лимит в " + Limit + " правил.");
        }

        /// <summary>
        /// Проверить набор и определить приоритеты маршрутов.
        /// </summary>
        /// <param name="useProxy">Выбор прокси по умолчанию.</param>
        /// <param name="items">Правила в порядке редактора.</param>
        /// <exception cref="DisplayError">Нарушен лимит, есть дубликаты или нет обязательного правила прокси.</exception>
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

        /// <summary>
        /// Найти самое точное правило сайта или приложения.
        /// </summary>
        /// <param name="app">Имя исполняемого файла.</param>
        /// <param name="domain">Домен назначения.</param>
        /// <returns>Совпавшее правило либо <see langword="null"/> для маршрута по умолчанию.</returns>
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

        /// <summary>
        /// Упаковать правила для хранения или передачи.
        /// </summary>
        /// <returns>Бинарное представление плана.</returns>
        public byte[] Encode() => TrafficPlanCodec.Encode(this);

        /// <summary>
        /// Восстановить план из сохранённых данных.
        /// </summary>
        /// <param name="data">Бинарная запись плана.</param>
        /// <returns>Проверенный набор маршрутов.</returns>
        public static TrafficPlan Decode(byte[] data) => TrafficPlanCodec.Decode(data);

        /// <summary>
        /// Подготовить план с вложенными исключениями для проверки.
        /// </summary>
        /// <returns>Демонстрационные правила сайтов и приложений.</returns>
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
