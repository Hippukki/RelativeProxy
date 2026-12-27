// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Подпись выхода для обзора и редактора. После каждой проверки меняются только данные видимых строк.
    /// </summary>
    internal sealed class RouteLabel
    {
        /// <summary>
        /// Страна выхода, тип назначения либо состояние правила.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// Имя профиля или причина остановки.
        /// </summary>
        public string Detail { get; }

        /// <summary>
        /// Символ сервиса или типа выхода.
        /// </summary>
        public string Icon { get; }

        /// <summary>
        /// Цвет значка и предупреждения.
        /// </summary>
        public string Accent { get; }

        /// <summary>
        /// Код страны для флага. У прямого выхода показывается глобус.
        /// </summary>
        public string Country { get; }

        /// <summary>
        /// Различает прокси и VPN для двух выходов в одной стране независимо от цвета темы.
        /// </summary>
        public bool IsProxy { get; }

        /// <summary>
        /// Задержка последней успешной проверки в миллисекундах.
        /// </summary>
        public int? Milliseconds { get; }

        /// <summary>
        /// Значение в пользовательских единицах или прочерк до первой успешной проверки.
        /// </summary>
        public string Latency => Milliseconds.HasValue ? Milliseconds + " мс" : "—";

        /// <summary>
        /// Требуется ли выделить заголовок цветом предупреждения.
        /// </summary>
        public bool Warning => Icon == "TriangleAlert";

        /// <summary>
        /// Собрать две строки выхода с необязательными флагом и временем ответа.
        /// </summary>
        /// <param name="title">Заголовок.</param>
        /// <param name="detail">Пояснение под ним.</param>
        /// <param name="icon">Значок сервиса.</param>
        /// <param name="accent">Цвет значка.</param>
        /// <param name="country">Страна, которую можно показать флагом.</param>
        /// <param name="milliseconds">Подтверждённое время ответа.</param>
        /// <param name="proxy">Признак выбранного прокси.</param>
        public RouteLabel(string title, string detail, string icon, string accent, string country = null,
            int? milliseconds = null, bool proxy = false)
        {
            Title = title;
            Detail = detail;
            Icon = icon;
            Accent = accent;
            Country = country;
            Milliseconds = milliseconds;
            IsProxy = proxy;
        }

        /// <summary>
        /// Убрать флаг и прежнюю задержку при отказе или остановке.
        /// </summary>
        /// <param name="title">Состояние маршрута.</param>
        /// <param name="detail">Причина или следующее действие.</param>
        /// <param name="limited">Сработал лимит профиля.</param>
        /// <returns>Предупреждение для карточки.</returns>
        public static RouteLabel Problem(string title, string detail, bool limited = false) =>
            new RouteLabel(title, detail, "TriangleAlert", limited ? "Rose" : "Gold");

        /// <summary>
        /// Сравнить отображаемые данные, чтобы не перерисовывать неизменившиеся строки по таймеру.
        /// </summary>
        /// <param name="other">Предыдущая подпись.</param>
        /// <returns>Совпадение всех видимых значений.</returns>
        public bool Matches(RouteLabel other) =>
            other != null && Title == other.Title && Detail == other.Detail && Icon == other.Icon &&
            Accent == other.Accent && Country == other.Country && Milliseconds == other.Milliseconds && IsProxy == other.IsProxy;
    }
}
