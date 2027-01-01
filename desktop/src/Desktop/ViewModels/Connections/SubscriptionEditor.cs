// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Добавление и обновление подписки с раздельным согласием на HWID и на замену списка.
    /// </summary>
    internal sealed class SubscriptionEditor
    {
        /// <summary>
        /// Доступ к текущим настройкам и локальному ключу.
        /// </summary>
        readonly MainViewModel client;

        /// <summary>
        /// Подтверждения и просмотр списка.
        /// </summary>
        readonly SheetHost host;

        /// <summary>
        /// Ревизия, поверх которой выполняются изменения.
        /// </summary>
        ClientSettings settings;

        /// <summary>
        /// Исходные параметры поставщика.
        /// </summary>
        readonly SubscriptionRecord existing;

        /// <summary>
        /// Пользовательское название.
        /// </summary>
        readonly TextField title;

        /// <summary>
        /// Маскированный адрес подписки.
        /// </summary>
        readonly TextField url;

        /// <summary>
        /// Выбранный режим обновления.
        /// </summary>
        readonly ToggleField automatic;

        /// <summary>
        /// Результат проверки без ссылки и ключей.
        /// </summary>
        readonly NoteItem status;

        /// <summary>
        /// Одна форма на запрос, отмену и повторную попытку.
        /// </summary>
        public SheetViewModel Sheet { get; }

        /// <summary>
        /// Подготовить форму без обращения к сети.
        /// </summary>
        /// <param name="owner">Клиент.</param>
        /// <param name="source">Редактируемая подписка или null для добавления.</param>
        public SubscriptionEditor(MainViewModel owner, SubscriptionRecord source)
        {
            client = owner;
            host = owner.Sheets;
            settings = client.Settings;
            existing = source;
            Sheet = new SheetViewModel(source == null ? "Добавить подписку" : "Управление подпиской", "Проверить");
            title = Sheet.Add(new TextField("Название", source?.Name) { MaxLength = 80 });
            url = Sheet.Add(new TextField("Ссылка поставщика · HTTPS", source?.Url, true));
            automatic = Sheet.Add(new ToggleField("Обновлять автоматически раз в сутки", source?.Auto ?? false));
            Sheet.Note("Добавятся только совместимые серверы. Правила, DNS и лимиты останутся вашими.", "Sky");
            status = Sheet.Note("", "Gold");
            if (source != null)
            {
                AddSummary(Sheet, source);
                Sheet.Add(host.Action("Сохранить без обновления", "Check", SaveWithoutRefresh));
            }
            Sheet.Submit = Check;
            Sheet.Closing += () => url.Value = "";
        }

        /// <summary>
        /// Собрать окно показаний провайдера без настроек и ссылки подписки.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        /// <returns>Карточка для просмотра со страницы трафика.</returns>
        public static SheetViewModel Details(SubscriptionRecord source)
        {
            var sheet = SheetViewModel.Details(source.Name, "Данные провайдера", "Layers", "Sky");
            AddSummary(sheet, source);
            return sheet;
        }

        /// <summary>
        /// Показать данные поставщика отдельно от измерений на устройстве.
        /// </summary>
        /// <param name="sheet">Редактор подписки, список или окно сведений.</param>
        /// <param name="source">Сведения о подписке.</param>
        public static void AddSummary(SheetViewModel sheet, SubscriptionRecord source)
        {
            if (source.Download.HasValue || source.Upload.HasValue || source.Total.HasValue)
                sheet.Add(new ProviderUsage(ProviderVolume.Format(source.Download), ProviderVolume.Format(source.Upload),
                    TrafficDates.Format(source.Total)));
            else
                sheet.Note("Пока нет данных о расходе и лимите от провайдера.");
            if (source.LastSuccess > 0)
                sheet.Add(new LocalDateItem("Обновлено", source.LastSuccess));
            if (source.Expires is > 0)
                sheet.Add(new LocalDateItem("Действует до", source.Expires.Value));
            if (source.LastAttempt > 0 && source.LastAttempt != source.LastSuccess)
                sheet.Add(new LocalDateItem("Последняя попытка", source.LastAttempt));
            ProviderServers.AddResult(sheet, source);
        }

        /// <summary>
        /// Изменить имя и расписание, сохранив прежнюю ссылку и рабочий список.
        /// </summary>
        /// <returns>Запись настроек без запроса к сети.</returns>
        async Task SaveWithoutRefresh()
        {
            if (url.Value != existing.Url && !string.IsNullOrEmpty(url.Value))
                throw new DisplayError("Проверьте новую ссылку перед сохранением.");
            if (automatic.Value && existing.Url == null)
                throw new DisplayError("Для обновления добавьте ссылку поставщика.");

            var next = settings.Copy();
            var saved = next.Subscriptions.Single(source => source.Id == existing.Id);
            saved.Name = ReadName(existing.Id);
            saved.Auto = automatic.Value;
            await client.SaveAsync(next);
            host.Notify("Настройки подписки сохранены");
            host.Close(Sheet, true);
        }

        /// <summary>
        /// Проверить, что поставщика можно отличить от остальных в списке.
        /// </summary>
        /// <param name="id">Ключ обновляемой записи или отсутствие при добавлении.</param>
        /// <returns>Название без пробелов по краям.</returns>
        string ReadName(string id)
        {
            string name = title.Value.Trim();
            if (name.Length == 0)
                throw new DisplayError("Введите название подписки.");
            if (settings.Subscriptions.Any(source => source.Id != id &&
                string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Выберите другое название, чтобы различать поставщиков.");
            return name;
        }

        /// <summary>
        /// При повторной вставке ссылки запросить разрешение на обновление именно этой подписки.
        /// </summary>
        /// <returns>Черновик для запроса или отсутствие при отказе.</returns>
        async Task<SubscriptionRecord> ReadSource()
        {
            var address = SubscriptionPolicy.Address(url.Value).AbsoluteUri;
            var duplicate = SubscriptionChange.Find(settings, address);
            if (duplicate != null && existing != null && duplicate.Id != existing.Id)
                throw new DisplayError("Эта ссылка уже используется подпиской «" + duplicate.Name + "».");

            var previous = existing ?? duplicate;
            var name = ReadName(previous?.Id);
            var source = previous == null ? new SubscriptionRecord() : SettingsCodec.Clone(previous);
            if (existing == null && duplicate != null)
            {
                if (!await host.Ask("Подписка уже добавлена",
                    "Обновить «" + duplicate.Name + "» с сохранением назначений и избранного?", "Обновить"))
                    return null;
            }
            else
            {
                source.Name = name;
                source.Auto = automatic.Value;
            }
            if (source.Url != address)
                source.SendDeviceId = false;
            source.Url = address;
            source.Validate();
            return source;
        }

        /// <summary>
        /// Запросить список, при необходимости повторить после отдельного согласия пользователя.
        /// </summary>
        /// <returns>Завершить редактор после сохранения результата.</returns>
        private async Task<bool> Check()
        {
            var cancel = Sheet.Token;
            SubscriptionRecord source = null;
            try
            {
                source = await ReadSource();
                if (source == null || cancel.IsCancellationRequested)
                {
                    status.Text = "Добавление отменено.";
                    return false;
                }
                status.Text = "Получаем список серверов…";
                Task<SubscriptionPreview> Fetch() => Task.Run(() =>
                    SubscriptionClient.Check(source, client.SubscriptionKey, cancel), cancel);
                var preview = await Fetch();
                cancel.ThrowIfCancellationRequested();
                if (preview.RequiresDeviceId)
                {
                    if (!await host.Ask("Привязать устройство?",
                        "Провайдер запрашивает ID устройства (HWID). При проверке и обновлениях он получит " +
                        "постоянный ID этой установки и название ОС. Проверка может занять место в подписке ещё до сохранения списка.", "Привязать"))
                    {
                        status.Text = "Привязка отменена. Список не изменён.";
                        return false;
                    }
                    source.SendDeviceId = true;
                    preview = await Fetch();
                    cancel.ThrowIfCancellationRequested();
                }
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var change = new SubscriptionChange(settings, source, preview, now);
                var approved = await Preview(host, change, preview, now);
                cancel.ThrowIfCancellationRequested();
                if (approved != null)
                {
                    await client.SaveAsync(approved);
                    host.Notify(existing == null ? "Подписка добавлена" : "Подписка обновлена");
                }
                else if (change.Error != null && SameSource(source)) await client.SaveAsync(change.Next);
                else
                {
                    status.Text = change.Error ?? "Список не изменён.";
                    return false;
                }
                return true;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!cancel.IsCancellationRequested) await RecordFailure(source, error);
            }
            return false;
        }

        /// <summary>
        /// Проверить привязку ответа к неизменившейся ссылке сохранённой подписки.
        /// </summary>
        /// <param name="source">Черновик, использованный для запроса.</param>
        /// <returns>Можно обновить состояние последней попытки.</returns>
        bool SameSource(SubscriptionRecord source) => source != null &&
            settings.Subscriptions.Any(saved => saved.Id == source.Id && saved.Url == source.Url);

        /// <summary>
        /// Показать ошибку без адреса и сохранить статус, не заменяя рабочие серверы.
        /// </summary>
        /// <param name="source">Проверяемая подписка или отсутствие при ошибке ввода.</param>
        /// <param name="error">Ошибка запроса или обработки.</param>
        /// <returns>Завершение записи отказа.</returns>
        async Task RecordFailure(SubscriptionRecord source, Exception error)
        {
            status.Text = error is DisplayError ? error.Message : "Не удалось обработать подписку. Проверьте адрес и повторите.";
            if (!SameSource(source))
                return;
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var failed = SubscriptionChange.Failure(settings, source.Id, status.Text, now);
                await client.SaveAsync(failed);
                settings = failed;
            }
            catch
            {
                status.Text += " Не удалось сохранить статус.";
            }
        }

        /// <summary>
        /// Показать совместимость, отказы и варианты явной замены исчезнувших выходов.
        /// </summary>
        /// <param name="host">Контекст форм.</param>
        /// <param name="change">Расчёт изменений.</param>
        /// <param name="preview">Ответ поставщика.</param>
        /// <param name="now">Время проверки UTC.</param>
        /// <returns>Подтверждённая конфигурация или отмена.</returns>
        internal static async Task<ClientSettings> Preview(SheetHost host, SubscriptionChange change, SubscriptionPreview preview, long now)
        {
            var page = new SheetViewModel("Состав подписки", change.Error != null ? "Понятно" : "Применить", true);
            page.Heading("Совместимы " + preview.Available + " из " + preview.Items.Count +
                "   ·   Новых " + change.Added + "   ·   Удалено " + change.Removed.Length);
            page.Note("Проверен формат подключения. Для проверки реальной связи выберите сервер после добавления.");
            if (change.Error != null) page.Note(change.Error + " Последний рабочий список не заменён.", "Gold");
            if (change.Affected.Length != 0)
                page.Note("Проверьте замену в группах «" + string.Join("», «", change.Affected) +
                    "». Отсутствующие серверы не заменяются автоматически.", "Gold");
            if (preview.Items.Any(item => item.Damaged))
                page.Note("В ответе есть повреждённые записи. Прежние серверы будут сохранены.", "Gold");
            if (preview.Items.Count > 0)
            {
                page.Add(new ImportList(preview.Items.Select(item => new ImportLine(item.Name, item.Country,
                    (Countries.Name(item.Country) ?? "Страна неизвестна") + " · " +
                    (item.Reason ?? item.Server?.Description ?? "Не поддерживается"), item.Server != null)).ToArray()));
            }
            if (preview.Available < preview.Items.Count)
            {
                var skipped = preview.Items.Where(item => item.Server == null).GroupBy(item => item.Reason);
                page.Note("Пропущено · " + (preview.Items.Count - preview.Available) + "\n" +
                    string.Join(Environment.NewLine, skipped.Select(group => group.Count() + " · " + group.Key)), "Gold");
            }
            if (preview.Expires.HasValue)
                page.Note("Срок действия · " + DateTimeOffset.FromUnixTimeSeconds(preview.Expires.Value).LocalDateTime.ToString("g"),
                    preview.Expires <= now ? "Gold" : "Muted");
            var replacements = new Dictionary<string, string>();
            if (change.Unresolved.Length != 0) ReplacementChoices(page, change, replacements, now);
            ClientSettings approved = null;
            page.Submit = () =>
            {
                if (change.Error == null) approved = change.Resolve(replacements);
                return Task.FromResult(true);
            };
            return await host.Open(page) ? approved : null;
        }

        /// <summary>
        /// Дать выбрать явную замену только тем серверам, от которых зависят назначения.
        /// </summary>
        /// <param name="page">Область предпросмотра.</param>
        /// <param name="change">Проверенный ответ поставщика.</param>
        /// <param name="replacements">Выбор по каждому отозванному подключению.</param>
        /// <param name="now">Момент проверки срока действия.</param>
        static void ReplacementChoices(SheetViewModel page, SubscriptionChange change,
            IDictionary<string, string> replacements, long now)
        {
            var next = change.Next;
            var expired = new HashSet<string>(next.Subscriptions.Where(source => source.Expired(now)).Select(source => source.Id));
            var choices = next.Connections.Where(item => !expired.Contains(item.Source)).ToArray();
            var missing = page.Add(new ChoiceField("Сервер больше не предложен",
                change.Unresolved.Select(item => RouteText.Profile(next, item)).ToArray()));
            var replacement = page.Add(new ChoiceField("Чем заменить во всех связанных группах",
                new[] { "Без замены" }.Concat(choices.Select(item => RouteText.Profile(next, item))).ToArray()));
            var summary = page.Note("", "Gold");

            void Describe()
            {
                var old = change.Unresolved[missing.Index];
                replacements.TryGetValue(old.Id, out var selected);
                replacement.Index = Array.FindIndex(choices, item => item.Id == selected) + 1;
                var targets = ConnectionActions.Affected(next, new[] { old.Id }).Select(group => group.Name).ToList();
                summary.Text = "Затронуты · " + string.Join(", ", targets) + ". " +
                    "Выбрано замен · " + replacements.Count + ". Прокси может расходовать платный пакет. " +
                    "Без замены используются только оставшиеся разрешённые серверы. Если их нет, передача остановится.";
            }

            missing.Changed = Describe;
            replacement.Changed = () =>
            {
                var previous = change.Unresolved[missing.Index].Id;
                if (replacement.Index == 0)
                    replacements.Remove(previous);
                else
                    replacements[previous] = choices[replacement.Index - 1].Id;
                Describe();
            };
            Describe();
        }
    }
}
