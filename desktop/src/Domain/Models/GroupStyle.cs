// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace RelativeProxy;

/// <summary>
/// Векторный значок из комплекта клиента. В настройках хранится только ключ.
/// </summary>
internal sealed record GroupIcon(string Id, string Name, string Path);

/// <summary>
/// Именованный оттенок общей палитры.
/// </summary>
internal sealed record GroupColor(string Id, string Name, string Hex);

/// <summary>
/// Оформление строки, независимое от выбора выхода, задержки и состояния соединения.
/// </summary>
internal sealed record GroupStyle(GroupIcon Icon, GroupColor Color)
{
    /// <summary>
    /// Значки в порядке показа в редакторе.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, GroupIcon> Icons;

    /// <summary>
    /// Доступные оттенки.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, GroupColor> Colors;

    /// <summary>
    /// Слова названия сопоставляются целиком.
    /// </summary>
    static readonly Dictionary<string, GroupStyle> Words = new();

    /// <summary>
    /// Имена наборов, приложений и доменов без раскрытия правил V2Fly.
    /// </summary>
    static readonly Dictionary<string, GroupStyle> Items = new();

    /// <summary>
    /// Нейтральная группа при неоднозначном составе.
    /// </summary>
    static readonly GroupStyle Fallback;

    /// <summary>
    /// Оформление общего маршрута.
    /// </summary>
    static readonly GroupStyle Rest;

    /// <summary>
    /// Подготовить индексы по локальному ресурсу один раз для всех строк и проекции Chrome.
    /// </summary>
    static GroupStyle()
    {
        using var stream = typeof(GroupStyle).Assembly.GetManifestResourceStream("RelativeProxy.group-styles.json");
        using var reader = new StreamReader(stream);
        var data = JObject.Parse(reader.ReadToEnd());
        Icons = data["icons"].Select(item => new GroupIcon((string)item["id"], (string)item["name"],
            (string)item["path"])).ToDictionary(icon => icon.Id);
        Colors = data["colors"].Select(item => new GroupColor((string)item["id"], (string)item["name"],
            (string)item["hex"])).ToDictionary(color => color.Id);
        GroupStyle Read(JToken entry) => new(Icons[(string)entry["icon"]], Colors[(string)entry["color"]]);
        Fallback = Read(data["fallback"]);
        Rest = Read(data["rest"]);
        foreach (var rule in data["rules"])
        {
            var style = Read(rule);
            foreach (string word in rule["words"].Values<string>()) Words.Add(word, style);
            foreach (string item in rule["items"].Values<string>()) Items.Add(item, style);
        }
    }

    /// <summary>
    /// Учитывать точное имя приложения и границу поддомена. Для EXE достаточно базового имени.
    /// </summary>
    /// <param name="value">Имя одного условия.</param>
    /// <returns>Категория либо отсутствие совпадения.</returns>
    static GroupStyle Match(string value)
    {
        if (value.Length > 260) return null;
        string key = value.Trim().ToLowerInvariant().TrimEnd('.');
        if (key.StartsWith("full:")) key = key[5..];
        if (key.EndsWith(".exe")) key = key[..^4];
        if (Items.TryGetValue(key, out var style)) return style;
        for (int dot = key.IndexOf('.'); dot >= 0; dot = key.IndexOf('.', dot + 1))
        {
            if (key.IndexOf('.', dot + 1) < 0) break;
            if (Items.TryGetValue(key[(dot + 1)..], out style)) return style;
        }
        return null;
    }

    /// <summary>
    /// Первое известное слово важнее состава. При равенстве голосов оставляем нейтральное оформление.
    /// </summary>
    /// <param name="name">Текущее название группы.</param>
    /// <param name="items">Только явно выбранные элементы.</param>
    /// <param name="rest">Общий маршрут без условий.</param>
    /// <returns>Подсказка для обеих независимо настраиваемых частей.</returns>
    public static GroupStyle Automatic(string name, IEnumerable<string> items, bool rest)
    {
        if (rest) return Rest;
        foreach (string word in Regex.Split(name.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+"))
            if (Words.TryGetValue(word, out var style)) return style;
        var votes = items.Select(Match).Where(item => item != null).CountBy(item => item)
            .OrderByDescending(pair => pair.Value).Take(2).ToArray();
        return votes.Length == 0 || votes.Length == 2 && votes[0].Value == votes[1].Value ? Fallback : votes[0].Key;
    }

    /// <summary>
    /// Применить закреплённые поля, игнорируя неизвестные ключи из другой версии клиента.
    /// </summary>
    /// <param name="icon">Необязательный ключ значка.</param>
    /// <param name="color">Необязательный ключ цвета.</param>
    /// <returns>Готовая пара из встроенных ресурсов.</returns>
    public GroupStyle WithChoice(string icon, string color) =>
        new(Icons.GetValueOrDefault(icon ?? "", Icon), Colors.GetValueOrDefault(color ?? "", Color));

    /// <summary>
    /// Определить оформление при создании строки или проекции сеанса.
    /// </summary>
    /// <param name="group">Снимок группы.</param>
    /// <returns>Значок и цвет.</returns>
    public static GroupStyle For(RouteGroup group) =>
        Automatic(group.Name ?? "", group.Items.Select(item => item.Name), group.Id == ExitRoute.Default)
            .WithChoice(group.GroupIcon, group.GroupColor);
}
