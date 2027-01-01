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
        /// <returns>Подсказка для строки подключения.</returns>
        public static string Reading(ExitReading reading)
        {
            if (reading == null)
                return "Нет измерений";
            var date = new LocalDateItem(reading.Available ? "Проверено" : "Последняя проверка", reading.Time);
            string result = reading.Available ? $"Задержка   {reading.Milliseconds} мс" : "Выход не ответил";
            if (reading.Available && reading.Exit != null)
            {
                result += Environment.NewLine + "Внешний IP   " + reading.Exit.Address;
                result += Environment.NewLine + "Страна выхода   " + (Countries.Name(reading.Exit.Country) ?? "Нет данных");
            }
            return result + Environment.NewLine + $"{date.Label}   {date.Date}   {date.Time}";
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
            var country = Countries.Name(connection.Country);
            return connection.Name + " · " + ProfileSource(data, connection) + (country == null ? "" : " · " + country);
        }

        /// <summary>
        /// Показать тип и источник отдельной подписью рядом с именем сервера.
        /// </summary>
        /// <param name="data">Снимок источников.</param>
        /// <param name="connection">Профиль из этого снимка.</param>
        /// <returns>Тип подключения и название подписки либо признак ручного ввода.</returns>
        public static string ProfileSource(ClientSettings data, ConnectionRecord connection)
        {
            var source = data.Subscriptions.Find(subscription => subscription.Id == connection.Source)?.Name ?? "Свой профиль";
            return (connection.Server.IsProxy ? "Прокси" : "VPN") + " · " + source;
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
                return "Трафик заблокирован";
            if (group.AlwaysDirect)
                return "Всегда напрямую";
            if (group.Target == "direct")
                return "Напрямую";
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
