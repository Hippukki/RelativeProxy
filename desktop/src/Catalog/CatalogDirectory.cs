// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Связывает имена V2Fly с локальным оформлением. Сеанс читает только результат явного выбора.
    /// </summary>
    internal sealed class CatalogDirectory
    {
        /// <summary>
        /// Метаданные Relative Proxy без доменных условий.
        /// </summary>
        internal static readonly JObject Metadata = JObject.Parse(System.Text.Encoding.UTF8.GetString(Resource("metadata.json")));

        /// <summary>
        /// Стартовый снимок не требуется для работы сохранённых маршрутов.
        /// </summary>
        public static readonly Lazy<CatalogDirectory> Seed = new Lazy<CatalogDirectory>(() =>
            new CatalogDirectory(new V2FlyRelease((string)Metadata["seed"], Resource("dlc.dat_plain.yml"), (string)Metadata["sha256"])));

        /// <summary>
        /// Неизменяемый выпуск, захваченный при открытии редактора.
        /// </summary>
        public readonly V2FlyRelease Release;

        /// <summary>
        /// Индекс по идентификаторам настроек. Символ подчёркивания кодирует восклицательный знак источника.
        /// </summary>
        readonly Dictionary<string, V2FlySet> entries = new Dictionary<string, V2FlySet>();

        /// <summary>
        /// Только для сервисов с дополнительным оформлением.
        /// </summary>
        readonly Dictionary<string, JToken> labels = Metadata["services"].ToDictionary(item => (string)item["id"]);

        /// <summary>
        /// Загружает ресурс из приложения без обращения к сети.
        /// </summary>
        /// <param name="name">Имя файла сборки.</param>
        /// <returns>Исходные байты.</returns>
        static byte[] Resource(string name)
        {
            using (var stream = typeof(CatalogDirectory).Assembly.GetManifestResourceStream("RelativeProxy." + name))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        /// <summary>
        /// Собирает список для поиска, не раскрывая крупные категории.
        /// </summary>
        /// <param name="release">Проверенный выпуск.</param>
        public CatalogDirectory(V2FlyRelease release)
        {
            Release = release;
            foreach (var label in labels)
                if (release.Sets.TryGetValue(label.Key, out var item) ||
                    release.Sets.TryGetValue((string)label.Value["source"], out item))
                    entries.Add(label.Key, item);
            foreach (var item in release.Sets.Values)
            {
                string key = item.Name.Replace('!', '_');
                if (!entries.ContainsKey(key))
                    entries.Add(key, item);
            }
        }

        /// <summary>
        /// Причина ограничения выбора видна до назначения группе.
        /// </summary>
        /// <param name="entry">Набор выпуска.</param>
        /// <returns>Предупреждение для поиска и просмотра.</returns>
        static string Warning(V2FlySet entry)
        {
            if (entry.Count == entry.Unsupported)
                return " · только просмотр, нет совместимых условий";
            if (entry.Count > ClientSettings.MaxRules)
                return " · только просмотр, более 4096 условий";
            if (entry.Unsupported != 0)
                return " · без regexp, keyword и localhost (" + entry.Unsupported + ")";
            return "";
        }

        /// <summary>
        /// Даёт приоритет закреплённому составу, пока пользователь не подтвердил изменения.
        /// </summary>
        /// <param name="saved">Снимок пользователя.</param>
        /// <returns>Названия, типы наборов и ограничения для поиска.</returns>
        public IEnumerable<KeyValuePair<string, string>> Choices(ServiceCatalog saved)
        {
            var pinned = saved.Services.ToDictionary(item => item.Id);
            foreach (var id in entries.Keys.Union(pinned.Keys))
            {
                labels.TryGetValue(id, out var label);
                var icon = (string)label?["icon"] ?? "◇";
                if (pinned.TryGetValue(id, out var selected))
                {
                    string suffix = selected.Source == null ? " · локальный" :
                        selected.Release == Release.Tag ? "" : " · закреплён";
                    if (selected.Source == "openai")
                        suffix += " · общий OpenAI";
                    if (selected.Source == "github")
                        suffix += " · включает npm";
                    yield return new KeyValuePair<string, string>(id, icon + "  " + selected.Name + suffix);
                    continue;
                }
                var item = entries[id];
                var title = ((string)label?["name"] ?? item.Name) + (item.Broad ? " · категория" : "");
                if (item.Name == "openai")
                    title += " · общий OpenAI";
                if (item.Name == "github")
                    title += " · включает npm";
                yield return new KeyValuePair<string, string>(id, icon + "  " + title + Warning(item));
            }
        }

        /// <summary>
        /// Показывает и недоступные для назначения категории без усечения.
        /// </summary>
        /// <param name="id">Ключ результата поиска.</param>
        /// <param name="saved">Текущий состав.</param>
        /// <returns>Полный список поддерживаемых условий или закреплённый набор.</returns>
        public string Describe(string id, ServiceCatalog saved)
        {
            var existing = saved.Services.FirstOrDefault(item => item.Id == id);
            if (existing != null)
                return existing.Description();
            var entry = entries[id];
            if (entry.Count <= ClientSettings.MaxRules && entry.Count > entry.Unsupported)
                return Expand(id, entry).Description();
            return entry.Name + Warning(entry) + "\n" + string.Join("\n", Release.Rules(entry));
        }

        /// <summary>
        /// Подготавливает типизированный снимок с локальными приложениями.
        /// </summary>
        /// <param name="id">Идентификатор группы условий.</param>
        /// <param name="entry">Набор V2Fly.</param>
        /// <returns>Состав для явного назначения.</returns>
        ServiceDefinition Expand(string id, V2FlySet entry)
        {
            labels.TryGetValue(id, out var label);
            if (entry.Count > ClientSettings.MaxRules || entry.Count == entry.Unsupported)
                throw new DisplayError("Набор «" + entry.Name + "» доступен только для просмотра." + Warning(entry));
            return new ServiceDefinition(id, (string)label?["name"] ?? entry.Name,
                ((string)label?["coverage"] ?? "V2Fly · " + (entry.Broad ? "широкая категория" : "сервис")) + Warning(entry),
                label?["windows"].Values<string>().ToArray() ?? Array.Empty<string>(),
                label?["android"].Values<string>().ToArray() ?? Array.Empty<string>(), Release, entry);
        }

        /// <summary>
        /// Фиксирует новые назначения, не обновляя прежние и не удаляя пользовательские наборы.
        /// </summary>
        /// <param name="draft">Черновик редактора.</param>
        /// <returns>Снимок для проверки ядром.</returns>
        public string Pin(ClientSettings draft)
        {
            var saved = ServiceCatalog.Read(draft.Catalog);
            var ids = ServiceCatalog.Used(draft);
            var keep = saved.Services.Where(item => item.Source == null || ids.Contains(item.Id)).ToList();
            var missing = ids.Except(keep.Select(item => item.Id)).ToArray();
            if (missing.Length == 0 && keep.Count == saved.Services.Length)
                return draft.Catalog;
            int count = keep.Sum(service => service.Count);
            ServiceCatalog.CheckSize(keep.Count + missing.Length, count);
            foreach (var id in missing)
            {
                if (!entries.TryGetValue(id, out var entry))
                    throw new DisplayError("Откройте каталог заново. Набор недоступен.");
                var expanded = Expand(id, entry);
                count += expanded.Count;
                ServiceCatalog.CheckSize(keep.Count + 1, count);
                keep.Add(expanded);
            }
            return saved.Pack(keep);
        }

        /// <summary>
        /// Предлагает новый состав без молчаливой потери условий удалённых или несовместимых сервисов.
        /// </summary>
        /// <param name="data">Сохранённые назначения.</param>
        /// <param name="notes">Причины, по которым оставлена старая версия.</param>
        /// <returns>Состав, который ещё предстоит согласовать.</returns>
        public string Propose(ClientSettings data, ICollection<string> notes)
        {
            var saved = ServiceCatalog.Read(data.Catalog);
            var ids = ServiceCatalog.Used(data);
            var changes = new List<ServiceDefinition>();
            int expandedCount = 0;
            foreach (var old in saved.Services.Where(service => ids.Contains(service.Id)))
            {
                entries.TryGetValue(old.Id, out var entry);
                if (old.Release == Release.Tag)
                    continue;
                if (entry == null || entry.Name != (old.Source ?? old.Id) || entry.Unsupported > 0 ||
                    entry.Count > ClientSettings.MaxRules)
                {
                    notes.Add(old.Name + " · оставлен прежний состав. " +
                        (entry?.Name == "openai" ? "Общий OpenAI можно выбрать отдельно в редакторе." :
                        "Нет совместимой замены в выпуске " + Release.Tag + "."));
                    continue;
                }
                var proposed = Expand(old.Id, entry);
                if (old.Source == null || !new HashSet<string>(old.Members.Select(item => item.Key))
                    .SetEquals(proposed.Members.Select(item => item.Key)))
                {
                    expandedCount += proposed.Count;
                    ServiceCatalog.CheckSize(changes.Count + 1, expandedCount);
                    changes.Add(proposed);
                }
            }
            if (changes.Count == 0)
                return data.Catalog;
            var replacements = changes.ToDictionary(item => item.Id);
            return saved.Pack(saved.Services.Select(item => replacements.TryGetValue(item.Id, out var next) ? next : item));
        }
    }
}
