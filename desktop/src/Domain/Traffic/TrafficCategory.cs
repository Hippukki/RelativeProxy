// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Неизменные признаки одного соединения. Значения счётчиков принадлежат отдельным дневным строкам.
    /// </summary>
    internal sealed class TrafficCategory
    {
        /// <summary>
        /// Индекс строки без полного домена и пути приложения.
        /// </summary>
        public readonly string Key;

        /// <summary>
        /// Признаки отправителя, назначения и сервиса, вычисленные при первой передаче.
        /// </summary>
        readonly TrafficRow prototype;

        /// <summary>
        /// Связать фактическое соединение с назначением в неизменяемом плане.
        /// </summary>
        /// <param name="plan">План текущего сеанса.</param>
        /// <param name="flow">Соединение с известным фактическим выходом.</param>
        public TrafficCategory(SessionPlan plan, TrafficFlow flow)
        {
            prototype = TrafficRow.Classify(plan, flow);
            Key = prototype.Key;
        }

        /// <summary>
        /// Начать очередную порцию учёта с нулевыми счётчиками.
        /// </summary>
        /// <returns>Отдельная строка для нового дня или следующей выгрузки.</returns>
        public TrafficRow StartRow() => prototype.Copy();
    }
}
