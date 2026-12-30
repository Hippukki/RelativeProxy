// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Зафиксированный состав передачи. Сериализация после сверки кода не зависит от состояния элементов окна.
    /// </summary>
    internal sealed class TransferSelection
    {
        /// <summary>
        /// Ревизия, состав которой показан пользователю.
        /// </summary>
        readonly string revision;

        /// <summary>
        /// Выбранные профили в порядке списка подключений.
        /// </summary>
        readonly HashSet<string> profiles;

        /// <summary>
        /// Подписки с отдельным согласием на передачу ссылки.
        /// </summary>
        readonly HashSet<string> access;

        /// <summary>
        /// Параметры расчётного периода без истории трафика.
        /// </summary>
        readonly bool limits;

        /// <summary>
        /// Пользователь выбрал расширенную версию RP2.
        /// </summary>
        public readonly bool Extended;

        /// <summary>
        /// Передавать правила и общий маршрут.
        /// </summary>
        public readonly bool Rules;

        /// <summary>
        /// Количество записей и состав пакета для подтверждения без раскрытия реквизитов.
        /// </summary>
        public string Summary => "Профилей с реквизитами · " + profiles.Count +
            (Rules ? "  ·  С правилами" : "  ·  Без правил") +
            (access.Count == 0 ? "" : "\nСсылок подписок · " + access.Count);

        /// <summary>
        /// Проверить совместимость всех правил с прежним форматом, исключая потерю части условий.
        /// </summary>
        /// <param name="data">Снимок компьютера.</param>
        /// <returns>Условия можно представить двумя списками сайтов и программ.</returns>
        public static bool SupportsLegacyRules(ClientSettings data) => data.LegacyRoutes &&
            !data.Groups.SelectMany(group => group.Items).Any(item => item.Kind == "android");

        /// <summary>
        /// Проверить версию и выбор до создания одноразового сервера.
        /// </summary>
        /// <param name="data">Снимок компьютера.</param>
        /// <param name="profiles">Идентификаторы серверов для отправки.</param>
        /// <param name="extended">Выбор текущего протокола RP2.</param>
        /// <param name="rules">Согласие на перенос маршрутов.</param>
        /// <param name="access">Подписки, для которых разрешена передача ссылки.</param>
        /// <param name="limits">Согласие на перенос настроек лимитов.</param>
        public TransferSelection(ClientSettings data, IEnumerable<string> profiles, bool extended, bool rules,
            IEnumerable<string> access, bool limits)
        {
            revision = data.Revision;
            this.profiles = new HashSet<string>(profiles);
            this.access = new HashSet<string>(access);
            this.limits = limits;
            Extended = extended;
            Rules = rules;
            Validate(data);
        }

        /// <summary>
        /// Запретить отправку неизвестной записи, скрытой ссылки или несогласованное снижение версии.
        /// </summary>
        /// <param name="data">Ревизия для проверки состава.</param>
        void Validate(ClientSettings data)
        {
            if (profiles.Count == 0 && !Rules)
                throw new DisplayError("Отметьте подключения или правила.");
            var chosen = Selected(data);
            if (data.Revision != revision || chosen.Length != profiles.Count)
                throw new DisplayError("Настройки изменились. Подготовьте передачу заново.");
            if (!Extended && (access.Count != 0 || limits || chosen.Any(server => !server.Manual)))
                throw new DisplayError("Для RP1 снимите отметки у ссылок, лимитов и серверов подписок.");
            if (!Extended && Rules && (!SupportsLegacyRules(data) ||
                data.AllGroups.Any(group => group.GroupIcon != null || group.GroupColor != null)))
                throw new DisplayError("Эти правила несовместимы с RP1. Выберите новый формат или передайте только профили.");

            var sources = new HashSet<string>(chosen.Select(server => server.Source));
            var links = data.Subscriptions.Where(source => source.Url != null && sources.Contains(source.Id));
            if (!access.IsSubsetOf(links.Select(source => source.Id)))
                throw new DisplayError("Для каждой отмеченной подписки выберите хотя бы один её сервер.");
        }

        /// <summary>
        /// Отобрать записи без учета порядка в множестве идентификаторов.
        /// </summary>
        /// <param name="data">Снимок компьютера.</param>
        /// <returns>Только явно выбранные серверы.</returns>
        public ConnectionRecord[] Selected(ClientSettings data) =>
            data.Connections.Where(server => profiles.Contains(server.Id)).ToArray();

        /// <summary>
        /// Подготовить разрешённые данные RP2 для просмотра и для последующей отправки.
        /// </summary>
        /// <param name="data">Исходная ревизия.</param>
        /// <returns>Проверенный набор расширенного формата.</returns>
        public TransferBundle ExtendedBundle(ClientSettings data)
        {
            if (!Extended)
                throw new InvalidOperationException();
            Validate(data);
            return new TransferBundle(data, profiles, Rules, access, limits);
        }

        /// <summary>
        /// Собрать данные заново после подтверждения пользователем версии и кода.
        /// </summary>
        /// <param name="current">Актуальные настройки компьютера.</param>
        /// <returns>Данные для единственного подтверждённого сеанса TLS.</returns>
        public byte[] Encode(ClientSettings current)
        {
            if (Extended)
                return TransferPacket.Encode(ExtendedBundle(current));
            Validate(current);
            var records = Selected(current).Select(server =>
                new KeyValuePair<string, Profile>(server.Name, server.Server.Proxy()));
            return TransferPacket.Encode(records, Rules ? current.LegacyPlan() : null);
        }
    }
}
