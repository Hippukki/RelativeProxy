// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using RelativeProxy.EngineApi;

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
        /// <param name="entry">Параметры, предоставленные ядром.</param>
        public TrafficFlow(Connection entry)
        {
            var via = entry.ChainList.FirstOrDefault(tag => tag.StartsWith(ExitRoute.RoutePrefix, StringComparison.Ordinal));
            Group = via?.Substring(ExitRoute.RoutePrefix.Length);
            var target = entry.Outbound;
            Exit = target.StartsWith(ExitRoute.OutboundPrefix, StringComparison.Ordinal)
                ? target.Substring(ExitRoute.OutboundPrefix.Length)
                :
                target == ExitRoute.Direct ? ExitRoute.Direct : null;
            Service = entry.Inbound != "tun-in";
            if (Service)
                return;
            var raw = entry.Domain;
            if (string.IsNullOrEmpty(raw) && entry.Destination.LastIndexOf(':') > 0)
                raw = entry.Destination.Substring(0, entry.Destination.LastIndexOf(':'));
            if (!string.IsNullOrEmpty(raw) && raw.Length <= 253 && !raw.Contains("/") && !raw.Contains(":"))
                try { Domain = RouteEntry.Domain(raw); }
                catch (DisplayError) { }
            var path = entry.ProcessInfo?.ProcessPath;
            if (!string.IsNullOrEmpty(path))
                try { Application = RouteEntry.AppName(path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1)); }
                catch (DisplayError) { }
        }
    }
}
