// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Результат разрешения ссылок в маршруте перед сборкой конфигурации ядра.
    /// </summary>
    internal sealed class ExitRoute
    {
        /// <summary>
        /// Идентификатор маршрута остальных соединений.
        /// </summary>
        public const string Default = "default";

        /// <summary>
        /// Метка прямого выхода.
        /// </summary>
        public const string Direct = "direct";

        /// <summary>
        /// Метка остановки соединений.
        /// </summary>
        public const string Block = "stopped";

        /// <summary>
        /// Постоянный идентификатор маршрута.
        /// </summary>
        public readonly string Id;

        /// <summary>
        /// Ключи разрешённых профилей с учётом явного резерва.
        /// </summary>
        public readonly string[] Servers;

        /// <summary>
        /// Признак разрешённого прямого выхода для этого маршрута.
        /// </summary>
        public readonly bool AllowDirect;

        /// <summary>
        /// Признак исключения приложения с приоритетом выше доменов.
        /// </summary>
        public readonly bool AlwaysDirect;

        /// <summary>
        /// Сохранить выбор прокси для неизвестной программы в маршрутах прежнего формата.
        /// </summary>
        public readonly bool LegacyFallback;

        /// <summary>
        /// Нормализованные домены вместе с поддоменами.
        /// </summary>
        public readonly string[] Domains;

        /// <summary>
        /// Имена исполняемых файлов без пути.
        /// </summary>
        public readonly string[] Applications;

        /// <summary>
        /// Метка селектора маршрута в сетевом ядре.
        /// </summary>
        public string Tag => "via-" + Id;

        /// <summary>
        /// Признак маршрута, которому доступен только прямой выход.
        /// </summary>
        public bool DirectOnly => AllowDirect && Servers.Length == 0;

        /// <summary>
        /// Ограничить метки внутренними идентификаторами, исключая имена и адреса профилей.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <returns>Допустимая метка без преобразований.</returns>
        public static string Token(string id)
        {
            if (!Regex.IsMatch(id ?? "", @"\A[a-z0-9_-]{1,64}\z"))
                throw new InvalidDataException("Route id");
            return id;
        }

        /// <summary>
        /// Сохранить разрешённые выходы и нормализованные условия одного маршрута.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <param name="servers">Ключи серверов, доступных для группы.</param>
        /// <param name="allowDirect">Признак разрешённого прямого выхода для этого маршрута.</param>
        /// <param name="domains">Нормализованные домены вместе с поддоменами.</param>
        /// <param name="applications">Имена исполняемых файлов без пути.</param>
        /// <param name="alwaysDirect">Признак исключения приложения с приоритетом выше доменов.</param>
        /// <param name="legacyFallback">Применять старое правило неизвестного процесса.</param>
        public ExitRoute(string id, IEnumerable<string> servers, bool allowDirect = false,
            IEnumerable<string> domains = null, IEnumerable<string> applications = null, bool alwaysDirect = false,
            bool legacyFallback = false)
        {
            Id = Token(id);
            Servers = servers.Select(Token).Distinct().ToArray();
            AllowDirect = allowDirect;
            AlwaysDirect = alwaysDirect;
            LegacyFallback = legacyFallback;
            Domains = (domains ?? Array.Empty<string>()).Select(RouteEntry.Domain).Distinct().ToArray();
            Applications = (applications ?? Array.Empty<string>()).Select(RouteEntry.AppName).Distinct().ToArray();
            if ((alwaysDirect && (!DirectOnly || Domains.Length != 0)) ||
                (Id == Default && (Applications.Length != 0 || Domains.Length != 0 || alwaysDirect)))
                throw new InvalidDataException("Route");
        }
    }
}
