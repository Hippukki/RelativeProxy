// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор одного общего списка выходов. Изменяет только черновик при подтверждении маршрута.
    /// </summary>
    internal sealed class ServerPoolEditor : PageColumn
    {
        /// <summary>
        /// Настройки до начала редактирования.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Подключения с действующим сроком доступа.
        /// </summary>
        readonly ConnectionRecord[] eligible;

        /// <summary>
        /// Ссылки на страну или сервер в порядке вариантов закрепления. Пустая строка означает автовыбор.
        /// </summary>
        readonly List<string> pinKeys = new List<string>();

        /// <summary>
        /// Исходный набор с постоянным идентификатором.
        /// </summary>
        ServerPool original;

        /// <summary>
        /// Название общего набора.
        /// </summary>
        TextBox poolName;

        /// <summary>
        /// Отмеченные серверы, включая скрытые текущим поиском.
        /// </summary>
        CheckPicker servers;

        /// <summary>
        /// Выбор между автоматическим режимом, страной и конкретным сервером.
        /// </summary>
        ComboBox pin;

        /// <summary>
        /// Состав отмеченных серверов и влияние закрепления на возможный расход пакета.
        /// </summary>
        Label composition;

        /// <summary>
        /// Подготовить редактор с теми же доступными профилями, что и у маршрута.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="settings">Исходная ревизия.</param>
        /// <param name="eligible">Допустимые серверы.</param>
        public ServerPoolEditor(float scale, ClientSettings settings, ConnectionRecord[] eligible) : base(scale)
        {
            AutoScroll = false;
            this.settings = settings;
            this.eligible = eligible;
        }

        /// <summary>
        /// Сохранять ширину родительской страницы и отводить место под изменившиеся подписи списка.
        /// </summary>
        /// <param name="args">Причина перерасчёта расположения полей.</param>
        protected override void OnLayout(LayoutEventArgs args)
        {
            base.OnLayout(args);
            if (Controls.Count == 0 || Disposing)
                return;
            int required = Controls.Cast<Control>().Sum(item => item.Height + item.Margin.Vertical);
            if (Height != required)
                Height = required;
        }

        /// <summary>
        /// Показать общий список и затронутые им назначения.
        /// </summary>
        /// <param name="pool">Исходный или новый набор серверов.</param>
        /// <param name="suggestion">Предлагаемое название для нового набора.</param>
        public void Edit(ServerPool pool, string suggestion)
        {
            original = pool;
            SuspendLayout();
            try
            {
                ClearPage();
                poolName = Input("Название группы серверов", pool.Name ?? suggestion, 80);
                var routes = settings.AllGroups.Where(group => group.Target == "pool" && group.Reference == pool.Id)
                    .Select(group => group.Name).ToArray();
                if (routes.Length > 1)
                    Note("Общий набор · " + string.Join(", ", routes), Theme.Amber);

                var options = eligible.Select(server =>
                    new KeyValuePair<string, string>(server.Id, RouteText.Profile(settings, server)));
                servers = new CheckPicker(this, "Разрешённые серверы · поиск", options, pool.Members, 120);
                composition = Note("", Theme.Soft, 13);
                pin = Choice("Выбор выхода", Array.Empty<string>(), -1);
                pin.SelectionChangeCommitted += (sender, args) => DescribeSelection();
                string selection = "";
                if (pool.Pin != null)
                    selection = "server/" + pool.Pin;
                else if (pool.Country != null)
                    selection = "country/" + pool.Country;
                ShowPins(selection);
                servers.Changed = () => ShowPins(pinKeys[pin.SelectedIndex]);
            }
            finally { ResumeLayout(true); }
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
            pin.Items.Clear();
            pin.Items.AddRange(labels.ToArray());
            pin.SelectedIndex = pinKeys.IndexOf(previous);
            DescribeSelection();
        }

        /// <summary>
        /// Обновить предупреждение при изменении серверов или закрепления до сохранения группы.
        /// </summary>
        void DescribeSelection()
        {
            var selected = new HashSet<string>(servers.Values);
            var members = eligible.Where(server => selected.Contains(server.Id)).ToList();
            var key = pinKeys[pin.SelectedIndex];
            bool proxy = members.Any(server => server.Server.IsProxy);
            bool vpn = members.Any(server => !server.Server.IsProxy);
            string label = members.Count == 0 ? "Серверы не выбраны" : "VPN";
            if (proxy)
                label = vpn ? "VPN и прокси" : "Прокси";

            bool paid = members.Any(server => server.Server.IsProxy &&
                (key.Length == 0 || key == "server/" + server.Id || server.Country != null && key == "country/" + server.Country));
            composition.ForeColor = paid ? Theme.Amber : Theme.Soft;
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
            pool.Name = poolName.Text.Trim();
            if (pool.Name.Length == 0 || draft.Pools.Any(other => other.Id != pool.Id &&
                pool.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Назовите группу серверов. У двух наборов должны быть разные названия.");

            pool.Members = servers.Values.ToList();
            if (pool.Members.Count == 0)
                throw new DisplayError("Отметьте хотя бы один разрешённый сервер.");
            var key = pinKeys[pin.SelectedIndex];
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
