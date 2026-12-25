// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Общие подписи направлений, источников, причин отказа и состава пользовательских групп.
    /// </summary>
    internal static class RouteText
    {
        /// <summary>
        /// Показать сервер с источником и типом выхода, в том числе для платного резерва.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <returns>Название сервера и его источника.</returns>
        public static string Profile(ClientSettings data, ConnectionRecord c)
        {
            if (c == null)
                return "Профиль недоступен";
            var source = data.Subscriptions.Find(s => s.Id == c.Source)?.Name ?? "Свой профиль";
            var country = Countries.Name(c.Country);
            return c.Name + " · " + (c.Server.IsProxy ? "Прокси" : "VPN") + " · " + source +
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
                return Profile(data, data.Connections.Find(c => c.Id == group.Reference));
            var pool = data.Pools.Find(p => p.Id == group.Reference);
            if (pool == null)
                return "Группа серверов недоступна";
            return pool.Name + " · " + (pool.Pin != null ? "Закреплён сервер" :
                pool.Country != null ? "Только " + (Countries.Name(pool.Country) ?? pool.Country) :
                "Автовыбор из " + pool.Members.Count);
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
                case "direct": return "При отказе перейти напрямую. Изменится видимый IP.";
                case "immediate": return "При обрыве остановить передачу сразу.";
                case "backup":
                    var backup = data.Connections.Find(c => c.Id == group.Backup);
                    return "Резерв · " + Profile(data, backup) + (backup?.Server.IsProxy == true ? ". Будет расходоваться пакет." : ".");
                default: return "Использовать только разрешённые серверы. Если они недоступны, остановить передачу.";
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
                item.Kind == "android" ? item.Name + " (Android)" : item.Name));
    }
}
