// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Одно условие после разворачивания сервисов с сохранением происхождения правила.
    /// </summary>
    internal sealed class RuleMatch
    {
        /// <summary>
        /// Группа, управляющая выходом этого соединения.
        /// </summary>
        public readonly RouteGroup Group;

        /// <summary>
        /// Совпавшее условие или отсутствие для общего назначения.
        /// </summary>
        public readonly RouteMember Member;

        /// <summary>
        /// Наборы, в которых встречается условие. Общий адрес не приписывается одному из сервисов.
        /// </summary>
        public readonly List<ServiceDefinition> Services = new List<ServiceDefinition>();

        /// <summary>
        /// Приоритет явного исключения приложения, ручного условия или записи каталога.
        /// </summary>
        public int Priority => Group.AlwaysDirect ? 3 : Services.Count == 0 ? 2 : 1;

        /// <summary>
        /// Зафиксировать условие до проверки доступности его выхода.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        /// <param name="member">Совпавшее условие.</param>
        /// <param name="service">Сервис, предоставивший условие.</param>
        public RuleMatch(RouteGroup group, RouteMember member = null, ServiceDefinition service = null)
        {
            Group = group;
            Member = member;
            if (service != null)
                Services.Add(service);
        }

        /// <summary>
        /// Объяснить наиболее точное совпадение словами пользователя.
        /// </summary>
        /// <returns>Причина срабатывания правила.</returns>
        public string Reason()
        {
            if (Group.AlwaysDirect)
                return "Для приложения включено «Всегда напрямую». Это исключение важнее сайта.";
            if (Member == null)
                return "Нет совпадений. Действует правило для остального трафика.";
            if (Services.Count != 0)
                return (Member.Kind == "full" ? "Точный хост " : "") + Member.Name + " входит в набор " + string.Join(" и ", Services.Select(service => service.Name)) + ".";
            if (Member.Kind == "full")
                return "Ручное правило только для " + Member.Name + ".";
            return Member.Kind == "domain" || Member.Kind == "tld" ? "Сработало ручное правило для " + Member.Name + " и поддоменов." :
                "Совпало приложение " + Member.Name + ". Для сайта нет более точного правила.";
        }
    }
}
