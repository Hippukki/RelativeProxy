// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Единый редактор для отдельного набора серверов и назначения внутри группы.
    /// </summary>
    internal sealed class ServerPoolEditor
    {
        /// <summary>
        /// Сохранённые профили и правила.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Доступные источники без истёкших подписок.
        /// </summary>
        readonly ConnectionRecord[] eligible;

        /// <summary>
        /// Связь между выбором пользователя и идентификаторами.
        /// </summary>
        readonly List<string> pinKeys = new();

        /// <summary>
        /// Неизменяемый источник черновика.
        /// </summary>
        readonly ServerPool original;

        /// <summary>
        /// Название набора.
        /// </summary>
        readonly TextField poolName;

        /// <summary>
        /// Разрешённые выходы.
        /// </summary>
        readonly SelectionField servers;

        /// <summary>
        /// Закрепление сервера или страны.
        /// </summary>
        readonly ChoiceField pin;

        /// <summary>
        /// Оценка использования платного пакета.
        /// </summary>
        readonly NoteItem composition;

        /// <summary>
        /// Поля в порядке отображения.
        /// </summary>
        public List<object> Fields { get; } = new();

        /// <summary>
        /// Исключить подписки с истёкшим сроком.
        /// </summary>
        /// <param name="data">Текущие профили.</param>
        /// <returns>Серверы для назначения или резерва.</returns>
        public static ConnectionRecord[] Eligible(ClientSettings data)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var expired = data.Subscriptions.Where(source => source.Expired(now)).Select(source => source.Id).ToHashSet();
            return data.Connections.Where(server => !expired.Contains(server.Source)).ToArray();
        }

        /// <summary>
        /// Подготовить выбор выходов и ограничений.
        /// </summary>
        /// <param name="data">Настройки до начала редактирования.</param>
        /// <param name="available">Доступные подключения.</param>
        /// <param name="pool">Исходный набор.</param>
        /// <param name="suggestion">Название для нового набора.</param>
        public ServerPoolEditor(ClientSettings data, ConnectionRecord[] available, ServerPool pool, string suggestion)
        {
            settings = data;
            eligible = available;
            original = pool;
            poolName = new TextField("Название группы серверов", pool.Name ?? suggestion) { MaxLength = 80 };
            Fields.Add(poolName);
            var routes = settings.AllGroups.Where(group => group.Target == "pool" && group.Reference == pool.Id)
                .Select(group => group.Name).ToArray();
            if (routes.Length > 1) Fields.Add(new NoteItem("Общий набор · " + string.Join(", ", routes), "Gold"));
            var options = eligible.Select(server => KeyValuePair.Create(server.Id, RouteText.Profile(settings, server)));
            servers = new SelectionField("Разрешённые серверы · поиск", options, pool.Members);
            composition = new NoteItem("", "Gold");
            pin = new ChoiceField("Выбор выхода", Array.Empty<string>(), -1);
            Fields.AddRange([servers, composition, pin]);
            ShowPins(pool.Pin != null ? "server/" + pool.Pin : pool.Country != null ? "country/" + pool.Country : "");
            pin.Changed = DescribeSelection;
            servers.Changed = () => ShowPins(pin.Index < 0 ? "" : pinKeys[pin.Index]);
        }

        /// <summary>
        /// Обновить список закреплений, сохраняя недоступное значение до явной замены.
        /// </summary>
        /// <param name="previous">Текущий ключ закрепления или пустая строка для автовыбора.</param>
        void ShowPins(string previous)
        {
            var selected = new HashSet<string>(servers.Values);
            var candidates = eligible.Where(server => selected.Contains(server.Id)).ToList();
            var labels = new List<string> { "Автовыбор из отмеченных" };
            pinKeys.Clear();
            pinKeys.Add("");
            foreach (var country in candidates.Select(server => server.Country).Where(code => code != null).Distinct())
            {
                pinKeys.Add("country/" + country);
                labels.Add("Только " + (Countries.Name(country) ?? country));
            }
            foreach (var server in candidates)
            {
                pinKeys.Add("server/" + server.Id);
                labels.Add("Закрепить · " + RouteText.Profile(settings, server));
            }
            if (!pinKeys.Contains(previous))
            {
                pinKeys.Add(previous);
                labels.Add("Закрепление недоступно · выберите замену");
            }
            pin.Options = labels;
            pin.Index = pinKeys.IndexOf(previous);
            DescribeSelection();
        }

        /// <summary>
        /// Обновить предупреждение при изменении серверов или закрепления до сохранения группы.
        /// </summary>
        void DescribeSelection()
        {
            var selected = new HashSet<string>(servers.Values);
            var members = eligible.Where(server => selected.Contains(server.Id)).ToList();
            if (pin.Index < 0 || pin.Index >= pinKeys.Count) return;
            var key = pinKeys[pin.Index];
            bool proxy = members.Any(server => server.Server.IsProxy);
            bool vpn = members.Any(server => !server.Server.IsProxy);
            string label = members.Count == 0 ? "Серверы не выбраны" : "VPN";
            if (proxy)
                label = vpn ? "VPN и прокси" : "Прокси";

            bool paid = members.Any(server => server.Server.IsProxy &&
                (key.Length == 0 || key == "server/" + server.Id || server.Country != null && key == "country/" + server.Country));

            if (paid)
                label += key.StartsWith("server/", StringComparison.Ordinal)
                    ? " · закреплённый прокси расходует пакет"
                    : " · автовыбор может расходовать пакет";
            composition.Text = label;
        }

        /// <summary>
        /// Проверить набор и записать его в черновик, не меняя другие маршруты по отдельности.
        /// </summary>
        /// <param name="draft">Копия настроек до подтверждения.</param>
        /// <returns>Постоянный ключ общего набора.</returns>
        public string ApplyTo(ClientSettings draft)
        {
            var pool = SettingsCodec.Clone(original);
            pool.Name = poolName.Value.Trim();
            if (pool.Name.Length == 0 || draft.Pools.Any(other => other.Id != pool.Id &&
                pool.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Назовите группу серверов. У двух наборов должны быть разные названия.");

            var members = servers.Values;
            if (!pool.Members.ToHashSet().SetEquals(members))
                pool.Members = members.ToList();
            if (pool.Members.Count == 0)
                throw new DisplayError("Отметьте хотя бы один разрешённый сервер.");
            if (pin.Index < 0) throw new DisplayError("Выберите способ назначения выхода.");
            var key = pinKeys[pin.Index];
            pool.Pin = key.StartsWith("server/", StringComparison.Ordinal) ? key.Substring("server/".Length) : null;
            pool.Country = key.StartsWith("country/", StringComparison.Ordinal) ? key.Substring("country/".Length) : null;
            bool serverMissing = pool.Pin != null && !pool.Members.Contains(pool.Pin);
            bool countryMissing = pool.Country != null &&
                !eligible.Any(server => pool.Members.Contains(server.Id) && server.Country == pool.Country);
            if (serverMissing || countryMissing)
                throw new DisplayError("Выберите доступное закрепление. Страна не изменится автоматически.");

            draft.Pools.RemoveAll(other => other.Id == pool.Id);
            draft.Pools.Add(pool);
            return pool.Id;
        }
    }
}
