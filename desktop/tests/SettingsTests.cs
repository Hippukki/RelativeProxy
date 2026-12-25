// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.Collections.Generic;
using System.IO;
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
        var credentials = new Dictionary<string, Profile> { ["3"] = Sample(), ["9"] = Sample("http", "second.example") };
        var slots = new[] { new ProfileSlot(3, "Работа"), new ProfileSlot(9, "Личный") };
        byte[] file = null;
        bool fail = false;
        bool denyCleanup = false;
        int reads = 0;
        var store = new SettingsStore(() => file?.ToArray(), data =>
        {
            if (fail)
                throw new IOException("Disk");
            file = data.ToArray();
        }, () =>
        {
            reads++;
            return ClientSettings.Migrate(slots, slot => credentials[slot.Id.ToString()], 9, TrafficPlan.Sample());
        }, key => credentials.GetValueOrDefault(key),
            (p, key, name) => credentials.Add(key, p), key =>
            {
                if (denyCleanup)
                    throw new System.ComponentModel.Win32Exception(5);
                credentials.Remove(key);
            });
        fail = true;
        Check(Rejected(() => store.Load()) && file == null && credentials.Count == 2, "Migration rollback");
        fail = false;
        var original = store.Load();
        Check(original.Active.Slot == 9 && original.Active.Server.Host == "second.example", "Active slot migration");
        Check(!Encoding.UTF8.GetString(file).Contains(Sample().Password), "Manual password stays in credential manager");
        var firstId = original.Connections[0].Id;
        var data = store.Load();
        Check(reads == 2 && firstId == data.Connections[0].Id, "No repeat migration");
        Check(data.Groups.All(g => !g.AlwaysDirect && (g.Target == "active" || g.Target == "direct")),
            "Legacy assignments keep original precedence");
        var legacy = data.LegacyPlan();
        Check(!legacy.DefaultProxy && legacy.Match("chrome.exe", "files.example.test").Proxy == false &&
            legacy.Match("player.exe", "secure.files.example.test").Proxy, "Nested legacy rules");
        data.ActiveId = firstId;
        data.Put(new ProfileSlot(3, "Новое имя"), Sample("https", "changed.test"));
        fail = true;
        Check(Rejected(() => store.Commit(data)) && credentials.Count == 2, "New credential cleaned on rollback");
        Check(store.Load().Active.Slot == 9 && store.Load().Connections[0].Name == "Работа", "Old state still readable");
        fail = false;
        store.Commit(data);
        Check(store.Load().Active.Name == "Новое имя" && store.Load().Active.Server.Host == "changed.test" &&
            data.Active.Id == firstId && credentials.Count == 2, "Stable identity after rename and edit");
        Check(Rejected(() => store.Commit(original)), "Stale editor refused");
        data.Groups.Add(new RouteGroup
        {
            Name = "Отдельный маршрут",
            Target = "profile", Reference = firstId, Items = { new RouteMember("domain", "site.test") }
        });
        Check(Rejected(() => data.LegacyPlan()), "No silent loss in previous format");
        data.Connections.RemoveAll(c => c.Id == firstId);
        store.Commit(data);
        var replacement = data.Put(slots[0], Sample());
        store.Commit(data);
        Check(replacement.Id != firstId && store.Load().Active == null &&
            store.Load().Groups.Last().Reference == firstId, "Reused slot never takes the old assignment");
        var damaged = store.Load();
        damaged.Version = 3;
        Check(Rejected(() => store.Commit(damaged)), "Reject unknown version");
        damaged = store.Load();
        damaged.Connections.Add(damaged.Connections[0]);
        Check(Rejected(() => store.Commit(damaged)), "Reject duplicated identity");
        var subscriptions = store.Load();
        var source = new SubscriptionRecord { Name = "Оператор", Url = "https://sub.example/test", LastSuccess = 3 };
        subscriptions.Subscriptions.Add(source);
        subscriptions.Connections.Add(new ConnectionRecord
        {
            Name = "Личный", Server = DemoServers()["a"], Source = source.Id, Favorite = true, Country = "DE"
        });
        var pool = new ServerPool { Name = "Европа", Members = { subscriptions.Connections.Last().Id } };
        subscriptions.Pools.Add(pool);
        subscriptions.Limits.Add(new TrafficLimit { Profile = replacement.Id, Bytes = 10000000000L });
        store.Commit(subscriptions);
        var copy = store.Load();
        Check(copy.Connections.Last().Server.Scheme == "vless-tcp" && copy.Limits.Single().Bytes == 10000000000L &&
            copy.Connections.Last().Favorite && copy.Pools.Single().Members.Single() == copy.Connections.Last().Id,
            "Subscriptions, favorites, pools and 64-bit limits persist");
        var saved = file.ToArray();
        int credentialCount = credentials.Count;
        var badCatalog = copy.Copy();
        badCatalog.Catalog = "{}";
        Check(Rejected(() => store.Commit(badCatalog)) && credentials.Count == credentialCount && file.SequenceEqual(saved),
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
        file = SettingsCodec.Write(corruptRules);
        Check(Rejected(() => store.Load()) && reads == 2, "Bad catalog is rejected before the UI and never triggers a reset");
        file = Encoding.UTF8.GetBytes("{}");
        try { store.Load(); throw new Exception("Corrupt settings accepted"); }
        catch (System.Runtime.Serialization.SerializationException) { }
        Check(reads == 2 && Encoding.UTF8.GetString(file) == "{}", "Damaged v2 never restored from stale v1");
        file = saved;
        denyCleanup = true;
        var edited = store.Load();
        var updated = edited.Put(slots[0], Sample(host: "replacement.example"));
        store.Commit(edited);
        Check(store.CleanupFailed && store.Load().Connections.Single(connection => connection.Id == updated.Id)
            .Server.Host == "replacement.example", "Cleanup failure is visible without rolling back a successful replacement");
    }
}
