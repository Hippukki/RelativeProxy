// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Изолированная конфигурация окна без доступа к профилю Windows.
    /// </summary>
    internal static class UserSettings
    {
        /// <summary>
        /// Текущий пример для окна, выбираемый перед созданием формы.
        /// </summary>
        public static ClientSettings Sample { get; set; }

        /// <summary>
        /// При работе с тестовыми данными диспетчер учётных данных не используется.
        /// </summary>
        public static bool CleanupFailed => false;

        /// <summary>
        /// Выдать тестовый ключ установки без обращения к профилю Windows.
        /// </summary>
        /// <returns>Новая копия одинаковых тестовых байтов для каждого запроса.</returns>
        internal static byte[] SubscriptionKey() => Enumerable.Repeat((byte)1, 32).ToArray();

        /// <summary>
        /// Получить независимый снимок примера.
        /// </summary>
        /// <returns>Данные тестовой конфигурации.</returns>
        public static ClientSettings Load() => Sample.Copy();

        /// <summary>
        /// Список тестовых ячеек.
        /// </summary>
        /// <returns>Примеры профилей для меню.</returns>
        public static ProfileSlot[] List() => Sample.Connections.Where(connection => connection.Manual)
            .Select(connection => new ProfileSlot(connection.Slot, connection.Name)).ToArray();

        /// <summary>
        /// Проверить ревизию и сохранить настройки только в памяти.
        /// </summary>
        /// <param name="data">Редактируемый снимок.</param>
        public static void Save(ClientSettings data)
        {
            data.Validate();
            if (data.Revision != Sample.Revision)
                throw new InvalidOperationException("Stale settings");
            data.Revision = ClientSettings.NewId();
            Sample = data.Copy();
        }

        /// <summary>
        /// Применить старую форму правил к тестовым данным.
        /// </summary>
        /// <param name="plan">Список старого формата.</param>
        public static void Save(TrafficPlan plan) => Sample.SetLegacyRules(plan);

        /// <summary>
        /// Сменить активный выбор без обращения к учётным данным Windows.
        /// </summary>
        /// <param name="slot">Ячейка примера.</param>
        public static void Select(ProfileSlot slot) =>
            Sample.ActiveId = Sample.Connections.Single(connection => connection.Slot == slot.Id).Id;
    }
}
