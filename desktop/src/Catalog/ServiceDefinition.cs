// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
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
        /// Пример для проверки маршрута без одноуровневых суффиксов.
        /// </summary>
        public string Sample => Domains.Concat(Full).FirstOrDefault(name => name.Contains("."));

        /// <summary>
        /// Имена без наследования поддоменами.
        /// </summary>
        [DataMember(Name = "full", EmitDefaultValue = false)]
        public string[] Full { get; private set; }

        /// <summary>
        /// Тег выпуска, из которого пользователь выбрал этот состав.
        /// </summary>
        [DataMember(Name = "release", EmitDefaultValue = false)]
        public string Release { get; private set; }

        /// <summary>
        /// Исходное имя V2Fly. Локальные наборы остаются независимыми.
        /// </summary>
        [DataMember(Name = "source", EmitDefaultValue = false)]
        public string Source { get; private set; }

        /// <summary>
        /// Закрепляет раскрытые условия выбранного сервиса.
        /// </summary>
        /// <param name="id">Стабильный ключ.</param>
        /// <param name="name">Отображаемое название.</param>
        /// <param name="coverage">Ограничения покрытия.</param>
        /// <param name="windows">Программы Windows.</param>
        /// <param name="android">Пакеты Android.</param>
        /// <param name="release">Выпуск источника.</param>
        /// <param name="set">Выбранный диапазон.</param>
        public ServiceDefinition(string id, string name, string coverage, string[] windows, string[] android,
            V2FlyRelease release, V2FlySet set)
        {
            Id = id;
            Name = name;
            Coverage = coverage;
            Windows = windows;
            Android = android;
            Source = set.Name;
            Release = release.Tag;
            var conditions = release.Rules(set).ToLookup(rule => rule.StartsWith("full:", StringComparison.Ordinal));
            Domains = conditions[false].Select(rule => rule.Substring(7)).ToArray();
            Full = conditions[true].Select(rule => rule.Substring(5)).ToArray();
            Validate();
        }

        /// <summary>
        /// Все условия с проверкой допустимых имён для обеих платформ.
        /// </summary>
        public IEnumerable<RouteMember> Members => Domains.Select(domain =>
            new RouteMember(domain.Contains(".") ? "domain" : "tld", domain))
            .Concat(Full.Select(host => new RouteMember("full", host)))
            .Concat(Windows.Select(executable => new RouteMember("windows", executable)))
            .Concat(Android.Select(packageName => new RouteMember("android", packageName)));

        /// <summary>
        /// Число условий без повторного построения объектов правил.
        /// </summary>
        public int Count => Domains.Length + Full.Length + Android.Length + Windows.Length;

        /// <summary>
        /// Проверить набор до показа или применения обновления.
        /// </summary>
        public void Validate()
        {
            ClientSettings.CheckId(Id);
            ClientSettings.CheckLabel(Name, 64);
            ClientSettings.CheckLabel(Coverage, 512);
            ClientSettings.Require(Domains != null && Windows != null && Android != null);
            Full = Full ?? Array.Empty<string>();
            if (Source != null)
            {
                ClientSettings.Require(V2FlyRelease.ValidTag(Release) && Source.Length <= 64 &&
                    System.Text.RegularExpressions.Regex.IsMatch(Source, @"\A[a-z0-9!-]+\z"));
            }
            else
                ClientSettings.Require(Release == null && Full.Length == 0 && Domains.All(host => host.Contains(".")));
            int total = Count;
            int maximum = Source == null ? 512 : ClientSettings.MaxRules;
            ClientSettings.Require(total > 0 && total <= maximum && Members.Select(member => member.Key).Distinct().Count() == total);
        }

        /// <summary>
        /// Показать назначение, список сайтов и известные ограничения.
        /// </summary>
        /// <returns>Текст для проверки покрытия до выбора сервиса.</returns>
        public string Description() => Name + (Release == null ? "" : " · " + Release) + " · Полное покрытие не подтверждено\n" + Coverage +
            "\nСайты и поддомены · " + string.Join(", ", Domains) +
            (Full.Length == 0 ? "" : "\nТолько точные хосты · " + string.Join(", ", Full)) +
            "\nWindows · " + (Windows.Length > 0 ? string.Join(", ", Windows) : "Нет приложений") +
            "\nAndroid · " + (Android.Length > 0 ? string.Join(", ", Android) : "Нет приложений");
    }
}
