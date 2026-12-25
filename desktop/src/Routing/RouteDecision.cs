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
        /// Сохранить результат выбора для ядра и интерфейса.
        /// </summary>
        /// <param name="selected">Проверенный идентификатор назначения.</param>
        /// <param name="reason">Объяснение выбора для пользователя.</param>
        /// <param name="alternatives">Остальные доступные профили.</param>
        /// <param name="pending">Признак ожидания результата проверки.</param>
        public RouteDecision(string selected, string reason, string[] alternatives = null, bool pending = false)
        {
            Selected = selected;
            Reason = reason;
            Alternatives = alternatives ?? System.Array.Empty<string>();
            Pending = pending;
        }
    }
}
