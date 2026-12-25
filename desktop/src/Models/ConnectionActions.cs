// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Проверка последствий удаления или замены подключений во всех группах и общих наборах.
    /// </summary>
    internal static class ConnectionActions
    {
        /// <summary>
        /// Найти ссылки на профили, включая активный выбор и резерв.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="ids">Постоянные ключи проверяемых профилей.</param>
        /// <returns>Затронутые назначения в порядке редактора.</returns>
        public static IEnumerable<RouteGroup> Affected(ClientSettings data, IEnumerable<string> ids)
        {
            var keys = new HashSet<string>(ids);
            var pools = new HashSet<string>(data.Pools.Where(p => p.Members.Any(keys.Contains)).Select(p => p.Id));
            return data.AllGroups.Where(g => g.Target == "active" && keys.Contains(data.ActiveId) ||
                g.Target == "profile" && keys.Contains(g.Reference) ||
                g.Target == "pool" && pools.Contains(g.Reference) || keys.Contains(g.Backup));
        }

        /// <summary>
        /// Заменить ссылки в черновике либо явно приостановить затронутые назначения.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <param name="replacement">Идентификатор замены или отсутствие согласия на замену.</param>
        public static void Remove(ClientSettings data, string id, string replacement)
        {
            ClientSettings.CheckId(id);
            if (replacement != null)
                ClientSettings.Require(id != replacement && data.Connections.Any(c => c.Id == replacement));
            foreach (var group in Affected(data, new[] { id }))
            {
                if (replacement == null)
                    group.Paused = true;
                else
                {
                    if (group.Target == "profile" && group.Reference == id)
                        group.Reference = replacement;
                    if (group.Backup == id)
                        group.Backup = replacement;
                }
            }
            if (data.ActiveId == id)
                data.ActiveId = replacement;
            foreach (var pool in data.Pools.Where(p => p.Members.Contains(id)))
            {
                if (replacement == null)
                    continue;
                pool.Members = pool.Members.Select(key => key == id ? replacement : key).Distinct().ToList();
                if (pool.Pin == id)
                    pool.Pin = replacement;
            }
            data.Connections.RemoveAll(c => c.Id == id);
        }
    }
}
