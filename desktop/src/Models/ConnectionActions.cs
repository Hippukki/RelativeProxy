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
            var pools = new HashSet<string>(data.Pools.Where(pool => pool.Members.Any(keys.Contains)).Select(pool => pool.Id));
            return data.AllGroups.Where(group => group.Target == "active" && keys.Contains(data.ActiveId) ||
                group.Target == "profile" && keys.Contains(group.Reference) ||
                group.Target == "pool" && pools.Contains(group.Reference) || keys.Contains(group.Backup));
        }

        /// <summary>
        /// Заменить ссылки в черновике либо явно приостановить затронутые назначения.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <param name="replacement">Идентификатор замены или отсутствие согласия на замену.</param>
        public static void Remove(ClientSettings data, string id, string replacement)
        {
            Apply(data, new Dictionary<string, string> { [id] = replacement });
        }

        /// <summary>
        /// Обновить все ссылки за один проход. Отсутствие замены при явном удалении приостанавливает группу.
        /// </summary>
        /// <param name="data">Редактируемый снимок без изменений действующего сеанса.</param>
        /// <param name="replacements">Ключи снимаемых с выбора серверов и согласованные замены.</param>
        public static void Apply(ClientSettings data, IReadOnlyDictionary<string, string> replacements)
        {
            if (replacements.Count == 0)
                return;
            var available = new HashSet<string>(data.Connections.Select(connection => connection.Id));
            available.ExceptWith(replacements.Keys);
            foreach (var item in replacements)
            {
                ClientSettings.CheckId(item.Key);
                if (item.Value != null && !available.Contains(item.Value))
                    throw new DisplayError("Выбранная замена недоступна. Проверьте подключения.");
            }
            string Replace(string key) => key != null && replacements.TryGetValue(key, out var value) ? value : key;

            var paused = Affected(data, replacements.Where(item => item.Value == null).Select(item => item.Key));
            foreach (var group in paused)
                group.Paused = true;
            var affected = Affected(data, replacements.Keys).ToArray();
            data.ActiveId = Replace(data.ActiveId);
            foreach (var pool in data.Pools)
            {
                pool.Members = pool.Members.Select(key => Replace(key) ?? key).Distinct().ToList();
                pool.Pin = Replace(pool.Pin) ?? pool.Pin;
            }
            foreach (var group in affected)
            {
                if (group.Target == "profile")
                    group.Reference = Replace(group.Reference) ?? group.Reference;
                group.Backup = Replace(group.Backup) ?? group.Backup;
                if (!group.Paused && OverlapsBackup(data, group))
                    throw new DisplayError("В группе «" + group.Name + "» резерв совпадает с основным выходом. Выберите другую замену.");
            }
            data.Connections.RemoveAll(connection => replacements.ContainsKey(connection.Id));
        }

        /// <summary>
        /// При замене основного профиля повторно проверить независимость явного резерва.
        /// </summary>
        /// <param name="data">Черновик настроек.</param>
        /// <param name="group">Изменённая группа.</param>
        /// <returns>Истина, когда резерв входит в список основных серверов.</returns>
        public static bool OverlapsBackup(ClientSettings data, RouteGroup group) =>
            group.Backup != null && (group.Target == "profile" && group.Reference == group.Backup ||
                group.Target == "active" && data.ActiveId == group.Backup ||
                group.Target == "pool" && data.Pools.Any(pool => pool.Id == group.Reference && pool.Members.Contains(group.Backup)));

        /// <summary>
        /// Собрать ключи используемых серверов для предпросмотра обновления и переноса.
        /// </summary>
        /// <param name="data">Снимок, в котором ещё могут оставаться ссылки на отозванные серверы.</param>
        /// <returns>Ключи основных и резервных назначений и участников выбранных пулов.</returns>
        public static HashSet<string> Referenced(ClientSettings data)
        {
            var pools = new HashSet<string>(data.AllGroups.Where(group => group.Target == "pool").Select(group => group.Reference));
            var references = new HashSet<string>(data.Pools.Where(pool => pools.Contains(pool.Id)).SelectMany(pool => pool.Members));
            foreach (var group in data.AllGroups)
            {
                if (group.Target == "profile")
                    references.Add(group.Reference);
                if (group.Backup != null)
                    references.Add(group.Backup);
            }
            if (data.ActiveId != null && (data.Single || data.AllGroups.Any(group => group.Target == "active")))
                references.Add(data.ActiveId);
            return references;
        }
    }
}
