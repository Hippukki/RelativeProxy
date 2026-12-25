// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Проверяемый набор адресов и приложений одного сервиса.
    /// </summary>
    [DataContract]
    internal sealed class ServiceDefinition
    {
        /// <summary>
        /// Постоянный ключ для ссылок из пользовательских групп.
        /// </summary>
        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; private set; }

        /// <summary>
        /// Название сервиса в каталоге и проверке маршрута.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; private set; }

        /// <summary>
        /// Домены с поддоменами, без адресов отдельных страниц.
        /// </summary>
        [DataMember(Name = "domains", IsRequired = true)]
        public string[] Domains { get; private set; }

        /// <summary>
        /// Имена исполняемых файлов Windows.
        /// </summary>
        [DataMember(Name = "windows", IsRequired = true)]
        public string[] Windows { get; private set; }

        /// <summary>
        /// Идентификаторы пакетов Android.
        /// </summary>
        [DataMember(Name = "android", IsRequired = true)]
        public string[] Android { get; private set; }

        /// <summary>
        /// Видимые пользователю ограничения покрытия.
        /// </summary>
        [DataMember(Name = "coverage", IsRequired = true)]
        public string Coverage { get; private set; }

        /// <summary>
        /// Все условия с проверкой допустимых имён для обеих платформ.
        /// </summary>
        public IEnumerable<RouteMember> Members => Domains.Select(domain => new RouteMember("domain", domain))
            .Concat(Windows.Select(executable => new RouteMember("windows", executable)))
            .Concat(Android.Select(packageName => new RouteMember("android", packageName)));

        /// <summary>
        /// Проверить набор до показа или применения обновления.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Id);
            ClientSettings.CheckLabel(Name, 64);
            ClientSettings.CheckLabel(Coverage, 512);
            ClientSettings.Require(Domains != null && Windows != null && Android != null);
            int total = Domains.Length + Windows.Length + Android.Length;
            ClientSettings.Require(total > 0 && total <= 512 && Members.Select(member => member.Key).Distinct().Count() == total);
        }

        /// <summary>
        /// Показать назначение, список сайтов и известные ограничения.
        /// </summary>
        /// <returns>Текст для проверки покрытия до выбора сервиса.</returns>
        public string Description() => Name + " · Полное покрытие не подтверждено\n" + Coverage +
            "\nСайты и поддомены · " + string.Join(", ", Domains) +
            "\nWindows · " + (Windows.Length > 0 ? string.Join(", ", Windows) : "Нет приложений") +
            "\nAndroid · " + (Android.Length > 0 ? string.Join(", ", Android) : "Нет приложений");
    }
}
