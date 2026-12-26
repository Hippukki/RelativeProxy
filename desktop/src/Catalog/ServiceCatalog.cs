// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Версионированный каталог. Сохранённая копия определяет состав наборов до подтверждения обновления.
    /// </summary>
    [DataContract]
    internal sealed class ServiceCatalog
    {
        /// <summary>
        /// Размер локального обновления в байтах.
        /// </summary>
        public const int MaxBytes = 1024 * 1024;

        /// <summary>
        /// Ноль запрещает старым клиентам незаметно отбросить точные хосты.
        /// </summary>
        [DataMember(Name = "version", IsRequired = true)]
        int format = 0;

        /// <summary>
        /// Редакция локального JSON при смешивании с наборами V2Fly.
        /// </summary>
        [DataMember(Name = "localVersion", EmitDefaultValue = false)]
        int? localVersion;

        /// <summary>
        /// Номер редакции для сопоставления локальных импортов.
        /// </summary>
        public int Version => format > 0 ? format : localVersion ?? 0;

        /// <summary>
        /// Проверенные наборы сервисов.
        /// </summary>
        [DataMember(Name = "services", IsRequired = true)]
        public ServiceDefinition[] Services { get; private set; }

        /// <summary>
        /// Старый клиент копировал все шесть наборов при первом выборе. Сокращаем только точную копию поставки.
        /// </summary>
        /// <param name="data">Прочитанные и проверенные настройки.</param>
        /// <returns>Выбранные прежние наборы либо исходный пользовательский файл целиком.</returns>
        public static string Migrate(ClientSettings data)
        {
            string json = data.Catalog;
            if (json == null || json.Contains("\"localVersion\""))
                return json;
            var bytes = Encoding.UTF8.GetBytes(json.Replace("\r\n", "\n").Trim());
            if (V2FlyRelease.Digest(bytes) != (string)CatalogDirectory.Metadata["legacySha256"])
                return json;
            var legacy = Read(json);
            var ids = Used(data);
            return legacy.Pack(legacy.Services.Where(item => ids.Contains(item.Id)));
        }

        /// <summary>
        /// Версии назначений отдельно от версии поиска.
        /// </summary>
        /// <param name="data">Снимок активного или сохранённого сеанса.</param>
        /// <returns>Отображаемые теги и редакция локальных правил.</returns>
        public static string Versions(ClientSettings data)
        {
            var catalog = Read(data.Catalog);
            var tags = Used(data).Select(id => catalog.Get(id).Release ?? "локальная " + catalog.Version).Distinct().ToArray();
            return tags.Length == 0 ? "нет назначений" : string.Join(", ", tags);
        }

        /// <summary>
        /// Собирает локальный снимок без невыбранных наборов V2Fly.
        /// </summary>
        /// <param name="entries">Закреплённые условия и пользовательские наборы.</param>
        /// <returns>Проверенный JSON для защищённого хранилища или отсутствие условий.</returns>
        public string Pack(IEnumerable<ServiceDefinition> entries)
        {
            var services = entries.ToArray();
            if (services.Length == 0)
                return null;
            var value = new ServiceCatalog { Services = services, localVersion = Version };
            if (services.All(item => item.Source == null))
                value.format = Version;
            CheckSize(services.Length, services.Sum(service => service.Count));
            var bytes = SettingsCodec.Write(value);
            if (bytes.Length > MaxBytes)
                throw new DisplayError("Выберите меньше наборов. Для назначений доступно 4096 условий, 256 сервисов и 1 МиБ.");
            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>
        /// Версия личного файла нужна принимающему устройству только вместе с его наборами.
        /// </summary>
        /// <param name="data">Снимок перед передачей.</param>
        /// <returns>Используемые сервисы без истории и версий посторонних источников.</returns>
        public static string ForTransfer(ClientSettings data)
        {
            var catalog = Read(data.Catalog);
            var ids = Used(data);
            var selected = catalog.Services.Where(service => ids.Contains(service.Id)).ToArray();
            var origin = selected.Any(service => service.Source == null) ? catalog : new ServiceCatalog();
            return origin.Pack(selected);
        }

        /// <summary>
        /// Идентификаторы сервисов, действительно используемых группами.
        /// </summary>
        /// <param name="data">Снимок настроек.</param>
        /// <returns>Ключи без повторов.</returns>
        public static HashSet<string> Used(ClientSettings data) => new HashSet<string>(data.Groups
            .SelectMany(group => group.Items).Where(item => item.Kind == "service").Select(item => item.Name));

        /// <summary>
        /// Загрузить версию, которую выбрал пользователь.
        /// </summary>
        /// <param name="json">Содержимое каталога либо отсутствие назначений.</param>
        /// <returns>Проверенный каталог без повторяющихся ключей.</returns>
        public static ServiceCatalog Read(string json)
        {
            try
            {
                if (json == null)
                    return new ServiceCatalog { Services = Array.Empty<ServiceDefinition>() };
                var bytes = Encoding.UTF8.GetBytes(json);
                ClientSettings.Require(bytes.Length <= MaxBytes);
                var value = SettingsCodec.Read<ServiceCatalog>(bytes);
                ClientSettings.Require((value.format > 0 || value.format == 0 && value.localVersion >= 0) && value.Services.Length > 0 && value.Services.Length <= 256);
                var keys = new HashSet<string>();
                int count = 0;
                foreach (var service in value.Services)
                {
                    service.Validate();
                    ClientSettings.Require(value.format == 0 || service.Source == null);
                    count += service.Count;
                    ClientSettings.Require(keys.Add(service.Id) && count <= ClientSettings.MaxRules);
                }
                return value;
            }
            catch (Exception)
            {
                throw new DisplayError("Каталог не распознан. Выберите проверенный файл services.json.");
            }
        }

        /// <summary>
        /// Найти сервис, не допуская незаметной потери ссылок.
        /// </summary>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <returns>Запрошенный набор сервисов.</returns>
        public ServiceDefinition Get(string id) => Services.FirstOrDefault(service => service.Id == id) ??
            throw new DisplayError("В этой версии каталога отсутствует используемый сервис «" + id +
                "». Сначала измените его назначение.");

        /// <summary>
        /// Проверяет бюджет до раскрытия следующего набора.
        /// </summary>
        /// <param name="count">Число выбранных сервисов.</param>
        /// <param name="rules">Суммарное число условий.</param>
        public static void CheckSize(int count, int rules)
        {
            if (count > 256 || rules > ClientSettings.MaxRules)
                throw new DisplayError("Выберите меньше наборов. Доступно 4096 условий и 256 сервисов.");
        }

        /// <summary>
        /// Импорт не сбрасывает отсутствующие в файле назначения и местные сервисы.
        /// </summary>
        /// <param name="incoming">Состав из выбранного файла.</param>
        /// <returns>Смешанный снимок для просмотра изменений.</returns>
        public string Import(ServiceCatalog incoming)
        {
            if (incoming.format <= Version)
                throw new DisplayError("Выберите локальный каталог с более высокой версией.");
            return Merge(incoming);
        }

        /// <summary>
        /// Восстанавливает прежние условия и оставляет сервисы, добавленные после обновления.
        /// </summary>
        /// <param name="previous">Выбранная версия.</param>
        /// <returns>Состав для проверки ядром.</returns>
        public string Merge(ServiceCatalog previous)
        {
            var ids = new HashSet<string>(previous.Services.Select(item => item.Id));
            return previous.Pack(previous.Services.Concat(Services.Where(item => !ids.Contains(item.Id))));
        }
    }
}
