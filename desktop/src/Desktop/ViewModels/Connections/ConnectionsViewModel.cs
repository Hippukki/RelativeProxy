// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Сведения о сервере и маршрутах, которые на него ссылаются.
/// </summary>
internal sealed partial class ConnectionLine : ObservableObject
{
    /// <summary>
    /// Сохранённая запись текущей ревизии.
    /// </summary>
    internal ConnectionRecord Record { get; }

    /// <summary>
    /// Идентификатор для сохранения выделения при фильтрации.
    /// </summary>
    public string Id => Record.Id;

    /// <summary>
    /// Безопасная подпись.
    /// </summary>
    public string Name => Record.Name;

    /// <summary>
    /// Код атласа.
    /// </summary>
    public string Code => Record.Country;

    /// <summary>
    /// Страна, если её удалось определить.
    /// </summary>
    public string Country => Countries.Name(Code) ?? Source;

    /// <summary>
    /// Протокол с транспортом.
    /// </summary>
    public string Protocol => Record.Server.Description;

    /// <summary>
    /// Группы, использующие профиль прямо или через набор.
    /// </summary>
    public string Groups
    {
        get
        {
            string value = string.Join(", ", ConnectionActions.Affected(snapshot, [Record.Id]).Select(g => g.Name));
            return value.Length == 0 ? "Нет групп" : value;
        }
    }

    /// <summary>
    /// Группы нужны только для открытой строки, включая фильтрацию больших подписок.
    /// </summary>
    private readonly ClientSettings snapshot;

    /// <summary>
    /// Название раздела.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Вывести заголовок перед первой записью источника.
    /// </summary>
    public bool First { get; }

    /// <summary>
    /// Отметка избранного.
    /// </summary>
    public bool Favorite => Record.Favorite;

    /// <summary>
    /// Перейти к действиям поставщика или ручному профилю.
    /// </summary>
    public string EditLabel => Record.Manual ? "Изменить профиль" : "Настроить подписку";

    /// <summary>
    /// Изменить только отметку, не переключая подключение.
    /// </summary>
    public ICommand Star { get; }

    /// <summary>
    /// Открыть источник из заголовка.
    /// </summary>
    public ICommand Configure { get; }

    /// <summary>
    /// Актуальная задержка или состояние проверки.
    /// </summary>
    [ObservableProperty] private string status;

    /// <summary>
    /// Доступность измерения.
    /// </summary>
    [ObservableProperty] private bool available;

    /// <summary>
    /// Адрес проверенного выхода.
    /// </summary>
    [ObservableProperty] private string address;

    /// <summary>
    /// Подробный результат с отметкой времени.
    /// </summary>
    public string Measurement => Expired ? Status : RouteText.Reading(LastReading);

    /// <summary>
    /// Тот же замер, что и у подписи в списке. Данные карточки формируются при открытии.
    /// </summary>
    internal ExitReading LastReading { get; private set; }

    /// <summary>
    /// Запрет показывать прошлые результаты после истечения подписки.
    /// </summary>
    internal bool Expired { get; private set; }

    /// <summary>
    /// Собрать подписи строки без чтения хранилища.
    /// </summary>
    /// <param name="data">Снимок для списка.</param>
    /// <param name="item">Подключение.</param>
    /// <param name="source">Название раздела.</param>
    /// <param name="first">Первая строка раздела.</param>
    /// <param name="star">Управление избранным.</param>
    /// <param name="configure">Переход к подписке.</param>
    public ConnectionLine(ClientSettings data, ConnectionRecord item, string source, bool first, ICommand star, ICommand configure)
    {
        Record = item;
        Source = source;
        First = first;
        Star = star;
        Configure = configure;
        snapshot = data;
    }

    /// <summary>
    /// Применить показание только к тому серверу, для которого оно получено.
    /// </summary>
    /// <param name="reading">Последний ответ.</param>
    /// <param name="expired">Срок источника истёк.</param>
    public void Update(ExitReading reading, bool expired)
    {
        if (expired) reading = null;
        bool changed = LastReading != reading || Expired != expired;
        LastReading = reading;
        Expired = expired;
        Available = reading?.Available == true;
        Status = expired ? "Истёк доступ" : reading == null ? "Не проверено" :
            Available ? reading.Milliseconds + " мс" : "Нет ответа";
        Address = Available ? reading.Exit?.Address ?? "—" : "—";
        if (changed) OnPropertyChanged(nameof(Measurement));
    }
}

