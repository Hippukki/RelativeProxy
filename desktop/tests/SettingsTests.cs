// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Linq;
using System.Text;

/// <remarks>Миграция и атомарное сохранение без доступа к реальным профилям.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Проверить перенос, откат, смену активного профиля и повторное использование ячейки.
    /// </summary>
    static void CheckSettings()
    {
        var fixture = new SettingsFixture(Sample(), Sample("http", "second.example"));
        var data = CheckMigrationRollback(fixture);
        var replacement = CheckSlotReuse(fixture.Store, data, fixture.Work);
        CheckInvalidSettings(fixture.Store);
        var saved = CheckStoredSubscription(fixture.Store, replacement.Id);
        CheckCorruptSettings(fixture, saved);
        CheckFailedCleanup(fixture);
    }

    /// <summary>
    /// Проверить повторный перенос, откат неудачной записи и отказ устаревшему редактору.
    /// </summary>
    /// <param name="fixture">Профили, снимок и контролируемые отказы операций.</param>
    /// <returns>Сохранённый снимок после переименования первой ячейки.</returns>
    static ClientSettings CheckMigrationRollback(SettingsFixture fixture)
    {
        var store = fixture.Store;
        fixture.FailWrite = true;
        Check(Rejected(() => store.Load()) && fixture.File == null && fixture.CredentialCount == 2, "Migration rollback");
        fixture.FailWrite = false;
        var original = store.Load();
        Check(original.Active.Slot == 9 && original.Active.Server.Host == "second.example", "Active slot migration");
        Check(!Encoding.UTF8.GetString(fixture.File).Contains(Sample().Password), "Manual password stays in credential manager");
        var firstId = original.Connections[0].Id;
        var data = store.Load();
        Check(fixture.Migrations == 2 && firstId == data.Connections[0].Id, "No repeat migration");
        Check(data.Groups.All(group => !group.AlwaysDirect && (group.Target == "active" || group.Target == "direct")),
            "Legacy assignments keep original precedence");
        var legacy = data.LegacyPlan();
        Check(!legacy.DefaultProxy && legacy.Match("chrome.exe", "files.example.test").Proxy == false &&
            legacy.Match("player.exe", "secure.files.example.test").Proxy, "Nested legacy rules");
        data.ActiveId = firstId;
        data.Put(new ProfileSlot(3, "Новое имя"), Sample("https", "changed.test"));
        fixture.FailWrite = true;
        Check(Rejected(() => store.Commit(data)) && fixture.CredentialCount == 2, "New credential cleaned on rollback");
        Check(store.Load().Active.Slot == 9 && store.Load().Connections[0].Name == "Работа", "Old state still readable");
        fixture.FailWrite = false;
        store.Commit(data);
        Check(store.Load().Active.Name == "Новое имя" && store.Load().Active.Server.Host == "changed.test" &&
            data.Active.Id == firstId && fixture.CredentialCount == 2, "Stable identity after rename and edit");
        Check(Rejected(() => store.Commit(original)), "Stale editor refused");
        return data;
    }

    /// <summary>
    /// Убедиться, что новая запись в прежней ячейке не получает старые назначения.
    /// </summary>
    /// <param name="store">Хранилище в памяти после переноса.</param>
    /// <param name="data">Снимок с активным рабочим профилем.</param>
    /// <param name="slot">Освобождаемая ячейка.</param>
    /// <returns>Новый владелец ячейки.</returns>
    static ConnectionRecord CheckSlotReuse(SettingsStore store, ClientSettings data, ProfileSlot slot)
    {
        var firstId = data.ActiveId;
        data.Groups.Add(new RouteGroup
        {
            Name = "Отдельный маршрут",
            Target = "profile", Reference = firstId, Items = { new RouteMember("domain", "site.test") }
        });
        Check(Rejected(() => data.LegacyPlan()), "No silent loss in previous format");
        data.Connections.RemoveAll(connection => connection.Id == firstId);
        store.Commit(data);
        var replacement = data.Put(slot, Sample());
        store.Commit(data);
        Check(replacement.Id != firstId && store.Load().Active == null &&
            store.Load().Groups.Last().Reference == firstId, "Reused slot never takes the old assignment");
        return replacement;
    }

    /// <summary>
    /// Проверить отказ при неизвестной версии и дублировании ключей.
    /// </summary>
    /// <param name="store">Хранилище в памяти после переноса.</param>
    static void CheckInvalidSettings(SettingsStore store)
    {
        var damaged = store.Load();
        damaged.Version = 3;
        Check(Rejected(() => store.Commit(damaged)), "Reject unknown version");
        damaged = store.Load();
        damaged.Connections.Add(damaged.Connections[0]);
        Check(Rejected(() => store.Commit(damaged)), "Reject duplicated identity");
    }

    /// <summary>
    /// Проверить сохранение источника, избранного, группы и большого лимита.
    /// </summary>
    /// <param name="store">Хранилище в памяти после переноса.</param>
    /// <param name="profileId">Профиль для назначения лимита.</param>
    /// <returns>Заново прочитанный снимок.</returns>
    static ClientSettings CheckStoredSubscription(SettingsStore store, string profileId)
    {
        var subscriptions = store.Load();
        var source = new SubscriptionRecord { Name = "Оператор", Url = "https://sub.example/test", LastSuccess = 3 };
        subscriptions.Subscriptions.Add(source);
        subscriptions.Connections.Add(new ConnectionRecord
        {
            Name = "Личный", Server = DemoServers()["a"], Source = source.Id, Favorite = true, Country = "DE"
        });
        var pool = new ServerPool { Name = "Европа", Members = { subscriptions.Connections.Last().Id } };
        subscriptions.Pools.Add(pool);
        subscriptions.Limits.Add(new TrafficLimit { Profile = profileId, Bytes = 10000000000L });
        store.Commit(subscriptions);
        var copy = store.Load();
        Check(copy.Connections.Last().Server.Scheme == "vless-tcp" && copy.Limits.Single().Bytes == 10000000000L &&
            copy.Connections.Last().Favorite && copy.Pools.Single().Members.Single() == copy.Connections.Last().Id,
            "Subscriptions, favorites, pools and 64-bit limits persist");
        return copy;
    }

    /// <summary>
    /// Проверить отказ записи и загрузки повреждённых правил без возврата к устаревшим данным.
    /// </summary>
    /// <param name="fixture">Профили, снимок и контролируемые отказы операций.</param>
    /// <param name="copy">Последняя рабочая ревизия.</param>
    static void CheckCorruptSettings(SettingsFixture fixture, ClientSettings copy)
    {
        var store = fixture.Store;
        var saved = fixture.File.ToArray();
        int credentialCount = fixture.CredentialCount;
        var badCatalog = copy.Copy();
        badCatalog.Catalog = "{}";
        Check(Rejected(() => store.Commit(badCatalog)) && fixture.CredentialCount == credentialCount && fixture.File.SequenceEqual(saved),
            "An unusable catalog never becomes the current revision");
        var hiddenConflict = copy.Copy();
        hiddenConflict.Single = true;
        hiddenConflict.Groups.Add(new RouteGroup
        {
            Name = "Конфликт", Target = "direct", Items = { new RouteMember("domain", "site.test") }
        });
        Check(Rejected(() => store.Commit(hiddenConflict)) && store.Load().Revision == copy.Revision,
            "Dormant rules validated before writing single mode");
        var corruptRules = SettingsCodec.Read<ClientSettings>(saved);
        corruptRules.Catalog = "{}";
        fixture.File = SettingsCodec.Write(corruptRules);
        Check(Rejected(() => store.Load()) && fixture.Migrations == 2, "Bad catalog is rejected before the UI and never triggers a reset");
        fixture.File = Encoding.UTF8.GetBytes("{}");
        try { store.Load(); throw new Exception("Corrupt settings accepted"); }
        catch (System.Runtime.Serialization.SerializationException) { }
        Check(fixture.Migrations == 2 && Encoding.UTF8.GetString(fixture.File) == "{}", "Damaged v2 never restored from stale v1");
        fixture.File = saved;
    }

    /// <summary>
    /// Сохранить новую запись даже при невозможности удалить прежнюю.
    /// </summary>
    /// <param name="fixture">Профили, снимок и контролируемые отказы операций.</param>
    static void CheckFailedCleanup(SettingsFixture fixture)
    {
        var store = fixture.Store;
        fixture.DenyCleanup = true;
        var edited = store.Load();
        var updated = edited.Put(fixture.Work, Sample(host: "replacement.example"));
        store.Commit(edited);
        Check(store.CleanupFailed && store.Load().Connections.Single(connection => connection.Id == updated.Id)
            .Server.Host == "replacement.example", "Cleanup failure is visible without rolling back a successful replacement");
    }
}
