// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using RelativeProxy;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

/// <remarks>Тестовые ответы совпадают с JVM-проверками Android.</remarks>
internal partial class Runner
{
    /// <summary>
    /// Прочитать встроенный пример вымышленного поставщика.
    /// </summary>
    /// <param name="name">Имя ресурса.</param>
    /// <returns>Ответ UTF-8 без перевода строк Windows.</returns>
    static string Fixture(string name)
    {
        using var reader = new StreamReader(typeof(Runner).Assembly.GetManifestResourceStream(name));
        return reader.ReadToEnd().Replace("\r", "").Trim();
    }

    /// <summary>
    /// Проверить совместимость форматов, отмену, обновления, сохранность назначений и ограничения импорта.
    /// </summary>
    static void CheckSubscriptions()
    {
        var plain = Fixture("subscription.txt");
        var preview = CheckSubscriptionFormats(plain);
        var source = new SubscriptionRecord { Name = "Личный", Url = "https://provider.test/demo", Auto = true };
        var saved = PrepareSubscription(source, preview);
        CheckSubscriptionUpdates(saved, source, plain);
        CheckRetiredProfiles(saved, source, plain);
        CheckIndependentSources(saved, preview);
        CheckSubscriptionSafety();
        CheckAmbiguousAccounts(source);
        CheckDependencyRemoval(saved);
    }

    /// <summary>
    /// Исключить перенос выбора на соседнюю учётную запись с тем же адресом.
    /// </summary>
    /// <param name="source">Тестовый поставщик с несколькими аккаунтами одного сервера.</param>
    static void CheckAmbiguousAccounts(SubscriptionRecord source)
    {
        const string first = "hy2://first@node.example:443#First";
        const string second = "hy2://second@node.example:443#Second";
        const string changed = "hy2://new@node.example:443#First";
        var preview = SubscriptionParser.Parse(first + "\n" + second + "\n" + first);
        var saved = new SubscriptionChange(new ClientSettings(), source, preview, 100).Next;
        Check(saved.Connections.Count == 2, "Remove only identical accounts");
        saved.ActiveId = saved.Connections[0].Id;
        saved.Active.Favorite = true;

        var ambiguous = SubscriptionParser.Parse(changed + "\nhy2://another@node.example:443#Second");
        var reset = new SubscriptionChange(saved, source, ambiguous, 200);
        Check(reset.Added == 2 && reset.Unresolved.Single().Id == saved.ActiveId && reset.Next.Active == null &&
            reset.Next.Connections.All(server => !server.Favorite), "Do not infer account identity from display names");

        var unique = SubscriptionParser.Parse(second + "\n" + changed);
        var update = new SubscriptionChange(saved, source, unique, 200);
        Check(update.Added == 0 && update.Removed.Length == 0 && update.Next.Active.Favorite &&
            update.Next.Active.Server.Password == "new", "Exact match leaves one unambiguous account rotation");
    }

