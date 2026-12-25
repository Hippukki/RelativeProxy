// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Черновик обновления одного источника. Ни ссылка, ни имена серверов не меняют правила устройства.
    /// </summary>
    internal sealed class SubscriptionChange
    {
        /// <summary>
        /// Полный снимок, который можно сохранить только после проверки ревизии.
        /// </summary>
        public readonly ClientSettings Next;

        /// <summary>
        /// Серверы, которых раньше не было в источнике.
        /// </summary>
        public readonly int Added;

        /// <summary>
        /// Недоступные после обновления узлы без надёжной замены.
        /// </summary>
        public readonly ConnectionRecord[] Removed;

        /// <summary>
        /// Отозванные профили, которым можно назначить явную замену до сохранения.
        /// </summary>
        public readonly ConnectionRecord[] Unresolved = Array.Empty<ConnectionRecord>();

        /// <summary>
        /// Группы, которым может потребоваться новое назначение.
        /// </summary>
        public readonly string[] Affected;

        /// <summary>
        /// Объяснение отказа. Старые серверы остаются доступны до подтверждённого истечения подписки.
        /// </summary>
        public readonly string Error;

        /// <summary>
        /// Найти повторный импорт по полному адресу без клиентского фрагмента.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="url">Ссылка подписки HTTPS.</param>
        /// <returns>Источник, который можно обновить, или отсутствие совпадений.</returns>
        public static SubscriptionRecord Find(ClientSettings data, string url)
        {
            string key = SubscriptionClient.Address(url).AbsoluteUri;
            return data.Subscriptions.FirstOrDefault(s => s.Url != null &&
                SubscriptionClient.Address(s.Url).AbsoluteUri == key);
        }

        /// <summary>
        /// Обновить только результат попытки для уже сохранённого источника.
        /// </summary>
        /// <param name="current">Действующая версия настроек.</param>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <param name="message">Безопасное пояснение ошибки.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Новая версия с сохранённым рабочим списком.</returns>
        public static ClientSettings Failure(ClientSettings current, string id, string message, long now)
        {
            var next = current.Copy();
            var existing = next.Subscriptions.Single(s => s.Id == id);
            existing.LastAttempt = now;
            existing.Result = message;
            return next;
        }

        /// <summary>
        /// Применить решения пользователя к копии. Для остальных узлов сохраняются исходные ключи.
        /// </summary>
        /// <param name="replacements">Замены отозванных серверов, выбранные в предпросмотре.</param>
        /// <returns>Новая ревизия для сохранения после подтверждения.</returns>
        public ClientSettings Resolve(IReadOnlyDictionary<string, string> replacements)
        {
            if (replacements.Count == 0)
                return Next;
            var removed = new HashSet<string>(Unresolved.Select(item => item.Id));
            ClientSettings.Require(replacements.All(pair => removed.Contains(pair.Key) && pair.Value != null));
            var result = Next.Copy();
            ConnectionActions.Apply(result, replacements);
            result.Validate();
            return result;
        }

        /// <summary>
        /// Составить список изменений. Имена, порядковые номера и географические метки не служат ключами.
        /// </summary>
        /// <param name="current">Действующая версия настроек.</param>
        /// <param name="selected">Проверяемая подписка.</param>
        /// <param name="preview">Разобранный ответ поставщика.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        public SubscriptionChange(ClientSettings current, SubscriptionRecord selected, SubscriptionPreview preview, long now)
        {
            Next = current.Copy();
            Removed = Array.Empty<ConnectionRecord>();
            Affected = Array.Empty<string>();
            var existing = Next.Subscriptions.Find(s => s.Id == selected.Id);
            Error = preview.Error(now);
            if (Error != null)
            {
                if (existing != null && existing.Url == selected.Url)
                {
                    existing.Result = Error;
                    existing.LastAttempt = now;
                    if (preview.Expires <= now)
                        existing.Expires = preview.Expires;
                }
                return;
            }

            var source = SettingsCodec.Clone(selected);
            if (existing != null)
                Next.Subscriptions.Remove(existing);
            Next.Subscriptions.Add(source);
            source.LastSuccess = source.LastAttempt = now;
            source.Upload = preview.Upload;
            source.Download = preview.Download;
            source.Total = preview.Total;
            source.Expires = preview.Expires;
            var old = Next.Connections.Where(c => c.Source == source.Id).ToArray();
            var incoming = preview.Items.Where(i => i.Server != null)
                .Select(i => new ConnectionRecord
                {
                    Name = i.Name, Country = i.Country, Source = source.Id, Server = i.Server, ExternalId = i.ExternalId
                }).ToList();
            var seen = new HashSet<string>();
            int duplicates = incoming.RemoveAll(c => !seen.Add(Exact(c)));
            var linked = new HashSet<string>();
            var matched = new HashSet<ConnectionRecord>();
            Match(old, incoming, linked, matched, c => c.ExternalId == null ? null : c.Server.Scheme + "/" + c.ExternalId);
            Match(old, incoming, linked, matched, Exact);
            Match(old, incoming, linked, matched, Endpoint);
            Added = incoming.Count - matched.Count;

            // Повреждённая строка не доказывает отзыв сервера у провайдера.
            bool partial = preview.Items.Any(i => i.Damaged);
            var missing = old.Where(c => !linked.Contains(c.Id)).ToArray();
            if (partial)
                incoming.AddRange(missing);
            else
                Removed = missing;
            Affected = ConnectionActions.Affected(Next, Removed.Select(item => item.Id)).Select(group => group.Name).ToArray();
            var referenced = ConnectionActions.Referenced(Next);
            Unresolved = Removed.Where(item => referenced.Contains(item.Id) || item.Id == Next.ActiveId).ToArray();
            Next.Connections.RemoveAll(c => c.Source == source.Id);
            Next.Connections.AddRange(incoming);
            source.Result = "Получено " + (preview.Available - duplicates) + " из " + preview.Items.Count +
                (partial ? ". Ответ неполный, прежние серверы сохранены." : "") +
                (Removed.Length == 0 ? "" : ". Выведено из выбора " + Removed.Length + ".") +
                (Unresolved.Length == 0 ? "" : " Проверьте назначения в «Маршрутах».");
            Next.Validate();
        }

        /// <summary>
        /// Связать только однозначные пары. При нескольких кандидатах решение остаётся за пользователем.
        /// </summary>
        /// <param name="old">Серверы до обновления.</param>
        /// <param name="incoming">Новые записи текущего источника.</param>
        /// <param name="linked">Ключи прежних профилей с установленным соответствием.</param>
        /// <param name="matched">Уже распознанные строки нового списка.</param>
        /// <param name="key">Способ сопоставления узлов без учёта названий.</param>
        static void Match(ConnectionRecord[] old, List<ConnectionRecord> incoming, HashSet<string> linked,
            HashSet<ConnectionRecord> matched, Func<ConnectionRecord, string> key)
        {
            var before = old.Where(c => !linked.Contains(c.Id)).GroupBy(key).Where(g => g.Key != null && g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            foreach (var group in incoming.Where(c => !matched.Contains(c)).GroupBy(key))
            {
                if (group.Key == null || group.Count() != 1 || !before.TryGetValue(group.Key, out var previous))
                    continue;
                var entry = group.Single();
                if (previous.ExternalId != null && entry.ExternalId != null && previous.ExternalId != entry.ExternalId)
                    continue;
                entry.Id = previous.Id;
                entry.Favorite = previous.Favorite;
                matched.Add(entry);
                linked.Add(entry.Id);
            }
        }

        /// <summary>
        /// Сравнить адрес, транспорт и параметры аутентификации сервера без имени из интерфейса.
        /// </summary>
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <returns>Ключ для однозначного сравнения адреса и транспорта.</returns>
        static string Endpoint(ConnectionRecord c) => string.Join("\0", c.Server.Scheme, c.Server.Host,
            c.Server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Server.Sni,
            c.Server.PublicKey, c.Server.ServiceName);

        /// <summary>
        /// Отличить несколько учётных записей одного сервера. Полученная строка используется только в памяти.
        /// </summary>
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <returns>Временный ключ конкретной учётной записи.</returns>
        static string Exact(ConnectionRecord c) => string.Join("\0", Endpoint(c), c.Server.User,
            c.Server.Password, c.Server.ShortId, c.Server.ObfsPassword, c.ExternalId);
    }
}
