// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Правило выбора маршрута для приложения или домена.
    /// </summary>
    internal sealed class RouteEntry
    {
        /// <summary>
        /// Признак правила для программы.
        /// </summary>
        public readonly bool App;

        /// <summary>
        /// Признак подключения через прокси.
        /// </summary>
        public readonly bool Proxy;

        /// <summary>
        /// Нормализованное имя программы или домена.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// Ключ уникальности с учётом типа правила.
        /// </summary>
        public readonly string Key;

        /// <summary>
        /// Число меток домена или ноль для приложения.
        /// </summary>
        public readonly int Depth;

        /// <summary>
        /// Создать правило из пользовательского ввода.
        /// </summary>
        /// <param name="app">Признак программы вместо сайта.</param>
        /// <param name="proxy">Признак подключения через прокси.</param>
        /// <param name="text">Имя программы, домен или ссылка.</param>
        public RouteEntry(bool app, bool proxy, string text)
        {
            App = app;
            Proxy = proxy;
            Name = app ? AppName(text) : Domain(text);
            Key = (app ? "app/" : "web/") + Name;
            Depth = app ? 0 : Name.Count(c => c == '.') + 1;
        }

        /// <summary>
        /// Проверить совпадение с доменом или его поддоменом.
        /// </summary>
        /// <param name="domain">Домен назначения.</param>
        /// <returns>Истина при совпадении по границе доменной метки.</returns>
        public bool MatchesDomain(string domain) =>
            !App && (Name.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                domain?.EndsWith("." + Name, StringComparison.OrdinalIgnoreCase) == true);

        /// <summary>
        /// Инвертировать маршрут правила.
        /// </summary>
        /// <returns>Новое правило для того же объекта.</returns>
        public RouteEntry Move()
        {
            return new RouteEntry(App, !Proxy, Name);
        }

        /// <summary>
        /// Проверить имя исполняемого файла.
        /// </summary>
        /// <param name="value">Введённое имя без пути.</param>
        /// <returns>Имя файла в нижнем регистре.</returns>
        /// <exception cref="DisplayError">Имя недопустимо или зарезервировано клиентом.</exception>
        public static string AppName(string value)
        {
            string s = (value ?? "").Trim().ToLowerInvariant();
            if (s.Length < 5 || s.Length > 255 || !s.EndsWith(".exe", StringComparison.Ordinal) ||
               s.StartsWith(".") || s.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0 ||
               s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw new DisplayError("Выберите программу или введите имя файла, например chrome.exe.");
            if (s == "relativeproxy.exe" || s == "sing-box.exe" || s == "relativeproxy.regionhost.exe")
                throw new DisplayError("Сетевые процессы клиента зарезервированы для работы туннеля.");
            return s;
        }

        /// <summary>
        /// Нормализовать домен сайта и проверить его метки.
        /// </summary>
        /// <param name="value">Домен, маска поддоменов или ссылка.</param>
        /// <returns>Домен в ASCII без конечной точки.</returns>
        /// <exception cref="DisplayError">Ввод не задаёт допустимый домен сайта.</exception>
        public static string Domain(string value)
        {
            var name = DnsName.Normalize(ExtractDomain(value));
            if (name == null || name.EndsWith(".localhost", StringComparison.Ordinal))
                throw BadDomain();

            int lastDot = name.LastIndexOf('.');
            if (lastDot < 0 || name.Substring(lastDot + 1).All(char.IsDigit) || IPAddress.TryParse(name, out _))
                throw BadDomain();
            return name;
        }

        /// <summary>
        /// Извлечь имя сайта из ссылки или маски.
        /// </summary>
        /// <param name="value">Текст из поля сайта.</param>
        /// <returns>Имя до преобразования в ASCII.</returns>
        static string ExtractDomain(string value)
        {
            var s = (value ?? "").Trim();
            if (s.Length > 2048 || s.Any(char.IsControl))
                throw BadDomain();
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(s, UriKind.Absolute, out var url) || url.UserInfo.Length != 0 || url.HostNameType != UriHostNameType.Dns)
                    throw BadDomain();
                s = url.Host;
            }
            if (s.StartsWith("*.", StringComparison.Ordinal))
                s = s.Substring(2);
            if (s.EndsWith(".", StringComparison.Ordinal))
                s = s.Substring(0, s.Length - 1);
            if (s.Length == 0 || s.Length > 253 || s.Any(c => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw BadDomain();
            return s;
        }

        /// <summary>
        /// Подготовить подсказку о формате домена.
        /// </summary>
        /// <returns>Ошибка ввода правила.</returns>
        static DisplayError BadDomain()
        {
            return new DisplayError("Введите домен или ссылку, например example.org. IP-адреса и маски внутри имени не поддерживаются.");
        }

        /// <summary>
        /// Сформировать шаблон точного имени файла для RE2.
        /// </summary>
        /// <param name="name">Нормализованное имя программы.</param>
        /// <returns>Шаблон с экранированными специальными символами.</returns>
        public static string ProcessPattern(string name)
        {
            var b = new StringBuilder(@"(?i)(?:^|[\\/])");
            foreach (char c in name)
            {
                if (@"\.+*?()|[]{}^$".IndexOf(c) >= 0)
                    b.Append('\\');
                b.Append(c);
            }
            return b.Append('$').ToString();
        }
    }
}
