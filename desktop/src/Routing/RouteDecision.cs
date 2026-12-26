// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Результат выбора после определения группы. Недоступность не запускает повторный поиск правила.
    /// </summary>
    internal sealed class RouteDecision
    {
        /// <summary>
        /// Профиль, прямой выход или явная остановка.
        /// </summary>
        public readonly string Selected;

        /// <summary>
        /// Объяснение текущего выбора или остановки.
        /// </summary>
        public readonly string Reason;

        /// <summary>
        /// Разрешённые альтернативы после исключения истёкших и заблокированных подключений.
        /// </summary>
        public readonly string[] Alternatives;

        /// <summary>
        /// Ожидание первой проверки разрешённого сервера до выбора резерва.
        /// </summary>
        public readonly bool Pending;

        /// <summary>
        /// Профиль, из-за которого остановлена передача. Другая недоступная альтернатива сюда не попадает.
        /// </summary>
        public readonly string LimitedProfile;

        /// <summary>
        /// Передача запрещена из-за ошибки учёта. Нельзя считать пакет израсходованным.
        /// </summary>
        public readonly bool AccountingUnavailable;

        /// <summary>
        /// Различить потерю учёта и исчерпание конкретного пакета в том же цикле контроллера.
        /// </summary>
        /// <param name="unavailable">Профили, для которых архив недоступен.</param>
        /// <returns>Решение с уточнённой причиной без изменения выхода.</returns>
        public RouteDecision WithAccounting(System.Collections.Generic.ISet<string> unavailable)
        {
            if (LimitedProfile == null || !unavailable.Contains(LimitedProfile))
                return this;
            return new RouteDecision(ExitRoute.Block,
                "Учёт недоступен. Проверьте свободное место и доступ к архиву, затем переподключитесь.",
                limitedProfile: LimitedProfile, accountingUnavailable: true);
        }

        /// <summary>
        /// Сохранить результат выбора для ядра и интерфейса.
        /// </summary>
        /// <param name="selected">Проверенный идентификатор назначения.</param>
        /// <param name="reason">Объяснение выбора для пользователя.</param>
        /// <param name="alternatives">Остальные доступные профили.</param>
        /// <param name="pending">Признак ожидания результата проверки.</param>
        /// <param name="limitedProfile">Ключ профиля с обязательной остановкой.</param>
        /// <param name="accountingUnavailable">Остановка из-за ошибки учёта.</param>
        public RouteDecision(string selected, string reason, string[] alternatives = null, bool pending = false,
            string limitedProfile = null, bool accountingUnavailable = false)
        {
            Selected = selected;
            Reason = reason;
            Alternatives = alternatives ?? System.Array.Empty<string>();
            Pending = pending;
            LimitedProfile = limitedProfile;
            AccountingUnavailable = accountingUnavailable;
        }
    }
}
