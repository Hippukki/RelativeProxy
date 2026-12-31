// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy;

/// <summary>
/// Обрабатывает запросы доменов на потоке окна без записи истории просмотра.
/// </summary>
internal sealed partial class MainViewModel
{
    /// <summary>
    /// Сверить домены локально. Только явный запрос предпросмотра может открыть окно.
    /// </summary>
    /// <param name="query">Проверенный запрос расширения.</param>
    /// <param name="token">Срок действия запроса моста.</param>
    /// <returns>Названия сервисов по порядку или состояние редактора без данных о профилях.</returns>
    internal async Task<string> InspectDomains(DomainQuery query, CancellationToken token)
    {
        static string Reply(string result) => JsonSerializer.Serialize(new { domainResult = new { result } });
        var data = Settings;
        if (disposed || data == null || Connection.Disconnecting) return Reply("unavailable");

        var directory = Catalog.Directory;
        var services = await Task.Run(() => directory.FindServices(query.Hosts, ServiceCatalog.Read(data.Catalog)), token);
        token.ThrowIfCancellationRequested();
        if (disposed || Settings != data || Connection.Disconnecting || Catalog.Directory != directory)
            return Reply("changed");

        if (!query.Preview)
        {
            var matches = services.Select(item => item == null ? null : new
            {
                id = item.Id, name = item.Name, count = item.Count,
                apps = item.Windows.Length + item.Android.Length
            });
            return JsonSerializer.Serialize(new { domainResult = new { result = "ok", matches } });
        }

        if (!Sheets.IsIdle || Saving || inspector != null) return Reply("busy");
        var service = query.Service == null ? null : services[0];
        if (query.Service != service?.Id) return Reply("changed");
        var group = new SessionPlan(data).Index.Match("chrome.exe", query.Site).Group;
        var draft = new DomainDraft(this, directory, data);
        var sheet = draft.Create("Вкладка · " + query.Site, query.Hosts, service, group.Id);
        token.ThrowIfCancellationRequested();
        ShowWindow();
        _ = Sheets.Open(sheet);
        return Reply("opened");
    }
}
