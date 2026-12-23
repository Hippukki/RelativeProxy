// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Общие правила записи DNS-имён сайтов и прокси.
    /// </summary>
    internal static class DnsName
    {
        /// <summary>
        /// Преобразовать имя в ASCII и проверить каждую метку.
        /// </summary>
        /// <param name="value">Имя узла без протокола и порта.</param>
        /// <returns>Имя в нижнем регистре или <see langword="null"/> при ошибке формата.</returns>
        public static string Normalize(string value)
        {
            string ascii;
            try
            {
                ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(value).ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                return null;
            }

            return ascii.Length <= 253 && ascii.Split('.').All(ValidLabel) ? ascii : null;
        }

        /// <summary>
        /// Проверить длину, границы и символы метки DNS.
        /// </summary>
        /// <param name="label">Часть имени между точками после преобразования в ASCII.</param>
        /// <returns>Истина для допустимой метки без дефисов на границах.</returns>
        static bool ValidLabel(string label)
        {
            if (label.Length == 0 || label.Length > 63 || label[0] == '-' || label[label.Length - 1] == '-')
                return false;
            return label.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');
        }
    }
}