/// <summary>
/// Управление подключениями, просмотр связанных маршрутов и измерение задержки.
/// </summary>
internal sealed partial class ConnectionsViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Общее состояние и команды.
    /// </summary>
    public MainViewModel Client { get; }

    /// <summary>
    /// Данные выбранной ревизии.
    /// </summary>
    private ClientSettings Data => Client.Settings;

    /// <summary>
    /// Владелец панелей.
    /// </summary>
    private SheetHost Host => Client.Sheets;

    /// <summary>
    /// Отмена проверки при навигации.
    /// </summary>
    private readonly CancellationTokenSource stop = new();

    /// <summary>
    /// Внесессионные замеры связаны с реквизитами, а не только с ключом.
    /// </summary>
    private readonly Dictionary<string, (ServerSpec Server, ExitReading Reading)> checks = new();

    /// <summary>
    /// Снимок реально запущенных серверов.
    /// </summary>
    private readonly Dictionary<string, ServerSpec> live;

    /// <summary>
    /// Доступ к строке измерения без повторного обхода всей подписки.
    /// </summary>
    private Dictionary<string, ConnectionLine> byId = new();

    /// <summary>
    /// Фильтр по названию, стране и источнику.
    /// </summary>
    [ObservableProperty] private string query = "";

    /// <summary>
    /// Показывать только избранные записи.
    /// </summary>
    [ObservableProperty] private bool favorites;

    /// <summary>
    /// Отфильтрованные подключения.
    /// </summary>
    [ObservableProperty] private ConnectionLine[] rows = [];

    /// <summary>
    /// Выделение списка без изменения настроек.
    /// </summary>
    [ObservableProperty] private ConnectionLine current;

    /// <summary>
    /// Результат поиска, состояние измерения или пояснение о сеансе.
    /// </summary>
    [ObservableProperty] private string message;

    /// <summary>
    /// Предупреждение о применении после переподключения.
    /// </summary>
    public bool Running => live != null;

    /// <summary>
    /// Индикатор ручной проверки.
    /// </summary>
    [ObservableProperty] private bool measuring;

    /// <summary>
    /// Подготовить список подключений для просмотра и проверки.
    /// </summary>
    /// <param name="owner">Клиент.</param>
    public ConnectionsViewModel(MainViewModel owner)
    {
        Client = owner;
        live = owner.Running?.Connections.ToDictionary(item => item.Id, item => item.Server);
        Refresh();
    }

    /// <summary>
    /// Обновить выдачу по мере ввода.
    /// </summary>
    /// <param name="value">Фильтр.</param>
    partial void OnQueryChanged(string value) => Refresh();

    /// <summary>
    /// Включить или отключить фильтр звёзд.
    /// </summary>
    [RelayCommand]
    private void ToggleFavorites()
    {
        Favorites = !Favorites;
        Refresh();
    }

    /// <summary>
    /// Не переносить старое измерение на сервер после редактирования или обновления подписки.
    /// </summary>
    /// <param name="item">Проверяемая запись.</param>
    /// <returns>Актуальный результат либо отсутствие данных.</returns>
    private ExitReading Reading(ConnectionRecord item)
    {
        if (live != null)
            return live.TryGetValue(item.Id, out var server) && item.Server.SameConnection(server)
                ? Client.Checks.GetValueOrDefault(item.Id) : null;
        return checks.TryGetValue(item.Id, out var result) && result.Server.SameConnection(item.Server) ? result.Reading : null;
    }

    /// <summary>
    /// Обновить показания без потери фокуса и прокрутки.
    /// </summary>
    /// <param name="id">Пришедшее измерение либо null для массового сброса.</param>
    public void UpdateChecks(string id = null)
    {
        if (id != null)
        {
            if (byId.TryGetValue(id, out var item))
            {
                var source = Data.Subscriptions.Find(s => s.Id == item.Record.Source);
                item.Update(Reading(item.Record), source?.Expired(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) == true);
            }
            return;
        }
        var expired = Expired();
        foreach (var row in Rows)
            row.Update(Reading(row.Record), row.Record.Source != null && expired.Contains(row.Record.Source));
    }

    /// <summary>
    /// Получить набор недоступных подписок один раз для всех строк.
    /// </summary>
    /// <returns>Ключи просроченных провайдеров.</returns>
    private HashSet<string> Expired()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Data.Subscriptions.Where(s => s.Expired(now)).Select(s => s.Id).ToHashSet();
    }

    /// <summary>
    /// Группировать по подписке, затем по избранному и результатам сравнения.
    /// </summary>
    public void Refresh()
    {
        string previous = Current?.Id;
        string query = Query.Trim();
        var sources = Data.Subscriptions.ToDictionary(s => s.Id);
        var next = new List<ConnectionLine>();
        foreach (var record in Data.Connections.Where(r => !Favorites || r.Favorite)
            .OrderBy(c => c.Source != null).ThenBy(c => c.Source).ThenByDescending(c => c.Favorite)
            .ThenBy(c => !Running && Reading(c) is { Available: true } r ? r.Milliseconds : int.MaxValue))
        {
            var subscription = record.Source == null ? null : sources.GetValueOrDefault(record.Source);
            string source = subscription?.Name ?? "Свои подключения";
            if (query.Length > 0)
            {
                string text = $"{record.Name} {source} {record.Country} {Countries.Name(record.Country)} {record.Server.Description}";
                if (!text.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            }
            bool first = next.Count == 0 || next[^1].Record.Source != record.Source;
            next.Add(new ConnectionLine(Data, record, source, first,
                Host.Command(() => Favorite(record)), subscription == null || !first ? null : Host.Command(() => Subscription(subscription))));
        }
        Rows = next.ToArray();
        byId = Rows.ToDictionary(item => item.Id);
        Current = Rows.FirstOrDefault(row => row.Id == previous) ?? Rows.FirstOrDefault();
        Message = Rows.Length > 0 ? "" : Data.Connections.Count == 0 ?
            "Здесь будут ваши подключения. Нажмите «Добавить», чтобы вставить ссылку подписки или создать HTTP/HTTPS-прокси." :
            "Совпадений нет. Измените поиск или фильтр избранного.";
        UpdateChecks();
    }

    /// <summary>
    /// Создать профиль, подписку или показать перенос.
    /// </summary>
    /// <returns>Завершение выбора способа.</returns>
    public Task Add()
    {
        var form = new SheetViewModel("Добавить подключение", "Закрыть") { ShowCancel = false };
        void Method(string label, string icon, string detail, string tone, Func<Task> open)
            => form.Add(Host.Action(label, icon, () => { Host.Close(form); return open(); }, detail, tone));
        Method("По ссылке подписки", "Layers", "Несколько серверов от поставщика", "Sky", () => Subscription(null));
        Method("Прокси вручную", "Server", "HTTP или HTTPS", "Gold", () => new ProfileEditor(Client, null).Show());
        Method("Перенос на Android", "QrCode", "Профили и правила по QR", "Mint", Client.Transfer);
        return Host.Open(form);
    }

    /// <summary>
    /// Открыть все источники и операции обновления.
    /// </summary>
    /// <returns>Закрытие списка подписок.</returns>
    [RelayCommand]
    internal async Task Sources()
    {
        var form = new SheetViewModel("Подписки", "Готово", true) { ShowCancel = false };
        form.Add(Host.Action("Добавить подписку", "Plus", () => { Host.Close(form); return Subscription(null); }));
        foreach (var source in Data.Subscriptions)
        {
            form.Heading(source.Name);
            SubscriptionEditor.AddSummary(form, source);
            form.Note(source.Auto ? "Автообновление включено" : "Автообновление отключено");
            form.Add(Host.Action("Обновить и настроить", "RefreshCw", () => { Host.Close(form); return Subscription(source); }));
            form.Add(Host.Action("Удалить источник", "Trash2", async () =>
            {
                if (await RemoveSource(source))
                    Host.Close(form);
            }, tone: "Rose"));
        }
        await Host.Open(form);
    }

    /// <summary>
    /// Создать или обновить источник.
    /// </summary>
    /// <param name="source">Подписка для редактирования.</param>
    /// <returns>Завершение редактирования.</returns>
    private Task Subscription(SubscriptionRecord source) => Host.Open(new SubscriptionEditor(Client, source).Sheet);

    /// <summary>
    /// Изменить звезду без обновления сетевого процесса.
    /// </summary>
    /// <param name="item">Подключение.</param>
    /// <returns>Завершение изменения отметки.</returns>
    private Task Favorite(ConnectionRecord item) => Client.SetFavorite(item.Id, !item.Favorite);

    /// <summary>
    /// Изменить отметку текущей строки с клавиатуры.
    /// </summary>
    /// <returns>Завершение переключения избранного.</returns>
    [RelayCommand]
    private Task Star() => Current?.Star is IAsyncRelayCommand command ? command.ExecuteAsync(null) : Task.CompletedTask;

    /// <summary>
    /// Открыть редактор маршрута с предложенным сервером. Назначение меняется только после подтверждения.
    /// </summary>
    /// <returns>Завершение редактирования или отмена выбора маршрута.</returns>
    [RelayCommand]
    internal async Task Assign()
    {
        if (Current == null) return;
        var item = Current.Record;
        if (Expired().Contains(item.Source))
        {
            Client.Warn("Срок действия подписки истёк. Сначала обновите её.");
            return;
        }

        var snapshot = Data;
        var groups = snapshot.Groups.Where(group => !group.AlwaysDirect).Prepend(snapshot.Rest).ToArray();
        var sheet = new SheetViewModel("Назначить группе", "Продолжить");
        sheet.Heading(RouteText.Profile(Data, item));
        var choice = sheet.Add(new ChoiceField("Группа", groups.Select(group => group.Name)
            .Append("Новая группа…").ToArray(), -1));
        sheet.CanApply = false;
        choice.Changed = () => sheet.CanApply = choice.Index >= 0;
        if (!await Host.Open(sheet)) return;
        if (snapshot != Data || Client.Saving)
        {
            Client.Warn("Настройки изменились. Откройте список групп заново.");
            return;
        }
        Client.Navigate(DesktopPage.Routes);
        if (Client.Page is RoutesViewModel routes)
            await routes.Edit(groups.ElementAtOrDefault(choice.Index), item.Id);
    }

    /// <summary>
    /// Открыть источник выбранной строки.
    /// </summary>
    /// <returns>Завершение работы с источником.</returns>
    [RelayCommand]
    internal Task Edit()
    {
        if (Current == null)
            return Task.CompletedTask;
        var item = Current.Record;
        return item.Manual ? new ProfileEditor(Client, item).Show() :
            Subscription(Data.Subscriptions.Single(s => s.Id == item.Source));
    }

    /// <summary>
    /// Показать полную подпись, внешнее измерение и связи с правилами.
    /// </summary>
    /// <returns>Закрытие просмотра.</returns>
    [RelayCommand]
    private async Task Details()
    {
        var item = Current;
        if (item == null) return;

        bool proxy = item.Record.Server.IsProxy;
        string type = proxy ? "Прокси" : "VPN";
        string subtitle = type + (item.Record.Manual ? " · Свой профиль" : $" по подписке «{item.Source}»");
        var sheet = SheetViewModel.Details(item.Name, subtitle, proxy ? "Server" : "ShieldCheck",
            proxy ? "Gold" : "Sky", item.EditLabel);
        var check = new CheckItem(item.LastReading, Host, item.Expired);
        sheet.Add(check);
        sheet.Add(new FactItem("Протокол", item.Protocol));
        if (item.Code != check.Code && Countries.Name(item.Code) is { } country)
            sheet.Add(new FactItem("Страна профиля", country));
        sheet.Add(new FactItem("Группы", item.Groups));
        if (await Host.Open(sheet) && Current?.Id == item.Id)
            await Edit();
    }

    /// <summary>
    /// Предоставить одинаковый набор действий меню строки и кнопке «Ещё».
    /// </summary>
    /// <returns>Закрытие меню.</returns>
    [RelayCommand]
    internal Task More()
    {
        if (Current == null)
            return Task.CompletedTask;
        var form = new SheetViewModel(Current.Name, "Закрыть") { ShowCancel = false };
        void AddAction(string label, string icon, Func<Task> run, string tone = "Mint")
            => form.Add(Host.Action(label, icon, () => { Host.Close(form); return run(); }, tone: tone));
        AddAction("Назначить группе", "Shuffle", Assign);
        AddAction("Проверить задержку", "Activity", Check);
        AddAction("Сведения", "Info", Details);
        AddAction(Current.Favorite ? "Убрать из избранного" : "В избранное", "Star",
            Star, "Gold");
        if (Current.Record.Manual)
            AddAction("Удалить", "Trash2", Remove, "Rose");
        else
            AddAction("Управление подписками", "Layers", Sources);
        return Host.Open(form);
    }

    /// <summary>
    /// Удалить подписку, приостановив зависимые группы.
    /// </summary>
    /// <param name="source">Выбранный источник.</param>
    /// <returns>Пользователь подтвердил удаление.</returns>
    private async Task<bool> RemoveSource(SubscriptionRecord source)
    {
        var ids = Data.Connections.Where(c => c.Source == source.Id).Select(c => c.Id).ToArray();
        var affected = ConnectionActions.Affected(Data, ids).Select(group => group.Name).ToArray();
        string message = "Будут удалены серверы «" + source.Name + "» (" + ids.Length + ")." +
            (affected.Length == 0 ? "" : " Будут приостановлены группы «" + string.Join("», «", affected) + "».");
        if (!await Host.Ask("Удалить подписку?", message, "Удалить"))
            return false;
        await Client.EditAsync(next =>
        {
            ConnectionActions.Apply(next, ids.ToDictionary(id => id, _ => (string)null));
            next.Subscriptions.RemoveAll(s => s.Id == source.Id);
        });
        return true;
    }

    /// <summary>
    /// Предложить замену назначений перед удалением ручного профиля.
    /// </summary>
    /// <returns>Завершение выбора.</returns>
    private Task Remove()
    {
        var item = Current.Record;
        var affected = ConnectionActions.Affected(Data, [item.Id]).Select(group => group.Name).ToArray();
        var available = ServerPoolEditor.Eligible(Data).Where(other => other.Id != item.Id).ToArray();
        var form = new SheetViewModel("Удалить подключение?", "Удалить");
        form.Note("Профиль «" + item.Name + "» будет удалён.", "Gold");
        form.Note(affected.Length == 0 ? "Связанных групп нет." : "Затронуты группы «" + string.Join("», «", affected) + "».");
        var replace = form.Add(new ChoiceField("Что делать с назначениями", available.Select(c => RouteText.Profile(Data, c))
            .Prepend("Приостановить группы").ToArray()));
        form.Note("Замена платным профилем может изменить расход и видимый IP.");
        form.Submit = async () =>
        {
            string replacement = replace.Index > 0 ? available[replace.Index - 1].Id : null;
            await Client.EditAsync(next => ConnectionActions.Remove(next, item.Id, replacement));
            return true;
        };
        return Host.Open(form);
    }

    /// <summary>
    /// Проверить только выбранный выход.
    /// </summary>
    /// <returns>Окончание измерения.</returns>
    [RelayCommand]
    private Task Check() => Measure(false);

    /// <summary>
    /// Проверить и отсортировать отфильтрованные подключения.
    /// </summary>
    /// <returns>Окончание серии измерений.</returns>
    [RelayCommand]
    private Task Compare() => Measure(true);

    /// <summary>
    /// Пропустить исчерпанные пакеты и не выполнять внешние замеры при работающем туннеле.
    /// </summary>
    /// <param name="all">Проверить весь список.</param>
    /// <returns>Окончание измерений или отмена при навигации.</returns>
    private async Task Measure(bool all)
    {
        if (Measuring || Current == null)
            return;
        if (Running)
        {
            UpdateChecks();
            await Host.Tell("Проверка внутри туннеля", "Выходы работающих групп проверяются автоматически. Для сравнения остальных серверов отключите туннель.");
            return;
        }
        var token = stop.Token;
        try
        {
            Measuring = true;
            var source = Data;
            var candidates = all ? Rows : [Current];
            var blocked = await Task.Run(() => Client.Archive.Closed(source), token);
            if (token.IsCancellationRequested || source != Data || Running)
                return;
            var expired = Expired();
            var items = candidates.Where(c => !blocked.Contains(c.Id) && !expired.Contains(c.Record.Source)).ToArray();
            if (!await HttpWarning.Confirm(Client, items.Select(c => c.Record), "Проверить"))
                return;
            int done = 0;
            foreach (var row in items)
            {
                if (source != Data || Running)
                    return;
                var server = row.Record.Server;
                Message = "Проверяем " + (++done) + " из " + items.Length + " · " + row.Name;
                var reading = await Task.Run(() => ExitReading.Check(server, token), token);
                token.ThrowIfCancellationRequested();
                checks[row.Id] = (server, reading);
                row.Update(reading, false);
            }
            Refresh();
            if (items.Length < candidates.Length)
                Message = "Профили с истёкшей подпиской или остановленные по лимиту пропущены.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Message = DisplayError.SafeMessage(ex); }
        finally { Measuring = false; }
    }

    /// <summary>
    /// Остановить серию измерений при смене страницы.
    /// </summary>
    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }
}
