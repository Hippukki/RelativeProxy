// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <remarks>Прогноз и работающий туннель используют один алгоритм выбора допустимого выхода.</remarks>
    internal sealed partial class SessionPlan
    {
        /// <summary>
        /// Отделить прогноз без измерений от выбора по фактическим результатам проверок.
        /// </summary>
        /// <param name="route">Скомпилированный маршрут.</param>
        /// <param name="latency">Миллисекунды по профилям, ноль для отказа. Отсутствие карты означает прогноз.</param>
        /// <param name="previous">Последний работающий сервер этой группы.</param>
        /// <param name="blocked">Профили, остановленные по лимиту.</param>
        /// <param name="now">Момент проверки в секундах Unix.</param>
        /// <param name="countries">Фактические страны проверенных выходов либо отсутствие измерений.</param>
        /// <returns>Разрешённый выход или явная остановка с объяснением.</returns>
        public RouteDecision Choose(ExitRoute route, IReadOnlyDictionary<string, int> latency, string previous,
            ISet<string> blocked, long now, IReadOnlyDictionary<string, string> countries = null)
        {
            var g = Groups[route.Id];
            if (g.Paused)
                return new RouteDecision(ExitRoute.Block, "Назначение приостановлено. Выберите замену.");
            if (route.DirectOnly)
                return new RouteDecision(ExitRoute.Direct, g.AlwaysDirect ?
                    "Приложение всегда использует обычную сеть." : "Сайт увидит IP обычной сети.");
            if (route.Servers.Length == 0)
                return new RouteDecision(ExitRoute.Block, "Нет выбранных серверов. Проверьте подключение и закреплённую страну.");

            bool Capped(string id) => blocked != null && id != null && blocked.Contains(id);
            string pinned = g.Target == "pool" ? Settings.Pools.Find(p => p.Id == g.Reference)?.Country : null;
            bool Matches(string id) => pinned == null || countries == null ||
                countries.TryGetValue(id, out var actual) && actual == pinned;
            bool Live(string id) => latency == null || latency.TryGetValue(id, out int ms) && ms > 0 && Matches(id);
            var primary = route.Servers.Where(id => g.Failure != "backup" || id != g.Backup).ToArray();
            if (Capped(previous) || primary.Length > 0 && primary.All(Capped))
                return new RouteDecision(ExitRoute.Block, "Исчерпан лимит подключения. Резерв по отказу не применяется.");
            var permitted = primary.Where(id => !Capped(id) && !Expired(id, now)).ToArray();
            var available = permitted.Where(Live).OrderBy(id => latency == null ? 0 : latency[id]).ToArray();
            if (previous != null && primary.Contains(previous))
            {
                if (available.Contains(previous))
                    return new RouteDecision(previous, "Сохраняем работающий сервер.",
                        available.Where(k => k != previous).ToArray());
                if (g.Failure == "immediate")
                {
                    if (latency != null && permitted.Contains(previous) && !latency.ContainsKey(previous))
                        return new RouteDecision(ExitRoute.Block, "Повторно проверяем выбранный сервер.", pending: true);
                    return new RouteDecision(ExitRoute.Block, "При отказе выбранного сервера задана немедленная остановка.");
                }
            }
            if (available.Length > 0)
            {
                bool auto = permitted.Length > 1;
                string reason = !auto ? "Выбран разрешённый сервер." : latency == null ?
                    "Автовыбор после проверки доступности." : "Выбран доступный сервер с низкой задержкой.";
                return new RouteDecision(available[0], reason, available.Skip(1).ToArray());
            }
            if (latency != null && permitted.Any(id => !latency.ContainsKey(id)))
                return new RouteDecision(ExitRoute.Block, "Проверяем разрешённые серверы.", pending: true);
            if (pinned != null && permitted.Any(id => !Matches(id)))
                return new RouteDecision(ExitRoute.Block, "Закреплённая страна не подтверждена. Проверьте выход или измените закрепление.");
            if (g.Failure == "backup" && route.Servers.Contains(g.Backup) && !Capped(g.Backup) && !Expired(g.Backup, now))
            {
                if (Live(g.Backup))
                    return new RouteDecision(g.Backup, "Используется выбранный резерв. Основной выход недоступен.");
                if (!latency.ContainsKey(g.Backup))
                    return new RouteDecision(ExitRoute.Block, "Проверяем резервный сервер.", pending: true);
            }
            if (route.AllowDirect && g.Failure == "direct")
                return new RouteDecision(ExitRoute.Direct, "Вы разрешили прямой резерв. Сайт видит обычный IP.");
            return new RouteDecision(ExitRoute.Block, permitted.Length == 0 && primary.Any(id => Expired(id, now))
                ? "Срок доступа истёк. Обновите подписку." : "Нет доступных разрешённых серверов. Передача остановлена.");
        }

        /// <summary>
        /// Показать назначение профиля с источником и протоколом.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <returns>Пользовательская подпись конкретного выхода.</returns>
        public string Describe(string id)
        {
            if (id == ExitRoute.Direct)
                return "Напрямую";
            if (id == ExitRoute.Block || id == null)
                return "Остановлено";
            if (!records.TryGetValue(id, out var c))
                return "Профиль недоступен";
            var source = c.Source == null ? "Свой профиль" : sources[c.Source].Name;
            return (c.Server.IsProxy ? "Прокси" : "VPN") + " · " + c.Name + " · " + source;
        }

        /// <summary>
        /// Оценить расход на сам файл, исключив служебный трафик.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <returns>Оценка расхода без служебного трафика.</returns>
        public string Estimate(string id)
        {
            if (id == ExitRoute.Block)
                return "Передача остановлена.";
            return id != null && records.TryGetValue(id, out var c) && c.Server.IsProxy
                ? "Файл 1 ГБ займёт около 1 ГБ пакета прокси."
                : "Файл 1 ГБ · из пакета прокси 0 ГБ.";
        }
    }
}
