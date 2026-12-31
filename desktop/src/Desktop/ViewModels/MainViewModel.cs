// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy
{
    /// <summary>
    /// Сеанс приложения, команды навигации и состояние, общее для страниц и трея.
    /// </summary>
    internal sealed partial class MainViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Журнал приложения.
        /// </summary>
        readonly Journal journal;

        /// <summary>
        /// Сеанс и подтверждённые сетевые данные, общие для всех экранов.
        /// </summary>
        internal ConnectionService Connection { get; }

        /// <summary>
        /// Не повторять одно и то же сообщение об оставшейся записи при смене экранов.
        /// </summary>
        bool cleanupReported;

        /// <summary>
        /// Запись настроек и учётных данных как одной операции.
        /// </summary>
        readonly SettingsStore store;

        /// <summary>
        /// Связь с расширением текущего пользователя.
        /// </summary>
        readonly ChromeRegion region;

        /// <summary>
        /// Переход из Chrome в поток интерфейса.
        /// </summary>
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

        /// <summary>
        /// Общая отмена сетевых запросов оболочки.
        /// </summary>
        readonly CancellationTokenSource lifetime = new();

        /// <summary>
        /// Завершение работы с пользовательскими данными.
        /// </summary>
        bool disposed;

        /// <summary>
        /// Хранилище локальной статистики.
        /// </summary>
        internal TrafficArchive Archive => Connection.Archive;

        /// <summary>
        /// Проверенные снимки каталога.
        /// </summary>
        internal CatalogStore Catalog { get; }

        /// <summary>
        /// Чтение локального ключа только для подписок с согласием.
        /// </summary>
        internal Func<byte[]> SubscriptionKey { get; }

        /// <summary>
        /// Одно место показа диалогов во всех разделах.
        /// </summary>
        public SheetHost Sheets { get; } = new();

        /// <summary>
        /// Данные для изменений.
        /// </summary>
        internal ClientSettings Settings => routesUnavailable ? null : settings;

        /// <summary>
        /// Настройки интерфейса и подтверждения только для этого компьютера.
        /// </summary>
        internal DesktopPreferences Local { get; }

        /// <summary>
        /// Фактическая конфигурация ядра, возможно отличная от сохранённой.
        /// </summary>
        internal ClientSettings Running => Connection.Active?.Settings;

        /// <summary>
        /// Результаты измерений активного сеанса.
        /// </summary>
        internal IReadOnlyDictionary<string, ExitReading> Checks => Connection.Checks;

        /// <summary>
        /// Подтверждённые назначения.
        /// </summary>
        internal IReadOnlyDictionary<string, RouteDecision> Decisions => Connection.Decisions;

        /// <summary>
        /// Остановленные лимитами профили.
        /// </summary>
        internal ISet<string> Capped => Connection.Capped;

        /// <summary>
        /// Наличие отложенных изменений.
        /// </summary>
        internal bool Pending => Connection.Pending;

        /// <summary>
        /// Ошибка чтения или записи архива.
        /// </summary>
        internal bool ArchiveFailed => Connection.ArchiveFailed;

        /// <summary>
        /// Текущее содержимое рабочей области.
        /// </summary>
        [ObservableProperty] private object page;

        /// <summary>
        /// Выбранный пункт навигации.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Title))]
        [NotifyPropertyChangedFor(nameof(CanAdd))]
        [NotifyPropertyChangedFor(nameof(CanVerify))]
        private DesktopPage section;

        /// <summary>
        /// Заголовок выбранного раздела.
        /// </summary>
        public string Title => Section switch
        {
            DesktopPage.Connections => "Подключения",
            DesktopPage.Routes => "Маршруты",
            DesktopPage.Traffic => "Трафик",
            _ => "Обзор"
        };

        /// <summary>
        /// Видимость добавления в шапке.
        /// </summary>
        public bool CanAdd => Section is DesktopPage.Connections or DesktopPage.Routes;

        /// <summary>
        /// Видимость проверки маршрута.
        /// </summary>
        public bool CanVerify => Section is DesktopPage.Home or DesktopPage.Routes;

        /// <summary>
        /// Идёт атомарная запись. До её завершения нельзя начать сеанс с прежними данными.
        /// </summary>
        [ObservableProperty] private bool saving;

        /// <summary>
        /// Действие основной кнопки и меню трея.
        /// </summary>
        [ObservableProperty] private string connectionAction;

        /// <summary>
        /// Возможность прерывания даже при ожидании сетевого процесса.
        /// </summary>
        [ObservableProperty] private bool canConnect;

        /// <summary>
        /// Заголовок состояния туннеля.
        /// </summary>
        [ObservableProperty] private string status;

        /// <summary>
        /// Пояснение к состоянию без адресов и паролей.
        /// </summary>
        [ObservableProperty] private string detail;

        /// <summary>
        /// Ошибка или предупреждение открывает диагностику текущего сеанса.
        /// </summary>
        [ObservableProperty] private bool statusWarning;

        /// <summary>
        /// У сообщения есть связанное действие.
        /// </summary>
        [ObservableProperty] private bool hasStatusDetails;

        /// <summary>
        /// Состояние фильтров для боковой панели.
        /// </summary>
        [ObservableProperty] private string guardCaption;

        /// <summary>
        /// Ключ цвета статуса.
        /// </summary>
        [ObservableProperty] private string statusTone;

        /// <summary>
        /// Ключ цвета индикатора защиты.
        /// </summary>
        [ObservableProperty] private string guardTone;

        /// <summary>
        /// Ключ цвета связи с браузером.
        /// </summary>
        [ObservableProperty] private string chromeTone = "Muted";

        /// <summary>
        /// Время работы подтверждённого туннеля.
        /// </summary>
        [ObservableProperty] private string clock;

        /// <summary>
        /// Показывать действие отключения.
        /// </summary>
        [ObservableProperty] private bool connected;

        /// <summary>
        /// Вернуть окно из области уведомлений.
        /// </summary>
        public event Action Activate;

        /// <summary>
        /// Все ресурсы сеанса освобождены, окно можно закрыть.
        /// </summary>
        public event Action ExitReady;

        /// <summary>
        /// Событие, важное при свёрнутом приложении.
        /// </summary>
        public event Action<string, string> Notification;

        /// <summary>
        /// Порог расхода показывается в центре уведомлений даже при открытом клиенте.
        /// </summary>
        public event Action<string> UsageWarning
        {
            add => Connection.UsageWarning += value;
            remove => Connection.UsageWarning -= value;
        }

        /// <summary>
        /// Инициализировать клиент без запуска туннеля.
        /// </summary>
        /// <param name="settingsStore">Хранилище профилей.</param>
        /// <param name="connection">Служба подключения текущего пользователя.</param>
        /// <param name="catalog">Источник обновлений сервисов.</param>
        /// <param name="key">Ключ подписок.</param>
        /// <param name="events">Журнал событий.</param>
        /// <param name="local">Локальные предпочтения текущего пользователя.</param>
        public MainViewModel(SettingsStore settingsStore, ConnectionService connection, CatalogStore catalog, Func<byte[]> key,
            Journal events, DesktopPreferences local = null)
        {
            store = settingsStore;
            Local = local ?? new DesktopPreferences();
            Connection = connection;
            Catalog = catalog;
            SubscriptionKey = key;
            journal = events;
            region = new ChromeRegion(connection, (site, token) =>
                dispatcher.InvokeAsync(() => OpenFromChrome(site), DispatcherPriority.Normal, token).Task,
                (query, token) => dispatcher.InvokeAsync(() => InspectDomains(query, token),
                    DispatcherPriority.Normal, token).Task.Unwrap());
            Connection.StatusChanged += SetStatus;
            Connection.RecoveryChanged += RefreshButtons;
            Connection.RouteChanged += OnRoute;
            Connection.ReadingChanged += OnReading;
            Connection.Ended += OnEnd;
            SetStatus("OFF", "Отключено", "Для подключения Windows запросит права администратора.");
            LoadSettings();
            Navigate(DesktopPage.Home);
        }

        /// <summary>
        /// Подключить системные службы только при обычном запуске клиента.
        /// </summary>
        internal void Start()
        {
            CheckCatalog = true;
            region.RestoreRegistration();
            Connection.CheckPreviousSession();
            RefreshButtons();
        }

        /// <summary>
        /// Обновить данные, которые меняются без нажатий пользователя.
        /// </summary>
        /// <param name="visible">Видимость окна, чтобы не обновлять скрытые графики.</param>
        internal void Tick(bool visible)
        {
            region.Tick();
            ChromeTone = region.Ready ? "Mint" : region.Connected ? "Sky" : "Muted";
            _ = RefreshCatalog();
            _ = CheckSubscriptions();
            if (!visible)
                return;
            UpdateClock();
            RefreshOverview(false);
            (Page as TrafficViewModel)?.Tick();
            if (Sheets.IsOpen || cleanupReported || !store.CleanupFailed)
                return;
            cleanupReported = true;
            journal.Add(EventId.CredentialDeleteFailed);
            Warn("Windows не удалила прежнюю запись входа. Проверьте раздел RelativeProxy/Desktop в диспетчере учётных данных. " +
                "Не удаляйте действующие записи.");
        }

        /// <summary>
        /// Открыть страницу по команде меню.
        /// </summary>
        /// <param name="target">Идентификатор раздела.</param>
        [RelayCommand]
        private void Go(DesktopPage target) => Navigate(target);

        /// <summary>
        /// Сохранить фильтры при повторном нажатии и пересоздать страницу при смене сеанса.
        /// </summary>
        /// <param name="target">Раздел.</param>
        /// <param name="reload">Перечитать данные.</param>
        internal void Navigate(DesktopPage target, bool reload = false)
        {
            if (routesUnavailable && target != DesktopPage.Home)
            {
                RetrySettings();
                if (routesUnavailable)
                    return;
            }
            if (!reload && Section == target && Page != null)
                return;
            try
            {
                object next = target switch
                {
                    DesktopPage.Connections => new ConnectionsViewModel(this),
                    DesktopPage.Routes => new RoutesViewModel(this),
                    DesktopPage.Traffic => new TrafficViewModel(this),
                    _ => new HomeViewModel(this)
                };
                (Page as IDisposable)?.Dispose();
                Section = target;
                Page = next;
                (next as TrafficViewModel)?.Refresh();
                RefreshButtons();
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                Warn(DisplayError.SafeMessage(ex));
            }
        }

        /// <summary>
        /// Открыть редактор объекта текущей страницы.
        /// </summary>
        /// <returns>Окончание добавления.</returns>
        [RelayCommand]
        private async Task Add()
        {
            if (Sheets.IsOpen || Settings == null)
                return;
            if (Page is ConnectionsViewModel servers)
                await servers.Add();
            if (Page is RoutesViewModel routes)
                await routes.Edit(null);
        }

        /// <summary>
        /// Открыть помощник проверки.
        /// </summary>
        /// <returns>Окончание просмотра.</returns>
        [RelayCommand]
        private Task Verify() => VerifyRoute(null);

        /// <summary>
        /// Открыть тот же редактор каталога с любой страницы.
        /// </summary>
        /// <returns>Окончание работы со справочником.</returns>
        internal async Task ShowCatalog()
        {
            if (Settings == null)
                return;
            try
            {
                var routes = Page as RoutesViewModel ?? new RoutesViewModel(this);
                await new CatalogEditor(this, routes).Show();
                RefreshOverview(true);
            }
            catch (Exception ex) { Warn(DisplayError.SafeMessage(ex)); }
        }

        /// <summary>
        /// Показать окно без прерывания текущего редактора или изменения маршрутов.
        /// </summary>
        /// <param name="site">Проверенный домен текущей вкладки либо пустая строка.</param>
        /// <returns>Переход выполнен или окно занято.</returns>
        internal bool OpenFromChrome(string site)
        {
            if (disposed || Connection.Disconnecting)
                return false;
            ShowWindow();
            if (site.Length == 0)
                return true;
            if (Settings == null || !Sheets.IsIdle || Saving || inspector != null)
                return false;
            _ = VerifyRoute(null, site);
            return true;
        }

        /// <summary>
        /// Сравнить фактический маршрут с сохранённым прогнозом.
        /// </summary>
        /// <param name="sample">Выбранная группа или свободный ввод.</param>
        /// <returns>Завершение проверки.</returns>
        /// <param name="chromeSite">Домен вкладки из явного запроса расширения.</param>
        internal async Task VerifyRoute(RouteGroup sample, string chromeSite = null)
        {
            if (Settings == null || inspector != null)
                return;
            try
            {
                inspector = new RouteInspector(this, Connection.Observed);
                string edit = await inspector.Show(sample, chromeSite);
                if (edit != null)
                    await OpenGroup(edit);
            }
            catch (Exception ex) { Warn(DisplayError.SafeMessage(ex)); }
            finally { inspector = null; }
        }

        /// <summary>
        /// Редактировать сохранённую версию группы из обзора или проверки.
        /// </summary>
        /// <param name="id">Идентификатор назначения.</param>
        /// <returns>Завершение редактирования.</returns>
        internal Task OpenGroup(string id)
        {
            Navigate(DesktopPage.Routes);
            return ((RoutesViewModel)Page).Open(id);
        }

        /// <summary>
        /// Применить настройки запуском новой сессии после остановки предыдущей.
        /// </summary>
        /// <returns>Подтверждение остановки.</returns>
        internal async Task Reconnect()
        {
            var current = Connection.Active;
            if (current == null || Connection.Disconnecting || !await Sheets.Ask("Переподключиться?",
                "Текущие соединения прервутся. После остановки туннеля клиент запустится с сохранёнными правилами.", "Переподключить"))
                return;
            Connection.Disconnect(current, AfterDisconnect.Reconnect);
        }

        /// <summary>
        /// Обновить заголовок и состояние защиты.
        /// </summary>
        /// <param name="tag">Код сетевого процесса.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Подробности.</param>
        internal void SetStatus(string tag, string title, string text)
        {
            bool warning = SessionStatus.IsWarningCode(tag);
            bool guarded = Connection.Status.GuardActive;
            UpdateClock();
            Status = title;
            Detail = text?.TrimEnd();
            StatusWarning = warning;
            HasStatusDetails = !string.IsNullOrEmpty(Detail) && (warning || tag == "ONLINE" && Connection.Active != null);
            GuardTone = guarded ? "Mint" : warning ? "Gold" : "Muted";
            GuardCaption = guarded ? "Включена" : warning ? "Проверьте сеть" : "Туннель отключён";
            StatusTone = tag is "HELD" or "UNSAFE" or "ERROR" ? "Rose" : warning ? "Gold" :
                tag == "ONLINE" ? "Mint" : tag == "OFF" ? "Muted" : "Sky";
            if (warning)
                Notification?.Invoke(title, text);
            RefreshButtons();
        }

        /// <summary>
        /// Часы меняют привязку только раз в секунду.
        /// </summary>
        private void UpdateClock()
        {
            Clock = Connection.Elapsed is { } time ? $"  /   {(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}" : "";
        }

        /// <summary>
        /// Согласовать состояние главной кнопки с треем.
        /// </summary>
        private void RefreshButtons()
        {
            Connected = Connection.Active != null;
            CanConnect = !Connection.Disconnecting && (!Connection.Busy || Connected);
            ConnectionAction = Connection.Disconnecting ? "Отключаем…" : Connected ? "Отключить" :
                Connection.NeedsRecovery ? "Восстановить сеть" : routesUnavailable ? "Повторить" :
                settings?.Connections.Count > 0 && !settings.NeedsTunnel ? "Настроить маршруты" : "Подключить";
            RefreshOverview(true);
        }

        /// <summary>
        /// Передать в глобус только подтверждённые выходы.
        /// </summary>
        /// <param name="force">Немедленное обновление после смены состояния.</param>
        private void RefreshOverview(bool force)
        {
            if (Page is not HomeViewModel home)
                return;
            home.Refresh(force, Connection.HasLiveRoutes, Connection.OriginCountry);
        }

        /// <summary>
        /// Показать главное окно.
        /// </summary>
        private void ShowWindow() => Activate?.Invoke();

        /// <summary>
        /// Показать сообщение поверх текущей формы.
        /// </summary>
        /// <param name="message">Безопасный текст ошибки.</param>
        internal void Warn(string message)
        {
            ShowWindow();
            _ = Sheets.Tell("Внимание", message, "Gold");
        }

        /// <summary>
        /// Отменить фоновые операции и завершить обмен с расширением.
        /// </summary>
        public void Dispose()
        {
            disposed = true;
            lifetime.Cancel();
            while (Sheets.IsOpen)
                Sheets.Close(Sheets.Current);
            (Page as IDisposable)?.Dispose();
            Connection.StatusChanged -= SetStatus;
            Connection.RecoveryChanged -= RefreshButtons;
            Connection.RouteChanged -= OnRoute;
            Connection.ReadingChanged -= OnReading;
            Connection.Ended -= OnEnd;
            region.Dispose();
            lifetime.Dispose();
        }
    }
}
