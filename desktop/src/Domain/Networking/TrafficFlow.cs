// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Collections.Generic;

namespace RelativeProxy
{
    /// <summary>
    /// Обезличенные признаки действительного соединения и последние учтённые значения счётчиков.
    /// </summary>
    internal sealed class TrafficFlow
    {
        /// <summary>
        /// Группа селектора из фактической цепочки соединения, без попытки заново выбрать маршрут.
        /// </summary>
        public readonly string Group;

        /// <summary>
        /// Конечный профиль либо прямой выход.
        /// </summary>
        public readonly string Exit;

        /// <summary>
        /// Распознанное имя сайта для краткоживущей истории в памяти.
        /// </summary>
        public readonly string Domain;

        /// <summary>
        /// Имя исполняемого файла без пути.
        /// </summary>
        public readonly string Application;

        /// <summary>
        /// Признак внутренней проверки или служебного потока.
        /// </summary>
        public readonly bool Service;

        /// <summary>
        /// Последний объём отправленных данных в байтах.
        /// </summary>
        public long Up { get; set; }

        /// <summary>
        /// Последний объём полученных данных в байтах.
        /// </summary>
        public long Down { get; set; }

        /// <summary>
        /// Определить маршрут только из сведений ядра, ограничив набор полей для интерфейса.
        /// </summary>
        /// <param name="chain">Цепочка селекторов.</param>
        /// <param name="target">Выбранный выход.</param>
        /// <param name="inbound">Источник подключения.</param>
        /// <param name="domain">Распознанное имя сайта.</param>
        /// <param name="destination">Назначение с портом.</param>
        /// <param name="path">Путь к программе, если определён.</param>
        public TrafficFlow(IEnumerable<string> chain, string target, string inbound, string domain, string destination, string path)
        {
            var via = chain.FirstOrDefault(tag => tag.StartsWith(ExitRoute.RoutePrefix, StringComparison.Ordinal));
            Group = via?.Substring(ExitRoute.RoutePrefix.Length);
            Exit = target.StartsWith(ExitRoute.OutboundPrefix, StringComparison.Ordinal)
                ? target.Substring(ExitRoute.OutboundPrefix.Length)
                :
                target == ExitRoute.Direct ? ExitRoute.Direct : null;
            Service = inbound != "tun-in";
            if (Service)
                return;
            var raw = domain;
            if (string.IsNullOrEmpty(raw) && destination.LastIndexOf(':') > 0)
                raw = destination.Substring(0, destination.LastIndexOf(':'));
            if (!string.IsNullOrEmpty(raw) && raw.Length <= 253 && !raw.Contains("/") && !raw.Contains(":"))
                try { Domain = RouteEntry.Domain(raw); }
                catch (DisplayError) { }
            if (!string.IsNullOrEmpty(path))
                try { Application = RouteEntry.AppName(path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1)); }
                catch (DisplayError) { }
        }
    }
}
