// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Text;

namespace RelativeProxy;

/// <remarks>Фикстуры записаны сериализатором Desktop 0.8.0 из fd0f0a7 с тестовыми данными.</remarks>
internal static partial class ClientScenarios
{
    /// <summary>
    /// Загрузить снимок старого клиента либо переданный локально тестовый файл DPAPI.
    /// </summary>
    /// <param name="directory">Отдельная папка контрольных снимков, null для встроенных данных.</param>
    /// <param name="name">Базовое имя фикстуры.</param>
    /// <returns>Копия исходных данных.</returns>
    private static byte[] Fixture(string directory, string name)
    {
        if (directory != null)
            return new ProtectedFile(Path.Combine(directory, name + ".dpapi")).Read();
        using var stream = typeof(ClientScenarios).Assembly.GetManifestResourceStream(name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Проверить, что версия 2 загружается без повторного импорта из реестра, а история и ссылки остаются на месте.
    /// </summary>
    /// <param name="directory">Только локальная проверка взаимодействия с исходным клиентом.</param>
    private static void Compatibility(string directory = null)
    {
        const string settings = "client-v2.json", traffic = "traffic-day.json";
        var snapshot = Fixture(directory, settings);
        var original = snapshot.ToArray();
        var credentials = new Profile("https", "old.example", "443", "demo", "test-only");
        bool fail = true;
        var store = new SettingsStore(() => snapshot.ToArray(), bytes =>
        {
            if (fail) throw new IOException("Fixture storage full");
            snapshot = bytes.ToArray();
        }, () => throw new Exception("Unexpected registry import"),
            key => key == "4" ? credentials : null,
            (_, _, _) => throw new Exception("Unexpected manual password rewrite"),
            _ => throw new Exception("Unexpected credential cleanup"));
        var data = store.Load();
        Require(data.Active.Slot == 4 && data.Active.Name == "Старый профиль" &&
            data.Active.Server.Host == "old.example", "Read the original Credential Manager reference");
        var remote = data.Connections.Single(c => c.Id == "se");
        var source = data.Subscriptions.Single();
        Require(remote.Favorite && remote.Country == "SE" && remote.Server.Scheme == "hysteria2" &&
            remote.Source == source.Id && source.SendDeviceId && source.Url == "https://provider.example/source",
            "Subscription identity, HWID consent and favorites");
        Require(data.LegacyRoutes && !data.LegacyPlan().Match("chrome.exe", "files.example.test").Proxy &&
            data.LegacyPlan().Match("player.exe", "secure.files.example.test").Proxy,
            "Legacy nested rules retain the original precedence");
        var day = SettingsCodec.Read<TrafficDay>(Fixture(directory, traffic));
        day.Validate();
        Require(day.Day == 20261220 && day.Rows.Single().Profile == data.ActiveId && day.Rows.Single().Total == 15200000 &&
            data.Limits.Single().Profile == data.ActiveId && data.Limits.Single().Day == 15, "Day and budget identifiers persisted");
        string revision = data.Revision;
        source.Name = "Север 10";
        try { store.Commit(data); throw new Exception("Expected a failed save"); }
        catch (IOException) { Require(original.SequenceEqual(snapshot), "Failed save preserves the previous snapshot"); }
        fail = false;
        store.Commit(data);
        var updated = store.Load();
        Require(updated.Revision != revision && updated.Subscriptions.Single().Name == source.Name &&
            updated.ActiveId == data.ActiveId && updated.Active.Slot == 4 &&
            !Encoding.UTF8.GetString(snapshot).Contains("old.example"), "Stable record IDs without embedding the manual credential");
        if (directory == null) return;
        new ProtectedFile(Path.Combine(directory, settings + ".roundtrip.dpapi")).Write(snapshot);
        new ProtectedFile(Path.Combine(directory, traffic + ".roundtrip.dpapi")).Write(SettingsCodec.Write(day));
        Console.WriteLine(".NET 10 read and saved the .NET Framework DPAPI fixtures.");
    }
}
