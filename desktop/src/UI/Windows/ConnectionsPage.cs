// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Единый список подключений с независимым выбором, проверкой и обновлением источников.
    /// </summary>
    internal sealed class ConnectionsPage : PageColumn
    {
        /// <summary>
        /// Обновить статусы без сброса поиска и позиции списка.
        /// </summary>
        public void UpdateChecks()
        {
            if (live == null || IsDisposed)
                return;
            list.Invalidate();
            Describe();
        }

        /// <summary>
        /// Управление незавершёнными проверками при уходе со страницы.
        /// </summary>
        readonly CancellationTokenSource stop = new CancellationTokenSource();

        /// <summary>
        /// Результаты реальных измерений на текущем экране.
        /// </summary>
        readonly Dictionary<string, ExitReading> checks = new Dictionary<string, ExitReading>();

        /// <summary>
        /// Передача управления после явного выбора пользователем.
        /// </summary>
        readonly Action chosen;

        /// <summary>
        /// Уведомить главное окно о смене ревизии без закрытия списка.
        /// </summary>
        readonly Action<ClientSettings> saved;

        /// <summary>
        /// Запуск ручного входа с отдельным согласием на сохранение.
        /// </summary>
        readonly Action<ClientSettings, bool> login;

        /// <summary>
        /// Измерения действующего сеанса. Вне сеанса доступны собственные проверки списка.
        /// </summary>
        readonly Func<ConnectionRecord, ExitReading> live;

        /// <summary>
        /// Текстовый фильтр названия, страны и поставщика.
        /// </summary>
        readonly TextBox search;

        /// <summary>
        /// Фильтр избранных подключений.
        /// </summary>
        readonly AppButton favorites;

        /// <summary>
        /// Режим отображения только избранных.
        /// </summary>
        bool favoritesOnly;

        /// <summary>
        /// Список серверов, не создающий отдельное окно для каждой строки.
        /// </summary>
        readonly ConnectionList list;

        /// <summary>
        /// Полная подпись выделенного элемента с источником и состоянием.
        /// </summary>
        readonly Label detail;

        /// <summary>
        /// Действия выбора и проверки, доступные при наличии выделенного профиля.
        /// </summary>
        readonly TableLayoutPanel selectionActions;

        /// <summary>
        /// Дополнительные действия над найденными подключениями.
        /// </summary>
        readonly ToolStripMenuItem delete;

        /// <summary>
        /// Команда добавления или удаления отметки избранного.
        /// </summary>
        readonly ToolStripMenuItem star;

        /// <summary>
        /// Снимок на момент последней загрузки.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// Подготовить список подключений и действия над выбранным сервером.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="chosen">Действие после сохранения выбора.</param>
        /// <param name="saved">Обработчик сохранения.</param>
        /// <param name="login">Обработчик запуска с введёнными данными.</param>
        /// <param name="live">Измерения активной сессии или отсутствие вне туннеля.</param>
        public ConnectionsPage(float scale, Action<ClientSettings> saved, Action chosen, Action<ClientSettings, bool> login,
            Func<ConnectionRecord, ExitReading> live) : base(scale)
        {
            this.chosen = chosen;
            this.saved = saved;
            this.login = login;
            this.live = live;
            SuspendLayout();
            AddItem = Add;
            if (live != null)
                Note("Изменения вступят в силу после переподключения. Измерения выполняются в туннеле.", Theme.Amber, 13);
            favorites = Button("Избранное", ToggleFavorites, Surface.Bare, Glyph.Star);
            search = Search("Поиск по названию, стране или подписке", favorites);
            list = Append(new ConnectionList(scale, Source, record => Status(record, false), Favorite, Edit), 250);
            list.Resize += (sender, args) => list.Invalidate();

            var menu = new ActionMenu(list, scale);
            menu.Command("Выбрать", SelectCurrent);
            menu.Command("Проверить задержку", () => Measure(false));
            menu.Command("Сведения", Edit);
            star = menu.Command("В избранное", Favorite);
            menu.Items.Add(new ToolStripSeparator());
            delete = menu.Command("Удалить", Remove, true);
            menu.Opening += (sender, args) => args.Cancel = list.SelectedIndex < 0;
            list.ContextMenuStrip = menu;
            detail = Note("Нет подключений.", Theme.Soft, 13);
            var more = new AppButton(scale, "Ещё", Surface.Bare, Glyph.More, 13) { AccessibleName = "Другие действия" };
            more.Click += (sender, args) => menu.OpenBelow(more);
            selectionActions = Row(Button("Выбрать", SelectCurrent, Surface.Main, Glyph.Done),
                Button("Проверить", () => Measure(false), Surface.Secondary, Glyph.Pulse),
                Button("Сведения", Edit, Surface.Secondary, Glyph.Info), more);
            Row(Button("Подписки", Sources, Surface.Link, Glyph.Layers),
                Button("Сравнить задержку", () => Measure(true), Surface.Link, Glyph.Signal),
                Button("Перенос по QR", Pair, Surface.Link, Glyph.Qr));
            search.TextChanged += (sender, args) => Filter();
            list.SelectedIndexChanged += (sender, args) => Describe();
            Reload();
            ResumeLayout(true);
        }

        /// <summary>
        /// Обновить снимок без автоматического изменения активного выхода.
        /// </summary>
        void Reload()
        {
            var before = data?.Revision;
            data = UserSettings.Load();
            if (before != null && data.Revision != before)
                saved(data);
            Filter();
        }

        /// <summary>
        /// Сохранить выбор в списке по идентификатору и применить фильтры.
        /// </summary>
        void Filter()
        {
            string previous = (list.SelectedItem as ConnectionRecord)?.Id ?? data.ActiveId;
            string query = search.Text.Trim();
            list.Active = data.ActiveId;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var connection in data.Connections.Where(record => !favoritesOnly || record.Favorite)
                    .OrderBy(connection => connection.Source != null)
                    .ThenBy(connection => connection.Source)
                    .ThenByDescending(connection => connection.Favorite)
                    .ThenBy(connection => checks.TryGetValue(connection.Id, out var reading) && reading.Available
                        ? reading.Milliseconds : int.MaxValue))
                {
                    string text = connection.Name + " " + Source(connection) + " " + connection.Country + " " +
                        Countries.Name(connection.Country);
                    if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    int index = list.Items.Add(connection);
                    if (connection.Id == previous)
                        list.SelectedIndex = index;
                }
                if (list.SelectedIndex < 0 && list.Items.Count != 0)
                    list.SelectedIndex = 0;
            }
            finally { list.EndUpdate(); }
            Describe();
        }

        /// <summary>
        /// Найти источник подключения для строки и панели сведений.
        /// </summary>
        /// <param name="connection">Запись сервера в пределах одного источника.</param>
        /// <returns>Пользовательское имя поставщика или пояснение для ручного профиля.</returns>
        string Source(ConnectionRecord connection) =>
            data.Subscriptions.Find(source => source.Id == connection.Source)?.Name ?? "Свой профиль";

        /// <summary>
        /// Не выдавать истёкший доступ за работающий даже при старом положительном измерении.
        /// </summary>
        /// <param name="connection">Запись сервера в пределах одного источника.</param>
        /// <returns>Истина, если известный срок действия уже прошёл.</returns>
        bool Expired(ConnectionRecord connection) => data.Subscriptions.Find(source => source.Id == connection.Source)?
            .Expired(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) == true;

        /// <summary>
        /// Найти результат проверки, запущенной пользователем до подключения.
        /// </summary>
        /// <param name="id">Постоянный ключ записи.</param>
        /// <returns>Последний ручной замер или отсутствие данных.</returns>
        ExitReading ManualReading(string id) =>
            checks.TryGetValue(id, out var reading) ? reading : null;

        /// <summary>
        /// Показать последнюю проверку с временной отметкой.
        /// </summary>
        /// <param name="connection">Запись сервера в пределах одного источника.</param>
        /// <param name="full">Дополнить краткое состояние датой и параметрами выхода.</param>
        /// <returns>Понятное состояние проверки.</returns>
        string Status(ConnectionRecord connection, bool full)
        {
            if (Expired(connection))
                return "Истёк доступ";
            var reading = live != null ? live(connection) : ManualReading(connection.Id);
            if (reading == null)
                return "Не проверено";
            string result = reading.Available ? reading.Milliseconds + " мс" : "Нет ответа";
            if (!full)
                return result;
            return result + " · " + DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("g") +
                (reading.Exit == null ? "" : " · " + reading.Exit.Address + " · " + Countries.Name(reading.Exit.Country));
        }

        /// <summary>
        /// Сохранить строку поиска при переключении фильтра избранных.
        /// </summary>
        void ToggleFavorites()
        {
            favoritesOnly = !favoritesOnly;
            favorites.Style = favoritesOnly ? Surface.ChoiceOn : Surface.Bare;
            favorites.AccessibleName = favoritesOnly ? "Показать все подключения" : "Только избранные";
            Filter();
        }

        /// <summary>
        /// Показать полный текст длинных названий и сведения о выходе.
        /// </summary>
        void Describe()
        {
            var record = list.SelectedItem as ConnectionRecord;
            bool available = record != null;
            selectionActions.Visible = available;
            selectionActions.Enabled = available;
            list.Visible = list.Items.Count != 0;
            list.FitRows();
            if (!available)
            {
                detail.Text = data.Connections.Count == 0 ? "Здесь будут ваши подключения. " +
                    "Нажмите «Добавить», чтобы вставить ссылку подписки или создать HTTP/HTTPS-прокси." :
                    "Совпадений нет. Измените поиск или фильтр избранного.";
                return;
            }
            detail.Text = record.Name + "  ·  " + Source(record) + "  ·  " + Status(record, true);
            delete.Text = record.Manual ? "Удалить" : "Управление подписками";
            delete.ForeColor = record.Manual ? Theme.Rose : Theme.Text;
            star.Text = record.Favorite ? "Убрать из избранного" : "В избранное";
        }

        /// <summary>
        /// Предложить пользователю выбрать способ добавления.
        /// </summary>
        void Add()
        {
            using (var dialog = new EditorWindow("Добавить подключение", "Закрыть", 421, 504))
            {
                var page = dialog.Body;
                page.Entry("По ссылке подписки", "Несколько серверов от поставщика", Glyph.Layers, Theme.Sky,
                    () => { dialog.Close(); Subscription(null); });
                page.Entry("Прокси вручную", "HTTP или HTTPS", Glyph.Server, Theme.Amber,
                    () => { dialog.Close(); Manual(null); });
                page.Entry("Перенос на Android", "Профили и правила по QR", Glyph.Qr, Theme.Mint,
                    () => { dialog.Close(); Pair(); });
                dialog.ShowDialog(FindForm());
            }
        }

        /// <summary>
        /// Показать поставщиков, интервалы и результат последних попыток, включая источники без серверов.
        /// </summary>
        void Sources()
        {
            using (var dialog = new EditorWindow("Подписки", "Готово", 620, 640))
            {
                var page = dialog.Body;
                page.Row(page.Button("Добавить подписку", () => { dialog.Close(); Subscription(null); }, Surface.Main, Glyph.Plus));
                foreach (var source in data.Subscriptions)
                {
                    page.Note(source.Name, Theme.Text, 17, true);
                    page.Note(SubscriptionWindow.Summary(source));
                    page.Note(source.Auto ? "Автообновление включено" : "Автообновление отключено", Theme.Hint);
                    page.Row(page.Button("Обновить и настроить", () => { dialog.Close(); Subscription(source); }),
                        page.Button("Удалить источник", () => { dialog.Close(); RemoveSource(source); }, Surface.Danger));
                }
                dialog.ShowDialog(FindForm());
            }
        }

        /// <summary>
        /// Запустить предварительный просмотр источника и перечитать подтверждённую версию.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        void Subscription(SubscriptionRecord source)
        {
            SubscriptionWindow.Show(FindForm(), data, source);
            checks.Clear();
            Reload();
        }

        /// <summary>
        /// Открыть редактор ручного профиля.
        /// </summary>
        /// <param name="connection">Запись сервера в пределах одного источника.</param>
        void Manual(ConnectionRecord connection)
        {
            using (var dialog = new NewProfileWindow(data, connection, live != null))
            {
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    if (dialog.Login != null)
                    {
                        login(dialog.Login, dialog.Remember);
                        return;
                    }
                    if (connection != null)
                        checks.Remove(connection.Id);
                    Reload();
                }
            }
        }

        /// <summary>
        /// Согласовать состав и версию пакета до создания временного сервера в локальной сети.
        /// </summary>
        void Pair() => TransferWindow.Show(FindForm(), data);

        /// <summary>
        /// Изменить только отметку выбранной строки.
        /// </summary>
        void Favorite()
        {
            if (!(list.SelectedItem is ConnectionRecord connection))
                return;
            try
            {
                var next = data.Copy();
                next.Connections.Single(record => record.Id == connection.Id).Favorite = !connection.Favorite;
                UserSettings.Save(next);
                data = next;
                saved(data);
                Filter();
            }
            catch (Exception ex) { Prompt.Tell(FindForm(), "Избранное", Session.SafeMessage(ex), Notice.Caution); }
        }

        /// <summary>
        /// Подтвердить переключение активного профиля или простой режим для всего устройства.
        /// </summary>
        void SelectCurrent()
        {
            if (!(list.SelectedItem is ConnectionRecord connection))
                return;
            if (Expired(connection))
                throw new DisplayError("Срок действия подписки истёк. Обновите её перед выбором.");
            using (var dialog = new EditorWindow("Выбрать подключение", "Выбрать", 422))
            {
                var page = dialog.Body;
                page.Note(connection.Name + " · " + Source(connection) + " · " + connection.Server.Description, Theme.Mint, 16, true);
                var mode = page.Choice("Как применить", new[] { "По правилам", "Одно подключение" }, data.Single ? 1 : 0);
                page.Note("По правилам изменятся назначения «Активный профиль». " +
                    "В режиме одного подключения сохраняются безусловные прямые исключения. " +
                    "Все группы останутся в настройках.");
                var paused = data.AllGroups.Where(group => group.Target == "active" && group.Paused).ToList();
                var resume = paused.Count == 0 ? null : page.Check("Возобновить приостановленные правила активного профиля", false);
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                    return;
                var next = data.Copy();
                next.ActiveId = connection.Id;
                next.Single = mode.SelectedIndex == 1;
                if (resume?.Checked == true)
                    foreach (var group in next.AllGroups.Where(group => group.Target == "active"))
                        group.Paused = false;
                if ((data.ActiveId != connection.Id || data.Single != next.Single || resume?.Checked == true) &&
                    !RouteReview.Confirm(FindForm(), data, next, null, live != null))
                    return;
                UserSettings.Save(next);
                data = next;
                saved(data);
                chosen();
            }
        }

        /// <summary>
        /// Изменить ручную запись или открыть её источник.
        /// </summary>
        void Edit()
        {
            try
            {
                if (!(list.SelectedItem is ConnectionRecord connection))
                    return;
                if (connection.Manual)
                    Manual(connection);
                else if (connection.Source != null)
                    Subscription(data.Subscriptions.Single(source => source.Id == connection.Source));
            }
            catch (Exception ex) { Prompt.Tell(FindForm(), "Подключения", Session.SafeMessage(ex), Notice.Caution); }
        }

        /// <summary>
        /// Согласовать последствия удаления подписки до изменения данных.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        void RemoveSource(SubscriptionRecord source)
        {
            var ids = data.Connections.Where(connection => connection.Source == source.Id).Select(connection => connection.Id).ToArray();
            var affected = ConnectionActions.Affected(data, ids).Select(group => group.Name).ToArray();
            string message = "Будут удалены серверы «" + source.Name + "» (" + ids.Length + ")." +
                (affected.Length == 0 ? "" : " Будут приостановлены группы «" + string.Join("», «", affected) + "».");
            if (!Prompt.Ask(FindForm(), "Удалить подписку?", message, "Удалить", Notice.Error))
                return;
            var next = data.Copy();
            ConnectionActions.Apply(next, ids.ToDictionary(id => id, id => (string)null));
            next.Subscriptions.RemoveAll(subscription => subscription.Id == source.Id);
            UserSettings.Save(next);
            Reload();
        }

        /// <summary>
        /// Удалить личный профиль только после выбора замены или явной остановки зависимых маршрутов.
        /// </summary>
        void Remove()
        {
            if (!(list.SelectedItem is ConnectionRecord connection))
                return;
            if (!connection.Manual)
            {
                Sources();
                return;
            }
            var affected = ConnectionActions.Affected(data, new[] { connection.Id }).Select(group => group.Name).ToArray();
            var available = data.Connections.Where(item => item.Id != connection.Id && !Expired(item)).ToArray();
            using (var dialog = new EditorWindow("Удалить подключение?", "Удалить", 446))
            {
                var page = dialog.Body;
                page.Note("Профиль «" + connection.Name + "» будет удалён.", Theme.Amber);
                page.Note(affected.Length == 0 ? "Зависимых маршрутов нет." :
                    "Затронуты группы «" + string.Join("», «", affected) + "».");
                var replace = page.Choice("Что делать с назначениями", new[] { "Приостановить до ручного выбора" }
                    .Concat(available.Select(alternative => alternative.Name + " · " + Source(alternative))).ToArray());
                page.Note("Замена платным профилем может изменить расход и видимый IP.");
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                    return;
                var next = data.Copy();
                ConnectionActions.Remove(next, connection.Id, replace.SelectedIndex > 0 ? available[replace.SelectedIndex - 1].Id : null);
                UserSettings.Save(next);
                Reload();
            }
        }

        /// <summary>
        /// Измерить выбранные выходы через ядро без установки TUN.
        /// </summary>
        /// <param name="all">Проверить весь отфильтрованный список вместо одной строки.</param>
        async void Measure(bool all)
        {
            if (live != null)
            {
                list.Invalidate();
                Describe();
                Prompt.Tell(FindForm(), "Проверка внутри туннеля", "Выходы работающих групп проверяются автоматически. " +
                    "Для сравнения остальных серверов отключите туннель.");
                return;
            }
            var items = all ? list.Items.Cast<ConnectionRecord>().ToArray() : new[] { list.SelectedItem as ConnectionRecord };
            var blocked = TrafficStorage.Closed(data);
            if (items.Any(connection => connection != null && blocked.Contains(connection.Id)))
                detail.Text = "Профили, остановленные по лимиту, пропущены.";
            items = items.Where(connection => connection != null && !Expired(connection) && !blocked.Contains(connection.Id)).ToArray();
            if (items.Length == 0)
                return;
            if (items.Any(connection => connection.Server.Scheme == "http") && !Prompt.Ask(FindForm(), "Проверка HTTP",
                "Данные входа HTTP передаются до прокси без шифрования.", "Проверить"))
                return;
            var token = stop.Token;
            Enabled = false;
            try
            {
                int completed = 0;
                foreach (var connection in items)
                {
                    detail.Text = "Проверяем " + (++completed) + " из " + items.Length + " · " + connection.Name;
                    var reading = await Task.Run(() => ExitReading.Check(connection.Server, token), token);
                    if (token.IsCancellationRequested)
                        return;
                    checks[connection.Id] = reading;
                    list.Invalidate();
                }
                Filter();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    detail.Text = Session.SafeMessage(ex);
            }
            finally { if (!IsDisposed) Enabled = true; }
        }

        /// <summary>
        /// Остановить измерения закрытой страницы.
        /// </summary>
        /// <param name="disposing">Освобождаются ли управляемые объекты.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && !stop.IsCancellationRequested)
            {
                stop.Cancel();
                stop.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
