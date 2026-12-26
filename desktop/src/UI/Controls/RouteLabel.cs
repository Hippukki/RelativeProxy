// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Drawing;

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
        public Glyph Icon { get; }

        /// <summary>
        /// Цвет значка и предупреждения.
        /// </summary>
        public Color Accent { get; }

        /// <summary>
        /// Код страны для флага. У прямого выхода показывается глобус.
        /// </summary>
        public string Country { get; }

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
        public bool Warning => Icon == Glyph.Warn;

        /// <summary>
        /// Собрать две строки выхода с необязательными флагом и временем ответа.
        /// </summary>
        /// <param name="title">Заголовок.</param>
        /// <param name="detail">Пояснение под ним.</param>
        /// <param name="icon">Значок сервиса.</param>
        /// <param name="accent">Цвет значка.</param>
        /// <param name="country">Страна, которую можно показать флагом.</param>
        /// <param name="milliseconds">Подтверждённое время ответа.</param>
        public RouteLabel(string title, string detail, Glyph icon, Color accent, string country = null,
            int? milliseconds = null)
        {
            Title = title;
            Detail = detail;
            Icon = icon;
            Accent = accent;
            Country = country;
            Milliseconds = milliseconds;
        }

        /// <summary>
        /// Убрать флаг и прежнюю задержку при отказе или остановке.
        /// </summary>
        /// <param name="title">Состояние маршрута.</param>
        /// <param name="detail">Причина или следующее действие.</param>
        /// <param name="limited">Сработал лимит профиля.</param>
        /// <returns>Предупреждение для карточки.</returns>
        public static RouteLabel Problem(string title, string detail, bool limited = false) =>
            new RouteLabel(title, detail, Glyph.Warn, limited ? Theme.Rose : Theme.Amber);

        /// <summary>
        /// Сравнить отображаемые данные, чтобы не перерисовывать неизменившиеся строки по таймеру.
        /// </summary>
        /// <param name="other">Предыдущая подпись.</param>
        /// <returns>Совпадение всех видимых значений.</returns>
        public bool Matches(RouteLabel other) =>
            other != null && Title == other.Title && Detail == other.Detail && Icon == other.Icon &&
            Accent == other.Accent && Country == other.Country && Milliseconds == other.Milliseconds;
    }
}
