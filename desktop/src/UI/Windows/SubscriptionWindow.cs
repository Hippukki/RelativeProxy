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
    internal static class SubscriptionWindow
    {
        /// <summary>
        /// Показать данные поставщика отдельно от измерений на устройстве.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        /// <returns>Данные с датой получения и отметками отсутствующих значений.</returns>
        public static string Summary(SubscriptionRecord source)
        {
            string Date(long? value) => value.HasValue && value > 0
                ? DateTimeOffset.FromUnixTimeSeconds(value.Value).LocalDateTime.ToString("g") : "Нет данных";
            string Bytes(long? value) => value.HasValue ? (value.Value / 1e9).ToString("0.###") + " ГБ" : "Нет данных";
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
            using (var form = new EditorWindow(existing == null ? "Добавить подписку" : "Управление подпиской", "Проверить", 654))
            using (var cancel = new CancellationTokenSource())
            {
                var body = form.Body;
                var name = body.Input("Название", existing?.Name ?? "", 80);
                var url = body.Input("Ссылка поставщика · HTTPS", existing?.Url ?? "", 8192, true);
                var auto = body.Check("Обновлять автоматически раз в сутки", existing?.Auto ?? false);
                body.Note("Добавляются только совместимые подключения. Правила сайтов, DNS и лимиты определяете вы.");
                var error = body.Note("", Theme.Amber);
                if (existing != null)
                {
                    body.Note(Summary(existing));
                    body.Row(body.Button("Сохранить без обновления", () =>
                    {
                        var next = data.Copy();
                        var saved = next.Subscriptions.Single(s => s.Id == existing.Id);
                        saved.Name = name.Text.Trim();
                        if (string.IsNullOrEmpty(saved.Name))
                            throw new DisplayError("Введите название подписки.");
                        if (url.Text != existing.Url && !string.IsNullOrEmpty(url.Text))
                            throw new DisplayError("Проверьте новую ссылку перед сохранением.");
                        if (auto.Checked && existing.Url == null)
                            throw new DisplayError("Для обновления добавьте ссылку поставщика.");
                        saved.Auto = auto.Checked;
                        UserSettings.Save(next);
                        form.DialogResult = DialogResult.OK;
                    }));
                }

                async Task Check()
                {
                    if (name.Text.Trim().Length == 0)
                    {
                        error.Text = "Введите название подписки.";
                        return;
                    }
                    var token = cancel.Token;
                    form.Apply.Enabled = false;
                    body.Enabled = false;
                    error.Text = "Получаем список серверов…";
                    SubscriptionRecord source = null;
                    try
                    {
                        var address = SubscriptionClient.Address(url.Text).AbsoluteUri;
                        var duplicate = SubscriptionChange.Find(data, address);
                        if (duplicate != null && existing != null && duplicate.Id != existing.Id)
                            throw new DisplayError("Эта ссылка уже используется подпиской «" + duplicate.Name + "».");
                        if (duplicate != null && existing == null && !Prompt.Ask(form, "Подписка уже добавлена",
                            "Обновить «" + duplicate.Name + "» с сохранением назначений и избранного?", "Обновить"))
                        {
                            error.Text = "Добавление отменено.";
                            return;
                        }
                        var old = existing ?? duplicate;
                        if (data.Subscriptions.Any(s => s.Id != old?.Id &&
                            string.Equals(s.Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
                            throw new DisplayError("Выберите другое название, чтобы различать поставщиков.");
                        source = old == null ? new SubscriptionRecord() : SettingsCodec.Clone(old);
                        if (existing != null || duplicate == null)
                        {
                            source.Name = name.Text.Trim();
                            source.Auto = auto.Checked;
                        }
                        source.Url = address;
                        source.Validate();
                        var preview = await Task.Run(() => SubscriptionClient.Check(address, token), token);
                        if (token.IsCancellationRequested || form.IsDisposed)
                            return;
                        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        var change = new SubscriptionChange(data, source, preview, now);
                        var approved = Preview(form, change, preview, now);
                        if (approved != null)
                        {
                            UserSettings.Save(approved);
                            form.DialogResult = DialogResult.OK;
                        }
                        else if (change.Error != null && old != null && old.Url == source.Url)
                        {
                            UserSettings.Save(change.Next);
                            form.DialogResult = DialogResult.OK;
                        }
                        else
                            error.Text = change.Error ?? "Список не изменён.";
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested || form.IsDisposed)
                            return;
                        error.Text = ex is DisplayError ? ex.Message : "Не удалось обработать подписку. Проверьте адрес и повторите.";
                        if (source != null && data.Subscriptions.Any(saved => saved.Id == source.Id && saved.Url == source.Url))
                        {
                            try
                            {
                                var failed = SubscriptionChange.Failure(data, source.Id, error.Text, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                                UserSettings.Save(failed);
                                data = failed;
                            }
                            catch { error.Text += " Не удалось сохранить статус."; }
                        }
                    }
                    finally
                    {
                        if (!form.IsDisposed)
                        {
                            body.Enabled = true;
                            form.Apply.Enabled = true;
                        }
                    }
                }
                form.Submit = () => { _ = Check(); return false; };
                form.FormClosed += (s, e) => cancel.Cancel();
                var result = form.ShowDialog(owner);
                url.Clear();
                return result == DialogResult.OK;
            }
        }

        /// <summary>
        /// Показать полный состав, ограничения платформы и затронутые группы до изменения данных.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="change">Предварительные последствия сохранения.</param>
        /// <param name="preview">Разобранный ответ поставщика.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Подтверждённый снимок или отсутствие при ошибке либо отмене.</returns>
        static ClientSettings Preview(Form owner, SubscriptionChange change, SubscriptionPreview preview, long now)
        {
            using (var dialog = new EditorWindow("Состав подписки",
                change.Error != null ? "Понятно" : "Применить", 660, 680))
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
                if (preview.Items.Any(i => i.Damaged))
                    page.Note("В ответе есть повреждённые записи. Прежние серверы будут сохранены.", Theme.Amber);
                var list = new ListBox
                {
                    BackColor = Theme.Box, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, IntegralHeight = false,
                    HorizontalScrollbar = true, AccessibleName = "Проверенные записи"
                };
                foreach (var item in preview.Items)
                    list.Items.Add((item.Server == null ? "×   " : "✓   ") + item.Name + "   ·   " +
                        (Countries.Name(item.Country) ?? "Страна неизвестна") + "   ·   " + (item.Reason ?? item.Server.Description));
                page.Append(list, 250);
                var details = page.Note("Выберите строку, чтобы прочитать её полностью.");
                list.SelectedIndexChanged += (s, e) => details.Text = list.SelectedItem?.ToString() ?? "";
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
