// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Подтверждённое решение из сетевого процесса. Идентификаторы не содержат разделителя канала.
    /// </summary>
    internal static class RouteReport
    {
        /// <summary>
        /// Передать выход, пояснение и источник ограничения вместе с ревизией сеанса.
        /// </summary>
        /// <param name="group">Ключ группы.</param>
        /// <param name="revision">Ревизия настроек при запуске.</param>
        /// <param name="decision">Решение после ответа ядра.</param>
        /// <returns>Полезная нагрузка одного события ROUTE.</returns>
        public static string Encode(string group, string revision, RouteDecision decision) =>
            string.Join("|", group, decision.Selected, decision.Reason, decision.LimitedProfile ?? "",
                decision.AccountingUnavailable ? "1" : "0", revision);

        /// <summary>
        /// Отбросить чужую ревизию. Прежнее сообщение из трёх полей не содержало данных пакета.
        /// </summary>
        /// <param name="message">Событие из канала сеанса.</param>
        /// <param name="revision">Ожидаемая версия действующих правил.</param>
        /// <param name="group">Ключ назначения.</param>
        /// <param name="decision">Объяснение контроллера без повторного выбора выхода.</param>
        /// <returns>Получены все обязательные поля.</returns>
        public static bool TryRead(string message, string revision, out string group, out RouteDecision decision)
        {
            group = null;
            decision = null;
            var fields = message.Split('|');
            if (fields.Length != 3 && fields.Length != 6 || fields[0].Length == 0 || fields[1].Length == 0)
                return false;

            string limited = null;
            bool unavailable = false;
            if (fields.Length == 6)
            {
                if (fields[5] != revision || fields[4] != "0" && fields[4] != "1")
                    return false;
                limited = fields[3].Length == 0 ? null : fields[3];
                unavailable = fields[4] == "1";
                if (unavailable && limited == null || limited != null && fields[1] != ExitRoute.Block)
                    return false;
            }
            group = fields[0];
            decision = new RouteDecision(fields[1], fields[2], limitedProfile: limited, accountingUnavailable: unavailable);
            return true;
        }
    }
}
