// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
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
        /// Копия общего ресурса внутри клиента.
        /// </summary>
        public static readonly string BuiltIn = ReadBuiltIn();

        /// <summary>
        /// Номер редакции каталога.
        /// </summary>
        [DataMember(Name = "version", IsRequired = true)]
        public int Version { get; private set; }

        /// <summary>
        /// Проверенные наборы сервисов.
        /// </summary>
        [DataMember(Name = "services", IsRequired = true)]
        public ServiceDefinition[] Services { get; private set; }

        /// <summary>
        /// Прочитать встроенный ресурс без сетевых обращений.
        /// </summary>
        /// <returns>Общий ресурс в формате JSON.</returns>
        static string ReadBuiltIn()
        {
            using (var stream = typeof(ServiceCatalog).Assembly.GetManifestResourceStream("RelativeProxy.services.json"))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        /// <summary>
        /// Загрузить версию, которую выбрал пользователь.
        /// </summary>
        /// <param name="json">Содержимое каталога либо отсутствие для встроенной версии.</param>
        /// <returns>Проверенный каталог без повторяющихся ключей.</returns>
        public static ServiceCatalog Read(string json)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(json ?? BuiltIn);
                ClientSettings.Require(bytes.Length <= MaxBytes);
                var value = SettingsCodec.Read<ServiceCatalog>(bytes);
                ClientSettings.Require(value.Version > 0 && value.Services.Length > 0 && value.Services.Length <= 256);
                var keys = new HashSet<string>();
                int count = 0;
                foreach (var service in value.Services)
                {
                    service.Validate();
                    count += service.Members.Count();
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
        /// Вывести различия для используемых наборов и зависимых групп.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="newer">Предложенное обновление с проверенной структурой.</param>
        /// <returns>Перечень предстоящих изменений по группам.</returns>
        public string DescribeUpdate(ClientSettings data, ServiceCatalog newer)
        {
            if (newer.Version <= Version)
                throw new DisplayError("Уже используется эта или более новая версия каталога.");
            var lines = new List<string>();
            foreach (var group in data.Groups)
                foreach (var item in group.Items.Where(member => member.Kind == "service"))
                {
                    var before = Get(item.Name);
                    var after = newer.Get(item.Name);
                    var oldKeys = before.Members.ToDictionary(member => member.Key);
                    var newKeys = after.Members.ToDictionary(member => member.Key);
                    var added = newKeys.Keys.Except(oldKeys.Keys).Select(key => newKeys[key].Name).ToList();
                    var removed = oldKeys.Keys.Except(newKeys.Keys).Select(key => oldKeys[key].Name).ToList();
                    if (added.Count == 0 && removed.Count == 0 && before.Coverage == after.Coverage)
                        continue;
                    lines.Add("«" + group.Name + "» · " + after.Name);
                    if (added.Count > 0)
                        lines.Add("Добавятся " + string.Join(", ", added));
                    if (removed.Count > 0)
                        lines.Add("Исключатся " + string.Join(", ", removed));
                    if (before.Coverage != after.Coverage)
                        lines.Add(after.Coverage);
                }
            return lines.Count == 0 ? "Для ваших назначений изменений нет." : string.Join(Environment.NewLine, lines);
        }
    }
}
