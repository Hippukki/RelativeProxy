// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Подготовка переноса на Android. Доступ к ссылкам подписок согласуется отдельно от серверов.
    /// </summary>
    internal static class TransferWindow
    {
        /// <summary>
        /// Предложить выбор формата, списка подключений, правил и прав доступа и подтвердить их перед обменом.
        /// </summary>
        /// <param name="owner">Окно, открывшее перенос.</param>
        /// <param name="data">Проверенный снимок настроек.</param>
        public static void Show(Form owner, ClientSettings data)
        {
            var networks = PairNetwork.List();
            if (networks.Length == 0)
                throw new DisplayError("Нет частной сети IPv4. Подключите телефон и компьютер к одной сети Wi-Fi.");
            using (var dialog = new EditorWindow("Перенос на Android", "Проверить состав", 730, 690))
            {
                var body = dialog.Body;
                var protocol = body.Choice("Версия приложения на телефоне", new[]
                {
                    "Текущая · RP2 с группами и подписками",
                    "Прежняя · RP1 только с совместимыми данными"
                });
                var network = body.Choice("Частная сеть компьютера", networks.Select(n => n.ToString()).ToArray());
                var initial = data.ActiveId != null ? new[] { data.ActiveId } : Array.Empty<string>();
                var records = data.Connections.ToDictionary(c => c.Id);
                var profiles = new CheckPicker(body, "Выберите подключения · поиск по названию", data.Connections.Select(c =>
                    new KeyValuePair<string, string>(c.Id, RouteText.Profile(data, c))), initial, 130);
                var include = body.Check("Включить правила, исключения и общий маршрут", false);
                var limits = body.Check("Передать настройки лимитов без истории расхода", false);
                var allowed = data.Subscriptions.Where(s => s.Url != null).ToArray();
                var access = allowed.Length == 0 ? null : new CheckPicker(body,
                    "Отдельно разрешить передачу ссылок подписок", allowed.Select(s =>
                        new KeyValuePair<string, string>(s.Id, s.Name)), Array.Empty<string>(), 90);
                body.Note("Пароли выбранных серверов нужны для входа. Без ссылки на подписку телефон получит только выбранные узлы. Со ссылкой он сможет запросить у поставщика весь список.", Theme.Amber);
                var note = body.Note("", Theme.Amber);
                bool legacyRules = data.LegacyRoutes && !data.Groups.SelectMany(g => g.Items).Any(i => i.Kind == "android");
                void Update()
                {
                    bool compatible = protocol.SelectedIndex == 1;
                    limits.Enabled = !compatible;
                    include.Enabled = !compatible || legacyRules;
                    if (!limits.Enabled)
                        limits.Checked = false;
                    if (!include.Enabled)
                        include.Checked = false;
                    note.Text = compatible ?
                        "RP1 передаёт только ручные HTTP/HTTPS-профили. Снимите отметки у остальных. Подписки, лимиты и выбор активного профиля останутся на компьютере." +
                        (legacyRules ? "" : " Эта версия телефона не поддерживает текущие группы. Правила передаваться не будут.") :
                        "После получения можно сопоставить программы и отсутствующие профили. Настройки устройств независимы.";
                }
                protocol.SelectedIndexChanged += (s, e) => Update();
                Update();
                PairWindow session = null;
                dialog.Submit = () =>
                {
                    bool extended = protocol.SelectedIndex == 0;
                    var ids = profiles.Values;
                    var sendAccess = access?.Values ?? Array.Empty<string>();
                    bool rules = include.Checked;
                    bool sendLimits = limits.Checked;
                    if (ids.Length == 0 && !rules)
                        throw new DisplayError("Отметьте подключения или правила.");
                    if (!extended && (sendAccess.Length != 0 || ids.Any(id => !records[id].Manual)))
                        throw new DisplayError("Для RP1 снимите отметки у ссылок и серверов подписок.");
                    if (sendAccess.Any(source => !ids.Any(id => records[id].Source == source)))
                        throw new DisplayError("Для каждой отмеченной подписки выберите хотя бы один её сервер.");
                    var chosen = ids.Select(id => records[id]).ToArray();
                    var bundle = extended ? new TransferBundle(data, ids, rules, sendAccess, sendLimits) : null;
                    var plan = !extended && rules ? data.LegacyPlan() : null;
                    string summary = "Профилей с реквизитами · " + ids.Length + (rules ? "  ·  С правилами" : "  ·  Без правил") +
                        (sendAccess.Length != 0 ? "\nСсылок подписок · " + sendAccess.Length : "");
                    using (var review = new EditorWindow("Состав переноса", "Показать QR", 586, 632))
                    {
                        var preview = review.Body;
                        preview.Note((extended ? "RP2" : "RP1") + "  ·  " + summary, Theme.Text, 16, true);
                        preview.Note(string.Join("\n", chosen.Select(c => RouteText.Profile(data, c))));
                        if (rules)
                            preview.Note("Правила · " + string.Join(", ", data.AllGroups.Select(g => g.Name)));
                        if (bundle != null)
                        {
                            if (bundle.Settings.Limits.Count > 0)
                                preview.Note("Лимитов без истории · " + bundle.Settings.Limits.Count);
                            if (bundle.Missing.Length > 0)
                                preview.Note("Потребуют сопоставления · " + string.Join(", ", bundle.Missing.Select(m => m.Name)), Theme.Amber);
                            if (sendAccess.Length > 0)
                                preview.Note("Будут переданы ссылки обновления · " +
                                    string.Join(", ", allowed.Where(a => sendAccess.Contains(a.Id)).Select(a => a.Name)), Theme.Amber);
                        }
                        else
                            preview.Note(note.Text, Theme.Amber);
                        preview.Note("Подтверждайте передачу только после сверки кода на обоих устройствах.");
                        if (review.ShowDialog(dialog) != DialogResult.OK)
                            return false;
                    }
                    byte[] BuildPacket()
                    {
                        var current = UserSettings.Load();
                        if (current.Revision != data.Revision)
                            throw new DisplayError("Настройки изменились. Подготовьте передачу заново.");
                        if (extended)
                            return TransferPacket.Encode(new TransferBundle(current, ids, rules, sendAccess, sendLimits));
                        var selected = new HashSet<string>(ids);
                        return TransferPacket.Encode(current.Connections.Where(c => selected.Contains(c.Id)).Select(c =>
                            new KeyValuePair<string, Profile>(c.Name, c.Server.Proxy())), plan);
                    }
                    session = new PairWindow(networks[network.SelectedIndex], extended, summary, BuildPacket);
                    return true;
                };
                if (dialog.ShowDialog(owner) == DialogResult.OK)
                    using (session)
                        session.ShowDialog(owner);
            }
        }
    }
}
