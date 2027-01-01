// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Text.RegularExpressions;

namespace RelativeProxy;

/// <summary>
/// Счётчики поставщика отдельно от расхода на этом компьютере.
/// </summary>
internal sealed record ProviderUsage(ProviderVolume Download, ProviderVolume Upload, string Limit);

/// <summary>
/// Число и единица измерения для раздельного оформления. У неизвестного объёма нет единицы.
/// </summary>
internal sealed record ProviderVolume(string Value, string Unit)
{
    /// <summary>
    /// Сохранить единицы и округление, общие для всех экранов трафика.
    /// </summary>
    /// <param name="bytes">Число байтов или отсутствие данных от поставщика.</param>
    /// <returns>Отформатированный объём или исходная подпись вместо отсутствующего числа.</returns>
    public static ProviderVolume Format(long? bytes)
    {
        string text = TrafficDates.Format(bytes);
        int separator = text.LastIndexOf(' ');
        return bytes.HasValue && separator > 0
            ? new ProviderVolume(text[..separator], text[(separator + 1)..])
            : new ProviderVolume(text, null);
    }
}

/// <summary>
/// Число уникальных совместимых серверов и общее количество записей в ответе подписки.
/// </summary>
internal sealed record ProviderServers(string Compatible, string OfTotal)
{
    /// <summary>
    /// Распознать только сводку из SubscriptionChange. Старые форматы и сообщения об отказе остаются целиком.
    /// </summary>
    /// <param name="sheet">Окно или панель подписки.</param>
    /// <param name="source">Сохранённое состояние последнего обновления.</param>
    public static void AddResult(SheetViewModel sheet, SubscriptionRecord source)
    {
        if (string.IsNullOrWhiteSpace(source.Result))
            return;

        bool failed = source.LastAttempt > source.LastSuccess;
        var counts = Regex.Match(source.Result, @"\AПолучено ([0-9]+) из ([0-9]+)(?:\. (.+))?\z");
        if (failed || !counts.Success || !int.TryParse(counts.Groups[1].Value, out int compatible) ||
            !int.TryParse(counts.Groups[2].Value, out int total) || compatible > total)
        {
            sheet.Note(source.Result, failed ? "Gold" : "Muted");
            return;
        }

        string unit = total % 10 == 1 && total % 100 != 11 ? "записи" : "записей";
        sheet.Add(new ProviderServers(counts.Groups[1].Value, $"из {total} {unit}"));
        if (counts.Groups[3].Success)
            sheet.Add(new HintItem(counts.Groups[3].Value, true));
    }
}
