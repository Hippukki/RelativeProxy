// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Проверка и предпросмотр одной подписки с возможностью отказаться до записи.
    /// </summary>
    internal sealed class SubscriptionWindow : EditorWindow
    {
        /// <summary>
        /// Текущая ревизия с учётом уже записанных результатов неудачных попыток.
        /// </summary>
        ClientSettings settings;

        /// <summary>
        /// Исходная подписка при редактировании. При добавлении не задана.
        /// </summary>
        readonly SubscriptionRecord existing;

        /// <summary>
        /// Имя поставщика в списке подключений.
        /// </summary>
        readonly TextBox title;

        /// <summary>
        /// Адрес с ключом поставщика, скрытый при вводе.
        /// </summary>
        readonly TextBox url;

        /// <summary>
        /// Разрешение на ежедневную проверку.
        /// </summary>
        readonly CheckBox automatic;

        /// <summary>
        /// Состояние запроса или безопасное описание ошибки.
        /// </summary>
        readonly Label status;

        /// <summary>
        /// Остановить запрос и проигнорировать поздний ответ после закрытия окна.
        /// </summary>
        readonly CancellationToken cancel;

        /// <summary>
        /// Создать форму для проверки новой или сохранённой подписки.
        /// </summary>
        /// <param name="data">Снимок настроек на момент открытия окна.</param>
        /// <param name="source">Редактируемая подписка или отсутствие при добавлении.</param>
        /// <param name="cancel">Сигнал закрытия формы.</param>
        internal SubscriptionWindow(ClientSettings data, SubscriptionRecord source, CancellationToken cancel)
            : base(source == null ? "Добавить подписку" : "Управление подпиской", "Проверить", source == null ? 505 : 668, 538)
        {
            settings = data;
            existing = source;
            this.cancel = cancel;
            title = Body.Input("Название", source?.Name ?? "", 80);
            url = Body.Input("Ссылка поставщика · HTTPS", source?.Url ?? "", 8192, true);
            automatic = Body.Check("Обновлять автоматически раз в сутки", source?.Auto ?? false);
            Body.Info("", "Добавятся только совместимые серверы. Правила, DNS и лимиты останутся вашими.", Theme.Sky);
            status = Body.Note("", Theme.Amber);
            status.Visible = false;
            status.TextChanged += (sender, args) => status.Visible = status.Text.Length > 0;
            if (source != null)
            {
                Body.Note(Summary(source));
                Body.Row(Body.Button("Сохранить без обновления", SaveWithoutRefresh));
            }
            Submit = StartCheck;
        }

        /// <summary>
        /// Показать данные поставщика отдельно от измерений на устройстве.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        /// <returns>Данные с датой получения и отметками отсутствующих значений.</returns>
        public static string Summary(SubscriptionRecord source)
        {
            string Date(long? value) => value.HasValue && value > 0
                ? DateTimeOffset.FromUnixTimeSeconds(value.Value).LocalDateTime.ToString("g") : "Нет данных";
            string Bytes(long? value) => TrafficDates.Format(value);
            return "Провайдер · сведения на " + Date(source.LastSuccess) + Environment.NewLine +
                "Срок действия · " + Date(source.Expires) + Environment.NewLine +
                "Получено · " + Bytes(source.Download) + "     Отправлено · " + Bytes(source.Upload) +
                "     Лимит · " + Bytes(source.Total) + Environment.NewLine +
                "Последняя попытка · " + Date(source.LastAttempt) + Environment.NewLine + (source.Result ?? "Нет данных");
        }

        /// <summary>
        /// Запросить название и ссылку с замаскированным вводом. При повторном импорте предложить обновление.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="existing">Подписка для обновления или отсутствие при добавлении.</param>
        /// <returns>Истина после сохранения данных или результата обновления.</returns>
        public static bool Show(Form owner, ClientSettings data, SubscriptionRecord existing = null)
        {
            using (var cancel = new CancellationTokenSource())
            using (var form = new SubscriptionWindow(data, existing, cancel.Token))
            {
                form.FormClosed += (sender, args) => cancel.Cancel();
                var result = form.ShowDialog(owner);
                form.url.Clear();
                return result == DialogResult.OK;
            }
        }

        /// <summary>
        /// Изменить имя и расписание, сохранив прежнюю ссылку и рабочий список.
        /// </summary>
        void SaveWithoutRefresh()
        {
            if (url.Text != existing.Url && !string.IsNullOrEmpty(url.Text))
                throw new DisplayError("Проверьте новую ссылку перед сохранением.");
            if (automatic.Checked && existing.Url == null)
                throw new DisplayError("Для обновления добавьте ссылку поставщика.");

            var next = settings.Copy();
            var saved = next.Subscriptions.Single(source => source.Id == existing.Id);
            saved.Name = ReadName(existing.Id);
            saved.Auto = automatic.Checked;
            Save(next);
        }

        /// <summary>
        /// Проверить, что поставщика можно отличить от остальных в списке.
        /// </summary>
        /// <param name="id">Ключ обновляемой записи или отсутствие при добавлении.</param>
        /// <returns>Название без пробелов по краям.</returns>
        string ReadName(string id)
        {
            string name = title.Text.Trim();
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
        SubscriptionRecord ReadSource()
        {
            var address = SubscriptionClient.Address(url.Text).AbsoluteUri;
            var duplicate = SubscriptionChange.Find(settings, address);
            if (duplicate != null && existing != null && duplicate.Id != existing.Id)
                throw new DisplayError("Эта ссылка уже используется подпиской «" + duplicate.Name + "».");

            var previous = existing ?? duplicate;
            var name = ReadName(previous?.Id);
            var source = previous == null ? new SubscriptionRecord() : SettingsCodec.Clone(previous);
            if (existing == null && duplicate != null)
            {
                if (!Prompt.Ask(this, "Подписка уже добавлена",
                    "Обновить «" + duplicate.Name + "» с сохранением назначений и избранного?", "Обновить"))
                    return null;
            }
            else
            {
                source.Name = name;
                source.Auto = automatic.Checked;
            }
            if (source.Url != address)
                source.SendDeviceId = false;
            source.Url = address;
            source.Validate();
            return source;
        }

        /// <summary>
        /// Начать проверку и оставить форму открытой до завершения запроса.
        /// </summary>
        /// <returns>Ложь, так как закрыть окно может только подтверждённое сохранение.</returns>
        bool StartCheck()
        {
            if (Apply.Enabled)
                _ = CheckAsync();
            return false;
        }

        /// <summary>
        /// Получить список в фоне и обработать результат, пока окно открыто.
        /// </summary>
        /// <returns>Задача проверки и предпросмотра.</returns>
        async Task CheckAsync()
        {
            Apply.Enabled = Body.Enabled = false;
            SubscriptionRecord source = null;
            try
            {
                source = ReadSource();
                if (source == null)
                {
                    status.Text = "Добавление отменено.";
                    return;
                }

                status.Text = "Получаем список серверов…";
                Task<SubscriptionPreview> Fetch() => Task.Run(() =>
                    SubscriptionClient.Check(source, UserSettings.SubscriptionKey, cancel), cancel);
                var preview = await Fetch();
                if (cancel.IsCancellationRequested || IsDisposed)
                    return;
                if (preview.RequiresDeviceId)
                {
                    if (!Prompt.Ask(this, "Привязать устройство?",
                        "Провайдер запрашивает ID устройства (HWID). При проверке и обновлениях он получит " +
                        "постоянный ID этой установки и название ОС. Проверка может занять место в подписке " +
                        "ещё до сохранения списка.", "Привязать"))
                    {
                        status.Text = "Привязка отменена. Список не изменён.";
                        return;
                    }
                    source.SendDeviceId = true;
                    preview = await Fetch();
                }
                if (!cancel.IsCancellationRequested && !IsDisposed)
                    Review(source, preview);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!cancel.IsCancellationRequested && !IsDisposed)
                    RecordFailure(source, error);
            }
            finally
            {
                if (!IsDisposed)
                    Apply.Enabled = Body.Enabled = true;
            }
        }

        /// <summary>
        /// Проверить привязку ответа к неизменившейся ссылке сохранённой подписки.
        /// </summary>
        /// <param name="source">Черновик, использованный для запроса.</param>
        /// <returns>Можно обновить состояние последней попытки.</returns>
        bool SameSource(SubscriptionRecord source) => source != null &&
            settings.Subscriptions.Any(saved => saved.Id == source.Id && saved.Url == source.Url);

        /// <summary>
        /// Применить подтверждённый выбор либо записать только ошибку действующей подписки.
        /// </summary>
        /// <param name="source">Проверенный источник.</param>
        /// <param name="preview">Разобранный ответ поставщика.</param>
        void Review(SubscriptionRecord source, SubscriptionPreview preview)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var change = new SubscriptionChange(settings, source, preview, now);
            var approved = Preview(this, change, preview, now);
            if (approved != null)
                Save(approved);
            else if (change.Error != null && SameSource(source))
                Save(change.Next);
            else
                status.Text = change.Error ?? "Список не изменён.";
        }

        /// <summary>
        /// Показать ошибку без адреса и сохранить статус, не заменяя рабочие серверы.
        /// </summary>
        /// <param name="source">Проверяемая подписка или отсутствие при ошибке ввода.</param>
        /// <param name="error">Ошибка запроса или обработки.</param>
        void RecordFailure(SubscriptionRecord source, Exception error)
        {
            status.Text = error is DisplayError ? error.Message : "Не удалось обработать подписку. Проверьте адрес и повторите.";
            if (!SameSource(source))
                return;
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var failed = SubscriptionChange.Failure(settings, source.Id, status.Text, now);
                UserSettings.Save(failed);
                settings = failed;
            }
            catch
            {
                status.Text += " Не удалось сохранить статус.";
            }
        }

        /// <summary>
        /// Закрыть форму только после записи с проверкой ревизии.
        /// </summary>
        /// <param name="next">Подтверждённое изменение.</param>
        void Save(ClientSettings next)
        {
            UserSettings.Save(next);
            DialogResult = DialogResult.OK;
        }

        /// <summary>
        /// Показать полный состав, ограничения платформы и затронутые группы до изменения данных.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="change">Предварительные последствия сохранения.</param>
        /// <param name="preview">Разобранный ответ поставщика.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Подтверждённый снимок или отсутствие при ошибке либо отмене.</returns>
        internal static ClientSettings Preview(Form owner, SubscriptionChange change, SubscriptionPreview preview, long now)
        {
            using (var dialog = new EditorWindow("Состав подписки",
                change.Error != null ? "Понятно" : "Применить", 636, 560))
            {
                var page = dialog.Body;
                page.Note("Совместимы " + preview.Available + " из " + preview.Items.Count +
                    "   ·   Новых " + change.Added + "   ·   Удалено " + change.Removed.Length,
                    change.Error == null ? Theme.Mint : Theme.Amber, 17, true);
                page.Note("Проверен формат подключения. Для проверки реальной связи выберите сервер после добавления.");
                if (change.Error != null)
                    page.Note(change.Error + " Последний рабочий список не заменён.", Theme.Amber);
                if (change.Affected.Length != 0)
                    page.Note("Проверьте замену в группах «" + string.Join("», «", change.Affected) +
                        "». Отсутствующие серверы не заменяются автоматически.", Theme.Amber);
                if (preview.Items.Any(item => item.Damaged))
                    page.Note("В ответе есть повреждённые записи. Прежние серверы будут сохранены.", Theme.Amber);
                if (preview.Items.Count > 0)
                {
                    var list = page.Append(new ImportList(page.ScaleFactor, preview.Items), Math.Min(4, preview.Items.Count) * 62);
                    var details = page.Note("Выберите запись для подробностей.", Theme.Hint, 13);
                    list.SelectedIndexChanged += (sender, args) => details.Text = list.SelectedItem?.ToString() ?? "";
                }
                var skipped = preview.Items.Where(item => item.Server == null).GroupBy(item => item.Reason);
                if (preview.Available < preview.Items.Count)
                    page.Info("Пропущено · " + (preview.Items.Count - preview.Available),
                        string.Join(Environment.NewLine, skipped.Select(group => group.Count() + " · " + group.Key)),
                        Theme.Amber, Glyph.Warn);
                if (preview.Expires.HasValue)
                    page.Note("Срок действия · " + DateTimeOffset.FromUnixTimeSeconds(preview.Expires.Value).LocalDateTime.ToString("g"),
                        preview.Expires <= now ? Theme.Amber : Theme.Soft);
                var replacements = new Dictionary<string, string>();
                if (change.Unresolved.Length != 0)
                    ReplacementChoices(page, change, replacements, now);

                ClientSettings approved = null;
                dialog.Submit = () =>
                {
                    if (change.Error == null)
                        approved = change.Resolve(replacements);
                    return true;
                };
                return dialog.ShowDialog(owner) == DialogResult.OK ? approved : null;
            }
        }

        /// <summary>
        /// Дать выбрать явную замену только тем серверам, от которых зависят назначения.
        /// </summary>
        /// <param name="page">Область предпросмотра.</param>
        /// <param name="change">Проверенный ответ поставщика.</param>
        /// <param name="replacements">Выбор по каждому отозванному подключению.</param>
        /// <param name="now">Момент проверки срока действия.</param>
        static void ReplacementChoices(PageColumn page, SubscriptionChange change,
            IDictionary<string, string> replacements, long now)
        {
            var next = change.Next;
            var expired = new HashSet<string>(next.Subscriptions.Where(source => source.Expired(now)).Select(source => source.Id));
            var choices = next.Connections.Where(item => !expired.Contains(item.Source)).ToArray();
            var missing = page.Choice("Сервер больше не предложен",
                change.Unresolved.Select(item => RouteText.Profile(next, item)).ToArray());
            var replacement = page.Choice("Чем заменить во всех связанных группах",
                new[] { "Без замены" }.Concat(choices.Select(item => RouteText.Profile(next, item))).ToArray());
            var summary = page.Note("", Theme.Amber);

            void Describe()
            {
                var old = change.Unresolved[missing.SelectedIndex];
                replacements.TryGetValue(old.Id, out var selected);
                replacement.SelectedIndex = Array.FindIndex(choices, item => item.Id == selected) + 1;
                var targets = ConnectionActions.Affected(next, new[] { old.Id }).Select(group => group.Name).ToList();
                if (next.ActiveId == old.Id)
                    targets.Add("активное подключение");
                summary.Text = "Затронуты · " + string.Join(", ", targets) + ". " +
                    "Выбрано замен · " + replacements.Count + ". Прокси может расходовать платный пакет. " +
                    "Без замены используются только оставшиеся разрешённые серверы. Если их нет, передача остановится.";
            }

            missing.SelectionChangeCommitted += (sender, args) => Describe();
            replacement.SelectionChangeCommitted += (sender, args) =>
            {
                var previous = change.Unresolved[missing.SelectedIndex].Id;
                if (replacement.SelectedIndex == 0)
                    replacements.Remove(previous);
                else
                    replacements[previous] = choices[replacement.SelectedIndex - 1].Id;
                Describe();
            };
            Describe();
        }
    }
}
