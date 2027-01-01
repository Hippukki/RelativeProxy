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
        readonly ConnectionSelectionField servers;

        /// <summary>
        /// Закрепление сервера или страны.
        /// </summary>
        readonly ChoiceField pin;

        /// <summary>
        /// Панель самостоятельного или вложенного редактора.
        /// </summary>
        readonly SheetViewModel sheet;

        /// <summary>
        /// Место для подсказки под выбором выхода.
        /// </summary>
        readonly int hintIndex;

        /// <summary>
        /// Позиция утраченного закрепления, либо минус один, если все варианты допустимы.
        /// </summary>
        int unavailable = -1;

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
        /// <param name="panel">Панель, открытая из маршрута или списка групп серверов.</param>
        public ServerPoolEditor(ClientSettings data, ConnectionRecord[] available, ServerPool pool, SheetViewModel panel)
        {
            sheet = panel;
            settings = data;
            eligible = available;
            original = pool;
            poolName = sheet.Add(new TextField("Название группы серверов", pool.Name) { MaxLength = 80 });
            var routes = settings.AllGroups.Where(group => group.Target == "pool" && group.Reference == pool.Id)
                .Select(group => group.Name).ToArray();
            if (routes.Length > 1) sheet.Note("Общий набор · " + string.Join(", ", routes), "Gold");
            servers = sheet.Add(new ConnectionSelectionField("Разрешённые серверы", data, available, pool.Members));
            pin = sheet.Add(new ChoiceField("Выбор выхода", [], -1));
            hintIndex = sheet.Items.Count;
            sheet.Add(new HintItem(""));
            poolName.Changed = UpdateAvailability;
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
            unavailable = -1;
            if (!pinKeys.Contains(previous))
            {
                unavailable = pinKeys.Count;
                pinKeys.Add(previous);
                labels.Add("Закрепление недоступно · выберите замену");
            }
            pin.Enabled = candidates.Count != 0 || unavailable >= 0;
            pin.Options = labels;
            pin.Index = pinKeys.IndexOf(previous);
            DescribeSelection();
        }

        /// <summary>
        /// Не давать подтвердить пустую группу или потерянное закрепление.
        /// </summary>
        void UpdateAvailability() => sheet.CanApply = servers.SelectedCount > 0 && !string.IsNullOrWhiteSpace(poolName.Value) &&
            pin.Index >= 0 && pin.Index < pinKeys.Count && pin.Index != unavailable;

        /// <summary>
        /// Обновить только подсказку и доступность кнопки, не пересоздавая список серверов.
        /// </summary>
        void DescribeSelection()
        {
            UpdateAvailability();
            var hint = SelectionHint();
            if (sheet.Items[hintIndex] is not HintItem previous || previous != hint)
                sheet.Items[hintIndex] = hint;
        }

        /// <summary>
        /// Объяснить последствия текущего выбора для платного пакета до сохранения группы.
        /// </summary>
        /// <returns>Предупреждение либо описание доступных выходов.</returns>
        HintItem SelectionHint()
        {
            if (servers.TotalCount == 0)
                return new HintItem("Добавьте сервер в «Подключениях».");
            if (servers.SelectedCount == 0)
                return new HintItem("Отметьте хотя бы один сервер.");
            if (pin.Index < 0 || pin.Index >= pinKeys.Count || pin.Index == unavailable)
                return new HintItem("Выберите другое закрепление перед сохранением.", true);
            var key = pinKeys[pin.Index];
            var selected = servers.Values.ToHashSet();
            var paid = eligible.Where(server => server.Server.IsProxy && selected.Contains(server.Id) &&
                (key.Length == 0 || key == "server/" + server.Id || server.Country != null && key == "country/" + server.Country)).ToArray();
            if (paid.Length == 0)
                return new HintItem("Для этой группы доступны только отмеченные серверы.");
            if (key.StartsWith("server/", StringComparison.Ordinal))
                return new HintItem($"Закреплённый прокси «{paid[0].Name}» расходует пакет.", true);
            return new HintItem(paid.Length == 1
                ? $"При автовыборе прокси «{paid[0].Name}» может расходовать пакет."
                : "При автовыборе прокси могут расходовать пакет.", true);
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