    /// <summary>
    /// Сравнить текстовые, кодированные и JSON-ответы, включая несовместимый транспорт.
    /// </summary>
    /// <param name="plain">Исходный ответ поставщика.</param>
    /// <returns>Разобранный исходный пример для следующих сценариев.</returns>
    static SubscriptionPreview CheckSubscriptionFormats(string plain)
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(plain)).TrimEnd('=');
        var preview = SubscriptionParser.Parse(plain);
        foreach (var content in new[] { plain, encoded, Fixture("subscription.json") })
        {
            var result = SubscriptionParser.Parse(content);
            Check(result.Available == 3 && result.Items.Count == 4, "Three compatible profiles and one skip");
            Check(result.Items.Select(item => item.Country).SequenceEqual(new[] { "DE", "FI", "SE", "FR" }), "Countries");
            Check(result.Items[0].Server.Flow == "xtls-rprx-vision" && result.Items[1].Server.Password == "demo+auth:test" &&
                result.Items[2].Server.ServiceName == "test/grpc", "Credentials, transport and encoding");
            Check(result.Items[3].Reason.Contains("XHTTP") && result.Items[3].Server == null, "XHTTP stays incompatible");
        }
        Check(preview.Upload == 200 && preview.Download == 300 && preview.Total == 10000000000L, "64-bit provider counters");
        Check(SubscriptionParser.Parse(plain, "total=0; expire=0").Total == null, "Unknown provider quota");
        Check(Rejected(() => SubscriptionClient.Address("http://provider.example/token")) &&
            Rejected(() => SubscriptionClient.Address("https://user:pass@provider.example/")) &&
            Rejected(() => SubscriptionClient.Address("https://127.0.0.1/token")), "Private subscription must use HTTPS");
        return preview;
    }

    /// <summary>
    /// Проверить отмену предпросмотра, затем связать первый сервер с маршрутом и избранным.
    /// </summary>
    /// <param name="source">Проверяемый поставщик.</param>
    /// <param name="preview">Проверенный список с тремя совместимыми серверами.</param>
    /// <returns>Настройки для проверки последующих обновлений.</returns>
    static ClientSettings PrepareSubscription(SubscriptionRecord source, SubscriptionPreview preview)
    {
        var initial = new ClientSettings();
        var first = new SubscriptionChange(initial, source, preview, 200);
        Check(initial.Connections.Count == 0 && initial.Subscriptions.Count == 0, "Cancel preview is side-effect free");
        var saved = first.Next;
        var chosen = saved.Connections[0];
        chosen.Favorite = true;
        saved.ActiveId = chosen.Id;
        saved.Catalog = Fixture("catalog-v1.json");
        saved.Pools.Add(new ServerPool { Name = "Европа", Members = { chosen.Id } });
        saved.Groups.Add(new RouteGroup
        {
            Name = "Видео",
            Target = "pool",
            Reference = saved.Pools[0].Id,
            Items = { new RouteMember("service", "youtube") }
        });
        Check(SubscriptionChange.Find(saved, source.Url + "#client").Id == source.Id, "Same URL with client fragment");
        return saved;
    }

    /// <summary>
    /// Сохранить выбор после ошибки и перестановки узлов, отличить истечение от неверной новой ссылки.
    /// </summary>
    /// <param name="saved">Снимок после принятия исходного списка.</param>
    /// <param name="source">Проверяемый поставщик.</param>
    /// <param name="plain">Исходный ответ поставщика.</param>
    static void CheckSubscriptionUpdates(ClientSettings saved, SubscriptionRecord source, string plain)
    {
        var chosen = saved.Active;
        var failed = SubscriptionChange.Failure(saved, source.Id, SubscriptionClient.Explain(403), 250);
        Check(failed.Connections.Count == 3 && failed.Subscriptions[0].LastSuccess == 200 &&
            failed.Subscriptions[0].LastAttempt == 250, "Last good state");
        Check(!SubscriptionClient.Due(failed.Subscriptions[0], 300) && SubscriptionClient.Due(failed.Subscriptions[0], 4000),
            "Automatic retry interval");
        var rows = plain.Split('\n');
        var reordered = string.Join("\n", rows[3], rows[2], rows[1].Replace("Berlin", "Frankfurt"), rows[4]);
        var updated = new SubscriptionChange(failed, source, SubscriptionParser.Parse(reordered), 300);
        Check(updated.Added == 0 && updated.Removed.Length == 0 && updated.Next.Connections.Count == 3 &&
            updated.Next.Active.Favorite && updated.Next.Active.Name.Contains("Frankfurt"), "Stable after reorder and rename");
        var rotated = new SubscriptionChange(saved, source,
            SubscriptionParser.Parse(plain.Replace("000000000001@", "000000000004@")), 310);
        Check(rotated.Next.Active.Id == chosen.Id && rotated.Added == 0, "Unambiguous credential rotation");
        var empty = new SubscriptionChange(saved, source, SubscriptionParser.Parse(""), 320);
        Check(empty.Error != null && empty.Next.Active.Id == chosen.Id && empty.Next.Connections.Count == 3, "Empty response");
        var expired = new SubscriptionChange(saved, source, SubscriptionParser.Parse(plain, "expire=300"), 330);
        Check(expired.Error != null && expired.Next.Subscriptions[0].Expired(330), "Expired does not look active");
        var changedUrl = SettingsCodec.Clone(source);
        changedUrl.Url = "https://provider.test/new-address";
        var invalidEdit = new SubscriptionChange(saved, changedUrl, SubscriptionParser.Parse(plain, "expire=300"), 330);
        Check(invalidEdit.Error != null && !invalidEdit.Next.Subscriptions.Single().Expired(330) &&
            invalidEdit.Next.Subscriptions.Single().LastAttempt == saved.Subscriptions.Single().LastAttempt,
            "An expired replacement URL must not disable the current subscription");
        var partial = new SubscriptionChange(saved, source, SubscriptionParser.Parse(rows[2] + "\ninvalid"), 340);
        Check(partial.Removed.Length == 0 && partial.Next.Connections.Count == 3, "Damaged row cannot delete old servers");
    }

    /// <summary>
    /// Проверить удаление недоступных узлов и явное сопоставление затронутых назначений.
    /// </summary>
    /// <param name="saved">Снимок после принятия исходного списка.</param>
    /// <param name="source">Проверяемый поставщик.</param>
    /// <param name="plain">Исходный ответ поставщика.</param>
    static void CheckRetiredProfiles(ClientSettings saved, SubscriptionRecord source, string plain)
    {
        var chosen = saved.Active;
        var rows = plain.Split('\n');
        var removal = new SubscriptionChange(saved, source, SubscriptionParser.Parse(rows[2]), 350);
        Check(removal.Removed.Length == 2 && removal.Next.Active == null && removal.Affected.Contains("Видео") &&
            removal.Next.Pools[0].Members.SequenceEqual(new[] { chosen.Id }), "Missing does not shift assignments");
        Check(removal.Unresolved.Single().Id == chosen.Id, "Only referenced retired servers need a replacement");
        var server = removal.Next.Connections.Single();
        var remapped = removal.Resolve(new Dictionary<string, string> { [chosen.Id] = server.Id });
        Check(remapped.ActiveId == server.Id && remapped.Pools.Single().Members.Single() == server.Id &&
            removal.Next.Active == null && saved.Active.Id == chosen.Id, "Explicit replacement does not mutate prior snapshots");
        Check(Rejected(() => removal.Resolve(new Dictionary<string, string> { [chosen.Id] = "unknown" })),
            "Do not replace a retired profile with a nonexistent server");
        var conflict = saved.Copy();
        conflict.Groups.First().Failure = "backup";
        conflict.Groups.First().Backup = server.Id;
        Check(Rejected(() => ConnectionActions.Remove(conflict, chosen.Id, server.Id)),
            "A declared backup cannot also become the primary");
    }

    /// <summary>
    /// Не объединять одинаковые серверы разных поставщиков.
    /// </summary>
    /// <param name="saved">Снимок после принятия исходного списка.</param>
    /// <param name="preview">Проверенный список с тремя совместимыми серверами.</param>
    static void CheckIndependentSources(ClientSettings saved, SubscriptionPreview preview)
    {
        var chosen = saved.Active;
        var second = new SubscriptionChange(saved, new SubscriptionRecord { Name = "Ещё", Url = "https://provider.test/two" },
            preview, 400);
        Check(second.Next.Connections.Count == 6 && second.Next.Active.Id == chosen.Id, "Same servers in different sources");
    }

    /// <summary>
    /// Ограничить размер и глубину ответа, исключить секреты в именах и небезопасные транспорты.
    /// </summary>
    static void CheckSubscriptionSafety()
    {
        var large = new MemoryStream(new byte[SubscriptionParser.MaxBytes + 1]);
        Check(Rejected(() => SubscriptionClient.Read(large, CancellationToken.None).GetAwaiter().GetResult()), "Limit response bytes");
        var masked = SubscriptionParser.Parse("hy2://secret@test.example#https%3A%2F%2Fbad.example%2Fsecret");
        Check(!masked.Items[0].Name.Contains("secret"), "Hide access in label");
        Check(SubscriptionParser.Parse("hy2://demo@test.example/?insecure=1").Available == 0, "No insecure transport");
        Check(SubscriptionParser.Parse(new string('[', 70) + new string(']', 70)).Available == 0, "Limit JSON depth");
    }

    /// <summary>
    /// Проверить приостановку и замену зависимых групп при удалении активного профиля.
    /// </summary>
    /// <param name="saved">Снимок после принятия исходного списка.</param>
    static void CheckDependencyRemoval(ClientSettings saved)
    {
        var chosen = saved.Active;
        var removed = saved.Copy();
        ConnectionActions.Remove(removed, chosen.Id, null);
        Check(removed.Groups[0].Paused && removed.Rest.Paused, "Deleting an active profile suspends dependants");
        var changed = saved.Copy();
        ConnectionActions.Remove(changed, chosen.Id, saved.Connections[1].Id);
        Check(changed.Active.Id == saved.Connections[1].Id && changed.Pools[0].Members[0] == changed.ActiveId,
            "Explicit replacement reaches the shared pool");
    }
}
