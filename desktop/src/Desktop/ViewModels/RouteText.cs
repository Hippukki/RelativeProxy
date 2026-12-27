// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Общие подписи направлений, источников, причин отказа и состава пользовательских групп.
    /// </summary>
    internal static class RouteText
    {
        /// <summary>
        /// Показать время измерения и только фактически подтверждённый адрес.
        /// </summary>
        /// <param name="reading">Последний результат проверки.</param>
        /// <returns>Подробности измерения для карточек сервера и маршрута.</returns>
        public static string Reading(ExitReading reading)
        {
            if (reading == null) return "Нет измерений";
            string result = reading.Available ? reading.Milliseconds + " мс" : "Выход не ответил";
            result += " · " + DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("g");
            if (reading.Exit != null)
                result += " · " + reading.Exit.Address + " · " + (Countries.Name(reading.Exit.Country) ?? "Страна неизвестна");
            return result;
        }

        /// <summary>
        /// Пояснить остановку именно по действующему тарифу. Ошибка учёта не означает исчерпания пакета.
        /// </summary>
        /// <param name="data">Снимок активной конфигурации.</param>
        /// <param name="decision">Подтверждённое решение.</param>
        /// <returns>Причина и дата возобновления, если она известна.</returns>
        public static string StopReason(ClientSettings data, RouteDecision decision)
        {
            if (decision.LimitedProfile == null)
                return decision.Reason;
            var record = data.Connections.Find(item => item.Id == decision.LimitedProfile);
            var limit = data.Limits.Find(item => item.Profile == decision.LimitedProfile);
            if (record == null || limit == null)
                return decision.Reason;
            if (decision.AccountingUnavailable)
                return record.Name + " · " + decision.Reason;
            var date = TrafficDates.NextPeriod(DateTime.Today, limit.Day);
            return record.Name + " · лимит исчерпан. Новый период с " + date.ToString("dd.MM.yyyy") + ".";
        }

        /// <summary>
        /// Выбрать пиктограмму по составу и назначению, не анализируя пользовательское имя.
        /// </summary>
        /// <param name="group">Группа сервисов.</param>
        /// <param name="direct">Направление работает напрямую.</param>
        /// <param name="proxy">Сервер является HTTP- или HTTPS-прокси.</param>
        /// <returns>Пиктограмма строки.</returns>
        public static string Symbol(RouteGroup group, bool direct, bool proxy)
        {
            if (direct)
                return group.AlwaysDirect ? "Landmark" : "Globe";
            if (group.Items.Any(item => item.Kind == "service" && (item.Name == "youtube" || item.Name == "twitch")))
                return "CirclePlay";
            return proxy ? "BriefcaseBusiness" : "ShieldCheck";
        }

        /// <summary>
        /// Обозначить назначения одинаковыми цветами во всех сводках.
        /// </summary>
        /// <param name="direct">Прямой выход.</param>
        /// <param name="proxy">HTTP- или HTTPS-прокси.</param>
        /// <returns>Цвет значка.</returns>
        public static string Accent(bool direct, bool proxy) => direct ? "Mint" : proxy ? "Gold" : "Sky";

        /// <summary>
        /// Кратко назвать профиль без адреса и логина.
        /// </summary>
        /// <param name="profile">Выбранный сервер.</param>
        /// <returns>Тип подключения и имя профиля.</returns>
        public static string ShortProfile(ConnectionRecord profile) =>
            (profile.Server.IsProxy ? "Прокси" : "VPN") + " · " + profile.Name;

        /// <summary>
        /// Показать сервер с источником и типом выхода, в том числе для платного резерва.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="connection">Запись сервера в пределах одного источника.</param>
        /// <returns>Название сервера и его источника.</returns>
        public static string Profile(ClientSettings data, ConnectionRecord connection)
        {
            if (connection == null)
                return "Профиль недоступен";
            var source = data.Subscriptions.Find(subscription => subscription.Id == connection.Source)?.Name ?? "Свой профиль";
            var country = Countries.Name(connection.Country);
            return connection.Name + " · " + (connection.Server.IsProxy ? "Прокси" : "VPN") + " · " + source +
                (country == null ? "" : " · " + country);
        }

        /// <summary>
        /// Объяснить основной маршрут до выбора конкретного узла.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <returns>Подпись маршрута до проверки доступности.</returns>
        public static string Target(ClientSettings data, RouteGroup group)
        {
            if (group.Paused)
                return "Приостановлено · выберите замену";
            if (group.AlwaysDirect)
                return "Всегда напрямую";
            if (group.Target == "direct")
                return "Напрямую";
            if (group.Target == "active")
                return "Активный профиль · " + (data.Active?.Name ?? "не выбран");
            if (group.Target == "profile")
                return Profile(data, data.Connections.Find(connection => connection.Id == group.Reference));
            var pool = data.Pools.Find(candidate => candidate.Id == group.Reference);
            if (pool == null)
                return "Группа серверов недоступна";
            var members = new HashSet<string>(pool.Members);
            var known = data.Connections.Where(connection => members.Contains(connection.Id)).ToList();
            var pinned = known.Find(connection => connection.Id == pool.Pin);
            if (pool.Pin != null)
                return pool.Name + " · " + (pinned == null ? "Закрепление недоступно · выберите замену" : "Закреплён · " + pinned.Name);
            if (pool.Country != null)
                known.RemoveAll(connection => connection.Country != pool.Country);
            var choice = pool.Country != null ? "Только " + (Countries.Name(pool.Country) ?? pool.Country) : "Автовыбор";
            return pool.Name + " · " + choice + (known.Count == 0 ? " · нет серверов" : " · " + known.Count);
        }

        /// <summary>
        /// Указать последствия отказа и возможные затраты.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <returns>Текст с последствиями отказа.</returns>
        public static string Failure(ClientSettings data, RouteGroup group)
        {
            if (group.Target == "direct")
                return "Только обычная сеть. Сайт видит ваш IP.";
            switch (group.Failure)
            {
                case "direct":
                    return "При отказе перейти напрямую. Изменится видимый IP.";
                case "immediate":
                    return "При обрыве остановить передачу сразу.";
                case "backup":
                    var backup = data.Connections.Find(connection => connection.Id == group.Backup);
                    return "Резерв · " + Profile(data, backup) + (backup?.Server.IsProxy == true ? ". Будет расходоваться пакет." : ".");
                default:
                    return "Использовать только разрешённые серверы. Если они недоступны, остановить передачу.";
            }
        }

        /// <summary>
        /// Перечислить сервисы и ручные записи, сохраняя различие программ и доменов.
        /// </summary>
        /// <param name="catalog">Принятая версия каталога.</param>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <returns>Перечень сервисов и ручных условий.</returns>
        public static string Items(ServiceCatalog catalog, RouteGroup group) => string.Join(", ",
            group.Items.Select(item => item.Kind == "service" ? catalog.Get(item.Name).Name :
                item.Kind == "full" ? "full:" + item.Name :
                item.Kind == "android" ? item.Name + " (Android)" : item.Name));
    }
}
