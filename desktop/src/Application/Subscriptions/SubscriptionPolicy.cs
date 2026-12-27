// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Net;

namespace RelativeProxy
{
    /// <summary>
    /// Общие проверки ручного и фонового обновления подписок.
    /// </summary>
    internal static class SubscriptionPolicy
    {
        /// <summary>
        /// Проверить ссылку до обращения к сети, исключить локальные схемы и фрагмент браузера.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <returns>Нормализованный адрес без клиентского фрагмента.</returns>
        public static Uri Address(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8192 || value.Any(char.IsControl) ||
                !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var address) || address.Scheme != "https" ||
                address.IsLoopback || address.UserInfo.Length != 0 || address.Host.Length == 0 || address.Port < 1 ||
                IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && !Profile.Allowed(ip))
                throw new DisplayError("Вставьте выданную провайдером ссылку HTTPS без логина в адресе.");
            return new UriBuilder(address) { Fragment = "" }.Uri;
        }

        /// <summary>
        /// Не повторять автоматический запрос чаще раза в сутки после успеха и раза в час после ошибки.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Истина, когда разрешено и требуется автоматическое обновление.</returns>
        public static bool Due(SubscriptionRecord source, long now) => source.Auto && source.Url != null &&
            now - source.LastAttempt >= (source.LastAttempt > source.LastSuccess ? 3600 : 86400);
    }
}
