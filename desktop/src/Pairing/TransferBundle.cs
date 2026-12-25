// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Передаваемый набор RP2. Не включает журнал, историю устройства и системные исключения VPN.
    /// </summary>
    [DataContract]
    internal sealed class TransferBundle
    {
        /// <summary>
        /// Версия пакета, независимая от версии локального хранилища.
        /// </summary>
        [DataMember(Name = "version", IsRequired = true)]
        public int Version { get; private set; } = 2;

        /// <summary>
        /// Телефон может предложить замену правил только при явном выборе на компьютере.
        /// </summary>
        [DataMember(Name = "rules", IsRequired = true)]
        public bool Rules { get; private set; }

        /// <summary>
        /// Выбранные серверы и очищенные сведения об источниках.
        /// </summary>
        [DataMember(Name = "settings", IsRequired = true)]
        public ClientSettings Settings { get; private set; }

        /// <summary>
        /// Ссылки без доступа, в том числе закрепления и явные резервные назначения.
        /// </summary>
        [DataMember(Name = "missing", IsRequired = true)]
        public TransferReference[] Missing { get; private set; }

        /// <summary>
        /// Подготовить независимый набор с явным разрешением на передачу каждой ссылки обновления.
        /// </summary>
        /// <param name="data">Исходная проверенная ревизия.</param>
        /// <param name="ids">Множество разрешённых к передаче подключений.</param>
        /// <param name="rules">Включить правила, наборы серверов и используемый каталог.</param>
        /// <param name="access">Подписки с разрешённой передачей ссылки.</param>
        /// <param name="limits">Включить параметры лимитов выбранных подключений.</param>
        public TransferBundle(ClientSettings data, IEnumerable<string> ids, bool rules,
            IEnumerable<string> access, bool limits)
        {
            data.Validate();
            var chosen = new HashSet<string>(ids);
            if (chosen.Count == 0 && !rules)
                throw new DisplayError("Выберите хотя бы одно подключение или правила.");
            var allowed = new HashSet<string>(access);
            var records = data.Connections.ToDictionary(c => c.Id);
            if (chosen.Any(id => !records.ContainsKey(id)))
                throw new DisplayError("Состав подключений изменился. Откройте перенос заново.");
            var snapshot = data.Copy();
            snapshot.Revision = ClientSettings.NewId();
            snapshot.Connections.RemoveAll(c => !chosen.Contains(c.Id));
            var sources = new HashSet<string>(snapshot.Connections.Select(c => c.Source).Where(id => id != null));
            snapshot.Subscriptions.RemoveAll(s => !sources.Contains(s.Id));
            foreach (var source in snapshot.Subscriptions)
            {
                if (!allowed.Contains(source.Id))
                    source.Url = null;
                source.Auto = false;
                source.Result = null;
                source.LastAttempt = source.LastSuccess;
            }
            snapshot.Limits.RemoveAll(l => !limits || !chosen.Contains(l.Profile));
            snapshot.ExcludedApps.Clear();
            if (!rules)
            {
                snapshot.Single = false;
                snapshot.Rest = RouteGroup.Default(true);
                snapshot.Groups.Clear();
                snapshot.Pools.Clear();
                snapshot.Catalog = null;
            }
            else
            {
                var pools = new HashSet<string>(snapshot.AllGroups.Where(g => g.Target == "pool").Select(g => g.Reference));
                snapshot.Pools.RemoveAll(pool => !pools.Contains(pool.Id));
            }
            var references = new HashSet<string>(snapshot.Pools.SelectMany(pool => pool.Members));
            if (rules)
            {
                foreach (var g in snapshot.AllGroups)
                {
                    if (g.Target == "profile")
                        references.Add(g.Reference);
                    if (g.Failure == "backup")
                        references.Add(g.Backup);
                }
                if ((snapshot.Single || snapshot.AllGroups.Any(g => g.Target == "active")) && snapshot.ActiveId != null)
                    references.Add(snapshot.ActiveId);
            }
            if (!chosen.Contains(snapshot.ActiveId) && !references.Contains(snapshot.ActiveId))
                snapshot.ActiveId = null;
            references.ExceptWith(chosen);
            Missing = references.OrderBy(id => id, StringComparer.Ordinal).Select(id => new TransferReference
            {
                Id = id, Name = records.TryGetValue(id, out var item) ? item.Name : "Удалённый профиль"
            }).ToArray();
            Rules = rules;
            snapshot.Validate();
            Settings = snapshot;
        }
    }
}
