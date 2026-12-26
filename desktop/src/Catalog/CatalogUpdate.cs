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
        /// Выпуск, по которому пользователь открыл сравнение.
        /// </summary>
        readonly CatalogDirectory directory;

        /// <summary>
        /// До выбора храним смещения, чтобы не удерживать в памяти адреса всех возможных замен.
        /// </summary>
        readonly Dictionary<string, V2FlySet> changes = new Dictionary<string, V2FlySet>();

        /// <summary>
        /// Ограничения покрытия и причины сохранения прежнего состава.
        /// </summary>
        public readonly List<string> Notes = new List<string>();

        /// <summary>
        /// Есть изменения в полностью поддерживаемых наборах.
        /// </summary>
        public bool HasComplete => changes.Values.Any(entry => entry.Unsupported == 0);

        /// <summary>
        /// Адреса изменились в наборе с неполным покрытием.
        /// </summary>
        public bool HasPartial => changes.Values.Any(entry => entry.Unsupported != 0);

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
        /// <param name="directory">Индекс зафиксированного выпуска.</param>
        public CatalogUpdate(string original, ServiceCatalog saved, CatalogDirectory directory)
        {
            this.original = original;
            this.saved = saved;
            this.directory = directory;
        }

        /// <summary>
        /// Регистрирует изменение поддерживаемых адресов.
        /// </summary>
        /// <param name="service">Предлагаемый набор.</param>
        /// <param name="entry">Набор в рассматриваемом выпуске.</param>
        public void Add(ServiceDefinition service, V2FlySet entry)
        {
            changes.Add(service.Id, entry);
            if (entry.Unsupported != 0)
                Notes.Add(service.Name + " · частичное покрытие. Условий вне правил — " + entry.Unsupported +
                    ". Можно сравнить доступные адреса или сохранить прежний набор.");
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
            // В лимит входят и прежние условия наборов, которые решили не обновлять.
            var selected = new List<ServiceDefinition>(saved.Services.Length);
            int count = 0;
            foreach (var old in saved.Services)
            {
                var service = old;
                if (changes.TryGetValue(old.Id, out var entry) && (includePartial || entry.Unsupported == 0))
                    service = directory.Expand(old.Id, entry);

                count += service.Count;
                ServiceCatalog.CheckSize(saved.Services.Length, count);
                selected.Add(service);
            }
            return saved.Pack(selected);
        }
    }
}
