// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Согласование версии, состава и доступа к ссылкам перед показом QR-кода.
    /// </summary>
    internal sealed class TransferWindow : EditorWindow
    {
        /// <summary>
        /// Состав списка на момент открытия формы.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Выбор между текущим и прежним протоколом.
        /// </summary>
        readonly ComboBox protocol;

        /// <summary>
        /// Индекс частной сети компьютера для временного сервера.
        /// </summary>
        readonly ComboBox network;

        /// <summary>
        /// Серверы, для которых будут переданы реквизиты.
        /// </summary>
        readonly CheckPicker profiles;

        /// <summary>
        /// Согласие на передачу правил.
        /// </summary>
        readonly CheckBox rules;

        /// <summary>
        /// Выбор переноса параметров лимитов.
        /// </summary>
        readonly CheckBox limits;

        /// <summary>
        /// Отдельный список разрешений на передачу ссылок обновления.
        /// </summary>
        readonly CheckPicker links;

        /// <summary>
        /// Последствия выбора совместимого режима.
        /// </summary>
        readonly Label note;

        /// <summary>
        /// Подтверждённый выбор без ссылок на элементы управления.
        /// </summary>
        TransferSelection approved;

        /// <summary>
        /// Подготовить выбор серверов и источников.
        /// </summary>
        /// <param name="data">Ревизия компьютера.</param>
        /// <param name="networks">Доступные сети с частными адресами.</param>
        internal TransferWindow(ClientSettings data, PairNetwork[] networks)
            : base("Перенос на Android", "Проверить состав", 730, 690)
        {
            settings = data;
            protocol = Body.Choice("Версия приложения на телефоне", new[]
            {
                "Текущая · RP2 с группами и подписками",
                "Прежняя · RP1 только с совместимыми данными",
                "RP2 до V2Fly · без наборов и правил"
            });
            network = Body.Choice("Частная сеть компьютера", networks.Select(adapter => adapter.ToString()).ToArray());
            var initial = data.Active == null ? Array.Empty<string>() : new[] { data.ActiveId };
            var choices = data.Connections.Select(server =>
                new KeyValuePair<string, string>(server.Id, RouteText.Profile(data, server)));
            profiles = new CheckPicker(Body, "Выберите подключения · поиск по названию", choices, initial, 130);
            rules = Body.Check("Включить правила, исключения и общий маршрут", false);
            limits = Body.Check("Передать настройки лимитов без истории расхода", false);

            var sources = data.Subscriptions.Where(source => source.Url != null)
                .Select(source => new KeyValuePair<string, string>(source.Id, source.Name)).ToArray();
            if (sources.Length > 0)
                links = new CheckPicker(Body, "Отдельно разрешить передачу ссылок подписок", sources, Array.Empty<string>(), 90);
            Body.Note("Пароли выбранных серверов нужны для входа. Без ссылки на подписку телефон получит только выбранные узлы. " +
                "Со ссылкой он сможет запросить у поставщика весь список.", Theme.Amber);
            note = Body.Note("", Theme.Amber);
            protocol.SelectedIndexChanged += (sender, args) => UpdateProtocol();
            UpdateProtocol();
            Submit = Review;
        }

        /// <summary>
        /// Открыть сеанс только после подтверждения состава.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="data">Текущий снимок настроек.</param>
        public static void Show(Form owner, ClientSettings data)
        {
            var networks = PairNetwork.List();
            if (networks.Length == 0)
                throw new DisplayError("Нет частной сети IPv4. Подключите телефон и компьютер к одной сети Wi-Fi.");

            TransferSelection choice;
            PairNetwork selected;
            using (var dialog = new TransferWindow(data, networks))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK)
                    return;
                choice = dialog.approved;
                selected = networks[dialog.network.SelectedIndex];
            }
            using (var session = new PairWindow(selected, choice.Extended, choice.Summary, () => choice.Encode(UserSettings.Load())))
                session.ShowDialog(owner);
        }

        /// <summary>
        /// Показать ограничения прежнего телефона и исключить недоступные действия.
        /// </summary>
        void UpdateProtocol()
        {
            bool legacy = protocol.SelectedIndex == 1;
            limits.Enabled = !legacy;
            rules.Enabled = protocol.SelectedIndex != 2 && (!legacy || TransferSelection.SupportsLegacyRules(settings));
            if (!limits.Enabled)
                limits.Checked = false;
            if (!rules.Enabled)
                rules.Checked = false;

            note.Text = legacy
                ? "RP1 передаёт только ручные HTTP/HTTPS-профили. Снимите отметки у остальных. " +
                    "Подписки, лимиты и выбор активного профиля останутся на компьютере."
                : "После получения можно сопоставить программы и отсутствующие профили. Настройки устройств независимы.";
            if (!rules.Enabled)
                note.Text += " Эта версия телефона не поддерживает текущие группы. Правила передаваться не будут.";
        }

        /// <summary>
        /// Показать все пересылаемые категории без показа адресов серверов и ссылок.
        /// </summary>
        /// <returns>Истина после явного подтверждения передачи.</returns>
        bool Review()
        {
            var choice = new TransferSelection(settings, profiles.Values, protocol.SelectedIndex != 1,
                rules.Checked, links?.Values ?? Array.Empty<string>(), limits.Checked);
            using (var review = new EditorWindow("Состав переноса", "Показать QR", 586, 632))
            {
                var preview = review.Body;
                preview.Note((choice.Extended ? "RP2" : "RP1") + "  ·  " + choice.Summary, Theme.Text, 16, true);
                preview.Note(string.Join("\n", choice.Selected(settings).Select(server => RouteText.Profile(settings, server))));
                if (protocol.SelectedIndex == 2)
                    preview.Note("Телефон получит подключения без правил. Группы и исключения телефона не изменятся.", Theme.Amber);
                if (choice.Rules && settings.Catalog != null)
                    preview.Note("Для закреплённых адресов нужен Android с поддержкой V2Fly. На старом телефоне выберите RP2 без правил.", Theme.Amber);
                if (choice.Rules)
                    preview.Note("Правила · " + string.Join(", ", settings.AllGroups.Select(group => group.Name)));
                if (choice.Extended)
                    DescribeExtended(preview, choice.ExtendedBundle(settings));
                else
                    preview.Note(note.Text, Theme.Amber);
                preview.Note("Подтверждайте передачу только после сверки кода на обоих устройствах.");
                if (review.ShowDialog(this) != DialogResult.OK)
                    return false;
            }
            approved = choice;
            return true;
        }

        /// <summary>
        /// Указать пропущенные выходы и источники, для которых телефон получит доступ к обновлению.
        /// </summary>
        /// <param name="preview">Область предпросмотра.</param>
        /// <param name="bundle">Данные расширенной версии после проверки разрешений.</param>
        static void DescribeExtended(PageColumn preview, TransferBundle bundle)
        {
            if (bundle.Settings.Limits.Count > 0)
                preview.Note("Лимитов без истории · " + bundle.Settings.Limits.Count);
            if (bundle.Missing.Length > 0)
                preview.Note("Потребуют сопоставления · " + string.Join(", ", bundle.Missing.Select(item => item.Name)), Theme.Amber);
            var sources = bundle.Settings.Subscriptions.Where(source => source.Url != null).Select(source => source.Name).ToArray();
            if (sources.Length > 0)
                preview.Note("Будут переданы ссылки обновления · " + string.Join(", ", sources), Theme.Amber);
        }
    }
}
