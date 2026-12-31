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
            var group = Groups[route.Id];
            if (group.Paused)
                return new RouteDecision(ExitRoute.Block, "Трафик заблокирован в настройках маршрута. Резерв не применяется.");
            if (route.DirectOnly)
                return new RouteDecision(ExitRoute.Direct, group.AlwaysDirect ?
                    "Приложение всегда использует обычную сеть." : "Сайт увидит IP обычной сети.");
            if (route.Servers.Length == 0)
                return new RouteDecision(ExitRoute.Block, "Нет выбранных серверов. Проверьте подключение и закреплённую страну.");

            bool Capped(string id) => id != null && blocked?.Contains(id) == true;
            bool Permitted(string id) => !Capped(id) && !Expired(id, now);
            string backup = group.Failure == "backup" ? group.Backup : null;
            var primary = route.Servers.Where(id => id != backup).ToArray();
            // Лимит основного выхода не разрешает обход через резерв. Запрет резервного
            // профиля остаётся в силе, но не мешает вернуться на проверенный основной.
            if (previous != backup && Capped(previous))
                return LimitReached(previous);
            if (primary.Length > 0 && primary.All(Capped))
                return LimitReached(primary[0]);

            string pinned = PoolFor(group)?.Country;
            bool Matches(string id) => pinned == null || countries == null ||
                countries.TryGetValue(id, out var actual) && actual == pinned;
            bool Live(string id) => latency == null || latency.TryGetValue(id, out int ms) && ms > 0 && Matches(id);
            var permitted = primary.Where(Permitted).ToArray();
            var available = permitted.Where(Live).OrderBy(id => latency == null ? 0 : latency[id]).ToArray();
            bool strict = group.Failure == "immediate" && previous != null && primary.Contains(previous);
            var choice = ChoosePrimary(previous, strict, permitted, available, latency);
            if (choice != null)
                return choice;

            if (pinned != null && permitted.Any(id => !Matches(id)))
                return new RouteDecision(ExitRoute.Block, "Закреплённая страна не подтверждена. Проверьте выход или измените закрепление.");
            if (Capped(backup) && route.Servers.Contains(backup))
                return LimitReached(backup);
            if (backup != null && route.Servers.Contains(backup) && Permitted(backup))
            {
                if (Live(backup))
                    return new RouteDecision(backup, "Используется выбранный резерв. Основной выход недоступен.");
                if (latency != null && !latency.ContainsKey(backup))
                    return new RouteDecision(ExitRoute.Block, "Проверяем резервный сервер.", pending: true);
            }
            if (route.AllowDirect && group.Failure == "direct")
                return new RouteDecision(ExitRoute.Direct, "Вы разрешили прямой резерв. Сайт видит обычный IP.");
            if (permitted.Length == 0 && primary.Any(id => Expired(id, now)))
                return new RouteDecision(ExitRoute.Block, "Срок доступа истёк. Обновите подписку.");
            return new RouteDecision(ExitRoute.Block, "Нет доступных разрешённых серверов. Передача остановлена.");
        }

        /// <summary>
        /// Передать причину вместе с ключом пакета, чтобы интерфейс не искал его среди всех резервов.
        /// </summary>
        /// <param name="profile">Остановленный профиль.</param>
        /// <returns>Запрет передачи до восстановления доступа.</returns>
        static RouteDecision LimitReached(string profile) =>
            new RouteDecision(ExitRoute.Block, "Исчерпан лимит подключения. Резерв по отказу не применяется.",
                limitedProfile: profile);

        /// <summary>
        /// Сохранить работающий выход и дождаться первичных проб до перехода на резерв.
        /// </summary>
        /// <param name="previous">Последний работающий сервер этой группы.</param>
        /// <param name="strict">Остановить передачу при отказе ранее выбранного основного сервера.</param>
        /// <param name="permitted">Основные серверы с действующим доступом и оставшимся лимитом.</param>
        /// <param name="available">Подтверждённые выходы в порядке возрастания задержки.</param>
        /// <param name="latency">Измерения в миллисекундах или отсутствие при прогнозе.</param>
        /// <returns>Основное решение или отсутствие, когда можно рассмотреть резерв.</returns>
        static RouteDecision ChoosePrimary(string previous, bool strict, string[] permitted, string[] available,
            IReadOnlyDictionary<string, int> latency)
        {
            if (previous != null && available.Contains(previous))
                return new RouteDecision(previous, "Сохраняем работающий сервер.",
                    available.Where(id => id != previous).ToArray());
            if (strict)
            {
                if (latency != null && permitted.Contains(previous) && !latency.ContainsKey(previous))
                    return new RouteDecision(ExitRoute.Block, "Повторно проверяем выбранный сервер.", pending: true);
                return new RouteDecision(ExitRoute.Block, "При отказе выбранного сервера задана немедленная остановка.");
            }
            if (available.Length > 0)
            {
                string reason = "Выбран разрешённый сервер.";
                if (permitted.Length > 1)
                    reason = latency == null ? "Автовыбор после проверки доступности." : "Выбран доступный сервер с низкой задержкой.";
                return new RouteDecision(available[0], reason, available.Skip(1).ToArray());
            }
            if (latency != null && permitted.Any(id => !latency.ContainsKey(id)))
                return new RouteDecision(ExitRoute.Block, "Проверяем разрешённые серверы.", pending: true);
            return null;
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
            if (!records.TryGetValue(id, out var connection))
                return "Профиль недоступен";
            var source = connection.Source == null ? "Свой профиль" : sources[connection.Source].Name;
            return (connection.Server.IsProxy ? "Прокси" : "VPN") + " · " + connection.Name + " · " + source;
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
            return id != null && records.TryGetValue(id, out var connection) && connection.Server.IsProxy
                ? "Файл 1 ГБ займёт около 1 ГБ пакета прокси."
                : "Файл 1 ГБ · из пакета прокси 0 ГБ.";
        }
    }
}
