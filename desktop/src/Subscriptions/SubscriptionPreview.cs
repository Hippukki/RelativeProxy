// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Результат проверки до любых изменений профилей. Показатели провайдера хранятся отдельно от локального расхода.
    /// </summary>
    internal sealed class SubscriptionPreview
    {
        /// <summary>
        /// Поставщик запросил привязку устройства вместо списка серверов.
        /// </summary>
        public bool RequiresDeviceId { get; }

        /// <summary>
        /// Отделить запрос привязки от пустого списка, в том числе при фоновом обновлении.
        /// </summary>
        /// <param name="requiresDeviceId">Для получения списка нужно согласие пользователя.</param>
        public SubscriptionPreview(bool requiresDeviceId = false)
        {
            RequiresDeviceId = requiresDeviceId;
        }

        /// <summary>
        /// Записи в исходном порядке, в том числе причины пропуска.
        /// </summary>
        public readonly List<ImportItem> Items = new List<ImportItem>();

        /// <summary>
        /// Число поддерживаемых записей, которые можно добавить.
        /// </summary>
        public int Available => Items.Count(item => item.Server != null);

        /// <summary>
        /// Срок действия в секундах Unix.
        /// </summary>
        public long? Expires { get; private set; }

        /// <summary>
        /// Объём отправленных данных в байтах по сведениям провайдера.
        /// </summary>
        public long? Upload { get; private set; }

        /// <summary>
        /// Объём полученных данных в байтах по сведениям провайдера.
        /// </summary>
        public long? Download { get; private set; }

        /// <summary>
        /// Лимит провайдера в байтах, когда он указан.
        /// </summary>
        public long? Total { get; private set; }

        /// <summary>
        /// Прочитать только показатели пакета. Команды, маршруты и URL из заголовков игнорируются.
        /// </summary>
        /// <param name="header">Значение subscription-userinfo.</param>
        public void ReadUsage(string header)
        {
            if (string.IsNullOrWhiteSpace(header) || header.Length > 1024)
                return;
            foreach (var part in header.Split(';'))
            {
                var fields = part.Trim().Split('=');
                if (fields.Length != 2 || !long.TryParse(fields[1].Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var value))
                    continue;
                switch (fields[0].Trim().ToLowerInvariant())
                {
                    case "upload":
                        Upload = value;
                        break;
                    case "download":
                        Download = value;
                        break;
                    case "total":
                        Total = value > 0 ? (long?)value : null;
                        break;
                    case "expire":
                        Expires = value > 0 && value <= 253402300799L ? (long?)value : null;
                        break;
                }
            }
        }

        /// <summary>
        /// Защитить интерфейс от частичного чтения слишком большого списка.
        /// </summary>
        /// <param name="item">Одна проверенная запись.</param>
        public void Add(ImportItem item)
        {
            if (Items.Count >= ClientSettings.MaxConnections)
                throw new DisplayError("Слишком много серверов в подписке. Попросите у поставщика сокращённый список.");
            Items.Add(item);
        }

        /// <summary>
        /// Получить причину невозможности применить ответ.
        /// </summary>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Пояснение или отсутствие ошибки.</returns>
        public string Error(long now)
        {
            if (RequiresDeviceId)
                return "Провайдер требует привязку устройства. Проверьте подписку вручную.";
            if (Expires <= now)
                return "Срок действия подписки истёк. Проверьте доступ у поставщика.";
            if (Items.Count == 0)
                return "Пустой ответ. Повторите проверку позже.";
            if (Available == 0)
                return "Нет совместимых серверов. Уточните формат подписки у поставщика.";
            return null;
        }
    }
}
