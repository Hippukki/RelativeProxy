// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Результат сравнения с выпуском. Частичные наборы включаются в черновик только по отдельному выбору.
    /// </summary>
    internal sealed class CatalogUpdate
    {
        /// <summary>
        /// Исходный снимок сохраняется побайтно при отсутствии принятых изменений.
        /// </summary>
        readonly string original;

        /// <summary>
        /// Проверенные локальные наборы и их версия.
        /// </summary>
        readonly ServiceCatalog saved;

        /// <summary>
        /// Замены, доступные без пропуска условий.
        /// </summary>
        readonly Dictionary<string, ServiceDefinition> complete = new Dictionary<string, ServiceDefinition>();

        /// <summary>
        /// Замены с неподдерживаемыми выражениями или локальными именами.
        /// </summary>
        readonly Dictionary<string, ServiceDefinition> partial = new Dictionary<string, ServiceDefinition>();

        /// <summary>
        /// Ограничения покрытия и причины сохранения прежнего состава.
        /// </summary>
        public readonly List<string> Notes = new List<string>();

        /// <summary>
        /// Есть изменения в полностью поддерживаемых наборах.
        /// </summary>
        public bool HasComplete => complete.Count != 0;

        /// <summary>
        /// Адреса изменились в наборе с неполным покрытием.
        /// </summary>
        public bool HasPartial => partial.Count != 0;

        /// <summary>
        /// Уведомление зависит от доступной разницы, а не от факта загрузки файла.
        /// </summary>
        public string Notice => HasPartial ? "Изменились адреса наборов с частичным покрытием." :
            HasComplete ? "Доступны изменения наборов." : null;

        /// <summary>
        /// Фиксирует версию для сравнения.
        /// </summary>
        /// <param name="original">JSON настроек до обновления.</param>
        /// <param name="saved">Его проверенный состав.</param>
        public CatalogUpdate(string original, ServiceCatalog saved)
        {
            this.original = original;
            this.saved = saved;
        }

        /// <summary>
        /// Регистрирует изменение поддерживаемых адресов.
        /// </summary>
        /// <param name="service">Предлагаемый набор.</param>
        /// <param name="skipped">Число неподдерживаемых условий.</param>
        public void Add(ServiceDefinition service, int skipped)
        {
            if (skipped == 0)
                complete.Add(service.Id, service);
            else
            {
                partial.Add(service.Id, service);
                Notes.Add(service.Name + " · частичное покрытие. Условий вне правил — " + skipped +
                    ". Можно сравнить доступные адреса или сохранить прежний набор.");
            }
        }

        /// <summary>
        /// Готовит согласованный черновик без записи и переключения сеанса.
        /// </summary>
        /// <param name="includePartial">Выбор просмотра неполных наборов.</param>
        /// <returns>Снимок для проверки конфликтов и подтверждения.</returns>
        public string Build(bool includePartial = false)
        {
            if (!HasComplete && !(includePartial && HasPartial))
                return original;
            ServiceDefinition Select(ServiceDefinition old)
            {
                if (complete.TryGetValue(old.Id, out var updated))
                    return updated;
                return includePartial && partial.TryGetValue(old.Id, out updated) ? updated : old;
            }
            return saved.Pack(saved.Services.Select(Select));
        }
    }
}
