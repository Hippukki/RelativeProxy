// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Представление правил только для Chrome. Ни адреса прокси, ни локальные ключи профилей браузеру не нужны.
    /// </summary>
    internal sealed class BrowserProjection
    {
        /// <summary>
        /// Первая запись отвечает за обычное правило браузера при отсутствии совпавшего домена.
        /// </summary>
        readonly RouteGroup[] groups;

        /// <summary>
        /// Публичные ключи оформления без исходных идентификаторов и списков приложений.
        /// </summary>
        readonly Dictionary<string, (string Key, GroupStyle Style)> badges;

        /// <summary>
        /// Тип транспорта выбранного выхода без реквизитов и имени поставщика.
        /// </summary>
        readonly Dictionary<string, string> transports;

        /// <summary>
        /// Проверенная часть пакета с условиями. Одна на все измерения сеанса.
        /// </summary>
        readonly string conditions;

        /// <summary>
        /// Совместимое представление для старого расширения при наличии одного прокси.
        /// </summary>
        readonly TrafficPlan legacy;

        /// <summary>
        /// Использовать тот же индекс, что и при сборке правил ядра.
        /// </summary>
        /// <param name="plan">Неизменяемый план сеанса.</param>
        public BrowserProjection(SessionPlan plan)
        {
            var fallback = plan.Index.Match("chrome.exe", null);
            var domains = fallback.Group.AlwaysDirect ? Array.Empty<RuleMatch>() :
                plan.Index.Entries.Where(match => match.Member.Kind == "domain" || match.Member.Kind == "full" ||
                    match.Member.Kind == "tld")
                    .OrderBy(match => match.Member.Name, StringComparer.Ordinal).ToArray();
            groups = new[] { fallback.Group }.Concat(domains.Select(match => match.Group)).Distinct().ToArray();
            badges = groups.ToDictionary(group => group.Id, group =>
                (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("rp-badge/" + group.Id)), 0, 16),
                    GroupStyle.For(group)));
            var positions = groups.Select((group, index) => new { group.Id, index })
                .ToDictionary(item => item.Id, item => item.index);
            transports = plan.Servers.ToDictionary(pair => pair.Key, pair => pair.Value.IsProxy ? "proxy" : "vpn");
            var rules = new JArray();
            bool typed = domains.Any(match => match.Member.Kind != "domain");
            foreach (var match in domains)
            {
                var services = string.Join(", ", match.Services.Select(service => PublicName(service.Name, "Сервис")));
                var condition = new JArray(match.Member.Name, positions[match.Group.Id], services);
                if (typed)
                    condition.Add(match.Member.Kind);
                rules.Add(condition);
            }
            var basis = fallback.Group.AlwaysDirect ? "always" : fallback.Member == null ? "default" : "app";
            conditions = "\"version\":" + (typed ? "3" : "2") + ",\"basis\":\"" + basis + "\",\"domains\":" + rules.ToString(Formatting.None);
            if (plan.Settings.Single && !fallback.Group.AlwaysDirect)
                legacy = TrafficPlan.All;
            else if (plan.Settings.LegacyRoutes && !plan.Settings.Groups.SelectMany(group => group.Items)
                .Any(member => member.Kind == "android"))
                legacy = plan.Settings.LegacyPlan();
        }

        /// <summary>
        /// Не пересылать подпись, похожую на ссылку, путь или часть строки авторизации.
        /// </summary>
        /// <param name="name">Подпись локального правила или сервиса.</param>
        /// <param name="fallback">Безопасное общее название.</param>
        /// <returns>Отображаемая подпись.</returns>
        static string PublicName(string name, string fallback) =>
            name.Length > 80 || name.IndexOfAny(new[] { '/', '\\', '@', ':', '?', '#', '=' }) >= 0 ? fallback : name;

        /// <summary>
        /// Определить серверы, через которые браузер действительно может обратиться к сайтам.
        /// </summary>
        /// <param name="selected">Подтверждённые назначения ядра.</param>
        /// <returns>Идентификаторы выходов, которым может понадобиться определение региона.</returns>
        internal HashSet<string> Outputs(IReadOnlyDictionary<string, string> selected)
        {
            var result = new HashSet<string>();
            foreach (var group in groups)
                if (selected.TryGetValue(group.Id, out var output) && transports.ContainsKey(output))
                    result.Add(output);
            return result;
        }

        /// <summary>
        /// Собрать описание каждого назначения с подтверждёнными сведениями о регионе.
        /// </summary>
        /// <param name="selected">Текущий выбор ядра по группам.</param>
        /// <param name="readings">Показания выхода, сверенные с проверкой региона.</param>
        /// <param name="regions">Актуальные результаты для активных профилей.</param>
        /// <returns>Безопасное сообщение для Native Messaging.</returns>
        public string Packet(IReadOnlyDictionary<string, string> selected,
            IReadOnlyDictionary<string, ExitReading> readings, IReadOnlyDictionary<string, RegionData> regions)
        {
            var entries = new JArray();
            // Локальные номера одного снимка позволяют сравнить группы без передачи ключей профилей.
            var outputs = new Dictionary<string, int>();
            foreach (var group in groups)
            {
                selected.TryGetValue(group.Id, out var output);
                string kind = output == ExitRoute.Direct ? "direct" : output == ExitRoute.Block ? "blocked" :
                    output != null && transports.TryGetValue(output, out var transport) ? transport : "pending";
                var entry = new JObject { ["name"] = PublicName(group.Name, "Маршрут"), ["kind"] = kind };
                var badge = badges[group.Id];
                entry["badge"] = new JObject
                {
                    ["key"] = badge.Key, ["icon"] = badge.Style.Icon.Id, ["color"] = badge.Style.Color.Id
                };
                if (output != null && transports.ContainsKey(output))
                {
                    if (!outputs.ContainsKey(output)) outputs.Add(output, outputs.Count);
                    entry["exitIndex"] = outputs[output];
                    if (readings.TryGetValue(output, out var reading) && reading.Available)
                    {
                        if (reading.Milliseconds <= 60000) entry["latencyMs"] = reading.Milliseconds;
                        if (reading.Exit?.Country != null) entry["country"] = reading.Exit.Country;
                    }
                    if (regions.TryGetValue(output, out var region))
                        entry["region"] = JObject.Parse(region.Packet);
                    else if (reading?.Exit == null)
                        entry["region"] = JObject.Parse(RegionWire.Failed);
                }
                entries.Add(entry);
            }
            var compatible = CompatiblePacket(selected, regions);
            return compatible.Substring(0, compatible.Length - 1) + ",\"browser\":{" + conditions +
                ",\"routes\":" + entries.ToString(Formatting.None) + "}}";
        }

        /// <summary>
        /// Старое расширение получает один регион только при точном соответствии прежнему формату.
        /// Для смешанного набора сигнал ожидания снимает PAC и не назначает общий регион.
        /// </summary>
        /// <param name="selected">Подтверждённые назначения.</param>
        /// <param name="regions">Действующие регионы.</param>
        /// <returns>Сообщение для прежней версии расширения.</returns>
        string CompatiblePacket(IReadOnlyDictionary<string, string> selected, IReadOnlyDictionary<string, RegionData> regions)
        {
            if (groups.All(group => selected.TryGetValue(group.Id, out var output) && output == ExitRoute.Direct))
                return RegionWire.Direct;
            if (legacy == null || groups.Any(group => !selected.TryGetValue(group.Id, out var output) || output == ExitRoute.Block))
                return RegionWire.Pending;
            var outputs = Outputs(selected);
            if (outputs.Count != 1 || !regions.TryGetValue(outputs.First(), out var result))
                return RegionWire.Pending;
            return result.PacketFor(legacy);
        }
    }
}
