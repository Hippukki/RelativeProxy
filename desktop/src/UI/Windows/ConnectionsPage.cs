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
        readonly IReadOnlyDictionary<string, ExitReading> live;

        /// <summary>
        /// Текстовый фильтр названия, страны и поставщика.
        /// </summary>
        readonly TextBox search;

        /// <summary>
        /// Фильтр избранных подключений.
        /// </summary>
        readonly CheckBox favorites;

        /// <summary>
        /// Список серверов, не создающий отдельное окно для каждой строки.
        /// </summary>
        readonly ListBox list;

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
        readonly TableLayoutPanel managementActions;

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
            IReadOnlyDictionary<string, ExitReading> live) : base(scale)
        {
            this.chosen = chosen;
            this.saved = saved;
            this.login = login;
            this.live = live;
            SuspendLayout();
            Row(Button("Добавить", Add, Surface.Main, Glyph.Plus), Button("Подписки", Sources, Surface.Secondary, Glyph.Server),
                Button("Перенос по QR", Pair, Surface.Secondary, Glyph.Signal));
            if (live != null)
                Note("Сейчас действуют прежние назначения. Изменения применятся при следующем подключении. Задержка измеряется внутри туннеля.", Theme.Amber);
            search = Input("Поиск по названию, стране или подписке");
            favorites = Check("Только избранные", false);
            list = Append(new ListBox
            {
                IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(62),
                AccessibleName = "Все подключения", BackColor = Theme.Box, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None
            }, 250);
            list.DrawItem += Draw;
            list.DoubleClick += (s, e) => Edit();
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    Edit();
                    e.SuppressKeyPress = true;
                }
            };
            detail = Note("Нет подключений.");
            selectionActions = Row(Button("Выбрать", SelectCurrent, Surface.Main, Glyph.Done),
                Button("Проверить", () => Measure(false), Surface.Secondary, Glyph.Pulse),
                Button("Избранное", Favorite, Surface.Secondary, Glyph.Pin));
            managementActions = Row(Button("Сведения", Edit), Button("Сравнить задержку", () => Measure(true)),
                Button("Удалить", Remove, Surface.Bare, Glyph.Remove));
            search.TextChanged += (s, e) => Filter();
            favorites.CheckedChanged += (s, e) => Filter();
            list.SelectedIndexChanged += (s, e) => Describe();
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
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var c in data.Connections.Where(c => !favorites.Checked || c.Favorite)
                    .OrderByDescending(c => c.Favorite).ThenBy(c => c.Source != null).ThenBy(c => c.Source)
                    .ThenBy(c => checks.TryGetValue(c.Id, out var r) && r.Available ? r.Milliseconds : int.MaxValue))
                {
                    string text = c.Name + " " + Source(c) + " " + c.Country + " " + Countries.Name(c.Country);
                    if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    int index = list.Items.Add(c);
                    if (c.Id == previous)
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
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <returns>Пользовательское имя поставщика или пояснение для ручного профиля.</returns>
        string Source(ConnectionRecord c) => data.Subscriptions.Find(s => s.Id == c.Source)?.Name ?? "Свой профиль";

        /// <summary>
        /// Не выдавать истёкший доступ за работающий даже при старом положительном измерении.
        /// </summary>
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <returns>Истина, если известный срок действия уже прошёл.</returns>
        bool Expired(ConnectionRecord c) => data.Subscriptions.Find(s => s.Id == c.Source)?
            .Expired(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) == true;

        /// <summary>
        /// Показать последнюю проверку с временной отметкой.
        /// </summary>
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        /// <param name="full">Дополнить краткое состояние датой и параметрами выхода.</param>
        /// <returns>Понятное состояние проверки.</returns>
        string Status(ConnectionRecord c, bool full)
        {
            if (Expired(c))
                return "Истёк доступ";
            if (!(live ?? checks).TryGetValue(c.Id, out var reading))
                return "Не проверено";
            string result = reading.Available ? reading.Milliseconds + " мс" : "Нет ответа";
            if (!full)
                return result;
            return result + " · " + DateTimeOffset.FromUnixTimeSeconds(reading.Time).LocalDateTime.ToString("g") +
                (reading.Exit == null ? "" : " · " + reading.Exit.Address + " · " + Countries.Name(reading.Exit.Country));
        }

        /// <summary>
        /// Нарисовать двухстрочную карточку в пределах выделенной части списка.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Параметры события.</param>
        void Draw(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count)
                return;
            var c = (ConnectionRecord)list.Items[e.Index];
            var r = e.Bounds;
            bool focus = (e.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(focus ? Theme.Rgb(20, 58, 60) : Theme.Box))
                e.Graphics.FillRectangle(fill, r);
            int left = r.Left + Px(14), w = r.Width - Px(28), state = Px(140);
            string title = (c.Favorite ? "★  " : "") + c.Name + (data.ActiveId == c.Id ? "   ·   Выбран" : "");
            Theme.Write(e.Graphics, title, new Rectangle(left, r.Top + Px(6), w - state, Px(25)),
                data.ActiveId == c.Id ? Theme.Mint : Theme.Text, Px(15), true);
            Theme.Write(e.Graphics, Status(c, false), new Rectangle(left + w - state, r.Top + Px(6), state, Px(25)),
                Expired(c) ? Theme.Amber : Theme.Soft, Px(13), false, Theme.Row | TextFormatFlags.Right);
            Theme.Write(e.Graphics, Source(c) + "    ·    " + c.Server.Description +
                (c.Country == null ? "" : "    ·    " + Countries.Name(c.Country)),
                new Rectangle(left, r.Top + Px(31), w, Px(24)), Theme.Soft, Px(13));
            Theme.Line(e.Graphics, Theme.Stroke, left, r.Bottom - 1, r.Right - Px(12), r.Bottom - 1, 1);
            e.DrawFocusRectangle();
        }

        /// <summary>
        /// Показать полный текст длинных названий и сведения о выходе.
        /// </summary>
        void Describe()
        {
            var record = list.SelectedItem as ConnectionRecord;
            bool available = record != null;
            selectionActions.Visible = managementActions.Visible = available;
            selectionActions.Enabled = managementActions.Enabled = available;
            list.Visible = list.Items.Count != 0;
            list.Height = Px(62 * Math.Max(1, Math.Min(5, list.Items.Count)));
            if (!available)
            {
                detail.Text = data.Connections.Count == 0 ? "Здесь будут ваши подключения. Нажмите «Добавить», чтобы вставить ссылку подписки или создать HTTP/HTTPS-прокси." :
                    "Совпадений нет. Измените поиск или фильтр избранного.";
                return;
            }
            detail.Text = record.Name + "  ·  " + Source(record) + "  ·  " + Status(record, true);
            var remove = managementActions.Controls[2];
            remove.Text = record.Manual ? "Удалить" : "Источник";
            remove.AccessibleName = remove.Text;
            remove.ForeColor = record.Manual ? Theme.Rose : Theme.Soft;
        }

        /// <summary>
        /// Предложить пользователю выбрать способ добавления.
        /// </summary>
        void Add()
        {
            using (var dialog = new EditorWindow("Добавить подключение", "Закрыть", 355))
            {
                var page = dialog.Body;
                page.Row(page.Button("По ссылке подписки", () => { dialog.Close(); Subscription(null); }, Surface.Main, Glyph.Plus));
                page.Row(page.Button("Прокси вручную · HTTP или HTTPS", () => { dialog.Close(); Manual(null); }, Surface.Secondary, Glyph.Server));
                page.Row(page.Button("Перенос на Android по QR", () => { dialog.Close(); Pair(); }, Surface.Secondary, Glyph.Signal));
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
        /// <param name="c">Запись сервера в пределах одного источника.</param>
        void Manual(ConnectionRecord c)
        {
            using (var dialog = new NewProfileWindow(data, c, live != null))
            {
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    if (dialog.Login != null)
                    {
                        login(dialog.Login, dialog.Remember);
                        return;
                    }
                    if (c != null)
                        checks.Remove(c.Id);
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
            if (!(list.SelectedItem is ConnectionRecord c))
                return;
            var next = data.Copy();
            next.Connections.Single(i => i.Id == c.Id).Favorite = !c.Favorite;
            UserSettings.Save(next);
            data = next;
            saved(data);
            Filter();
        }

        /// <summary>
        /// Подтвердить переключение активного профиля или простой режим для всего устройства.
        /// </summary>
        void SelectCurrent()
        {
            if (!(list.SelectedItem is ConnectionRecord c))
                return;
            if (Expired(c))
                throw new DisplayError("Срок действия подписки истёк. Обновите её перед выбором.");
            using (var dialog = new EditorWindow("Выбрать подключение", "Выбрать", 422))
            {
                var page = dialog.Body;
                page.Note(c.Name + " · " + Source(c) + " · " + c.Server.Description, Theme.Mint, 16, true);
                var mode = page.Choice("Как применить", new[] { "По правилам", "Одно подключение" }, data.Single ? 1 : 0);
                page.Note("По правилам изменятся назначения «Активный профиль». В режиме одного подключения сохраняются безусловные прямые исключения. Все группы останутся в настройках.");
                var paused = data.AllGroups.Where(g => g.Target == "active" && g.Paused).ToList();
                var resume = paused.Count == 0 ? null : page.Check("Возобновить приостановленные правила активного профиля", false);
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                    return;
                var next = data.Copy();
                next.ActiveId = c.Id;
                next.Single = mode.SelectedIndex == 1;
                if (resume?.Checked == true)
                    foreach (var group in next.AllGroups.Where(g => g.Target == "active"))
                        group.Paused = false;
                if ((data.ActiveId != c.Id || data.Single != next.Single || resume?.Checked == true) &&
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
                if (!(list.SelectedItem is ConnectionRecord c))
                    return;
                if (c.Manual)
                    Manual(c);
                else if (c.Source != null)
                    Subscription(data.Subscriptions.Single(s => s.Id == c.Source));
            }
            catch (Exception ex) { Prompt.Tell(FindForm(), "Подключения", Session.SafeMessage(ex), Notice.Caution); }
        }

        /// <summary>
        /// Согласовать последствия удаления подписки до изменения данных.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        void RemoveSource(SubscriptionRecord source)
        {
            var ids = data.Connections.Where(c => c.Source == source.Id).Select(c => c.Id).ToArray();
            var affected = ConnectionActions.Affected(data, ids).Select(g => g.Name).ToArray();
            string message = "Будут удалены серверы «" + source.Name + "» (" + ids.Length + ")." +
                (affected.Length == 0 ? "" : " Будут приостановлены группы «" + string.Join("», «", affected) + "».");
            if (!Prompt.Ask(FindForm(), "Удалить подписку?", message, "Удалить", Notice.Error))
                return;
            var next = data.Copy();
            ConnectionActions.Apply(next, ids.ToDictionary(id => id, id => (string)null));
            next.Subscriptions.RemoveAll(s => s.Id == source.Id);
            UserSettings.Save(next);
            Reload();
        }

        /// <summary>
        /// Удалить личный профиль только после выбора замены или явной остановки зависимых маршрутов.
        /// </summary>
        void Remove()
        {
            if (!(list.SelectedItem is ConnectionRecord c))
                return;
            if (!c.Manual)
            {
                Sources();
                return;
            }
            var affected = ConnectionActions.Affected(data, new[] { c.Id }).Select(g => g.Name).ToArray();
            var available = data.Connections.Where(item => item.Id != c.Id && !Expired(item)).ToArray();
            using (var dialog = new EditorWindow("Удалить подключение?", "Удалить", 446))
            {
                var page = dialog.Body;
                page.Note("Профиль «" + c.Name + "» будет удалён.", Theme.Amber);
                page.Note(affected.Length == 0 ? "Зависимых маршрутов нет." :
                    "Затронуты группы «" + string.Join("», «", affected) + "».");
                var replace = page.Choice("Что делать с назначениями", new[] { "Приостановить до ручного выбора" }
                    .Concat(available.Select(a => a.Name + " · " + Source(a))).ToArray());
                page.Note("Замена платным профилем может изменить расход и видимый IP.");
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                    return;
                var next = data.Copy();
                ConnectionActions.Remove(next, c.Id, replace.SelectedIndex > 0 ? available[replace.SelectedIndex - 1].Id : null);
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
                Prompt.Tell(FindForm(), "Проверка внутри туннеля", "Выходы работающих групп проверяются автоматически. Для сравнения остальных серверов отключите туннель.");
                return;
            }
            var items = all ? list.Items.Cast<ConnectionRecord>().ToArray() : new[] { list.SelectedItem as ConnectionRecord };
            var blocked = TrafficStorage.Closed(data);
            if (items.Any(c => c != null && blocked.Contains(c.Id)))
                detail.Text = "Профили, остановленные по лимиту, пропущены.";
            items = items.Where(c => c != null && !Expired(c) && !blocked.Contains(c.Id)).ToArray();
            if (items.Length == 0)
                return;
            if (items.Any(c => c.Server.Scheme == "http") && !Prompt.Ask(FindForm(), "Проверка HTTP",
                "Данные входа HTTP передаются до прокси без шифрования.", "Проверить"))
                return;
            var token = stop.Token;
            Enabled = false;
            try
            {
                int i = 0;
                foreach (var c in items)
                {
                    detail.Text = "Проверяем " + (++i) + " из " + items.Length + " · " + c.Name;
                    var reading = await Task.Run(() => ExitReading.Check(c.Server, token), token);
                    if (token.IsCancellationRequested)
                        return;
                    checks[c.Id] = reading;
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
