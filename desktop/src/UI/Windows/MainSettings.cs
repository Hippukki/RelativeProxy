// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <remarks>Выбор профиля и изменение маршрутов выполняются до запуска сеанса.</remarks>
    internal sealed partial class MainWindow
    {
        /// <summary>
        /// Сохранённые подключения и назначения текущей версии данных.
        /// </summary>
        ClientSettings settings;

        /// <summary>
        /// Подтверждённые правки для следующего подключения не меняют текущий выход.
        /// </summary>
        bool pendingSettings;

        /// <summary>
        /// Текущий диалог получает подтверждения в том же потоке, что и обзор.
        /// </summary>
        RouteInspector inspector;

        /// <summary>
        /// Следующее время проверки расписания в секундах Unix.
        /// </summary>
        long nextRefresh;

        /// <summary>
        /// Проверка обновлений при запущенном приложении, включая свёрнутое окно.
        /// </summary>
        internal bool CheckCatalog { get; set; }

        /// <summary>
        /// Расписание независимо от подписок.
        /// </summary>
        long nextCatalogCheck;

        /// <summary>
        /// Проверяет срок вне UI, чтобы не задерживать старт или запуск туннеля.
        /// </summary>
        async void RefreshCatalog()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!CheckCatalog || now < nextCatalogCheck || routesUnavailable)
                return;
            nextCatalogCheck = now + 60;
            try
            {
                bool changed = await Task.Run(() => CatalogStore.Local.Check(now, false));
                if (changed && !IsDisposed && Enabled && page == overview)
                    RefreshOverview(true);
            }
            catch (Exception) { if (!IsDisposed) nextCatalogCheck = now + 3600; }
        }

        /// <summary>
        /// Защита от параллельного запуска автоматических обновлений.
        /// </summary>
        bool refreshing;

        /// <summary>
        /// При ошибке чтения не разрешать запись поверх прежних данных.
        /// </summary>
        bool routesUnavailable;

        /// <summary>
        /// Список ручных профилей для быстрого выбора в трее.
        /// </summary>
        readonly ToolStripMenuItem trayProfiles;

        /// <summary>
        /// Загрузить проверенные настройки либо предложить повтор при ошибке хранилища.
        /// </summary>
        void LoadSettings()
        {
            try
            {
                settings = UserSettings.Load();
                routesUnavailable = false;
            }
            catch
            {
                routesUnavailable = true;
                journal.Add(EventId.SettingsUnavailable);
                SetStatus("ERROR", "Настройки недоступны", "Проверьте хранилище Windows. Данные не перезаписаны. Нажмите «Повторить».");
            }
        }

        /// <summary>
        /// Сменить активный ручной профиль из меню в трее.
        /// </summary>
        /// <param name="slot">Выбранная ячейка ручного профиля.</param>
        void SelectProfile(ProfileSlot slot)
        {
            if (isBusy || !Enabled || routesUnavailable)
                return;
            try
            {
                UserSettings.Select(slot);
                LoadSettings();
                Navigate(DesktopPage.Home);
                if (!needsRecovery && !routesUnavailable)
                    SetStatus("OFF", "Профиль выбран", slot.Name + "  ·  Нажмите «Подключить» для запуска туннеля.");
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Открыть доступные подключения.
        /// </summary>
        void ShowProfiles() => Navigate(DesktopPage.Connections);

        /// <summary>
        /// Открыть сохранённые правила и исключения.
        /// </summary>
        void ShowRoutes() => Navigate(DesktopPage.Routes);

        /// <summary>
        /// Открыть расход и лимиты.
        /// </summary>
        /// <param name="period">Профиль и границы выбранного пакета.</param>
        void ShowTraffic(TrafficPeriod period)
        {
            Navigate(DesktopPage.Traffic);
            if (page is TrafficPage statistics)
                statistics.ShowPeriod(period);
        }

        /// <summary>
        /// Вызвать действие открытого раздела с учётом фоновой проверки подключений.
        /// </summary>
        void AddItem()
        {
            if (page == null || !page.Enabled || routesUnavailable)
                return;
            try
            { page.AddItem?.Invoke(); }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Открыть раздел, освобождая отменяемые проверки предыдущего списка.
        /// </summary>
        /// <param name="target">Нужный раздел окна.</param>
        /// <param name="reload">Пересоздать страницу при изменении состояния сеанса.</param>
        void Navigate(DesktopPage target, bool reload = false)
        {
            if (routesUnavailable && target != DesktopPage.Home)
            {
                RetrySettings();
                if (routesUnavailable)
                    return;
            }
            if (!reload && section == target && page != null)
            {
                RefreshButtons();
                return;
            }
            SuspendLayout();
            try
            {
                var next = CreatePage(target);
                if (page != overview)
                    page?.Dispose();
                section = target;
                page = next;
                if (page != overview)
                {
                    page.TabIndex = 7;
                    Controls.Add(page);
                }
                create.Visible = page.AddItem != null;
                verify.Visible = section == DesktopPage.Home || section == DesktopPage.Routes;
                banner.Visible = connect.Visible = overview.Visible = page == overview;
                for (int index = 0; index < navigation.Length; index++)
                    navigation[index].Style = index == (int)target ? Surface.ChoiceOn : Surface.Bare;
                RefreshButtons();
                if (page == overview)
                    connect.Focus();
                else
                    page.SelectNextControl(null, true, true, true, false);
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                Warn(Session.SafeMessage(ex));
            }
            finally { ResumeLayout(true); }
        }

        /// <summary>
        /// Сопоставлять сохранённые профили с узлами сеанса, даже когда редактор оставил прежний ключ.
        /// </summary>
        /// <returns>Поиск текущего замера без переноса результата на изменённый сервер.</returns>
        Func<ConnectionRecord, ExitReading> SessionReadings()
        {
            var servers = runningSettings.Connections.ToDictionary(record => record.Id, record => record.Server);
            return record =>
            {
                if (!servers.TryGetValue(record.Id, out var server) || !record.Server.SameConnection(server))
                    return null;
                return checks.TryGetValue(record.Id, out var reading) ? reading : null;
            };
        }

        /// <summary>
        /// Подготовить новый раздел до освобождения прежнего на случай ошибки загрузки.
        /// </summary>
        /// <param name="target">Выбранный пункт меню.</param>
        /// <returns>Новая страница либо существующий обзор.</returns>
        PageColumn CreatePage(DesktopPage target)
        {
            bool connected = session != null;
            switch (target)
            {
                case DesktopPage.Connections:
                    return new ConnectionsPage(scale, OnSettingsSaved, () => Navigate(DesktopPage.Home),
                        ConnectLogin, connected ? SessionReadings() : null);
                case DesktopPage.Routes:
                    return new RoutesPage(scale, settings, runningSettings, decisions, VerifyRoute, OnSettingsSaved);
                case DesktopPage.Traffic:
                    return new TrafficPage(scale, settings, runningSettings, OnSettingsSaved);
                default:
                    return overview;
            }
        }

        /// <summary>
        /// Повторно прочитать настройки без сброса файла.
        /// </summary>
        void RetrySettings()
        {
            LoadSettings();
            if (!routesUnavailable && !needsRecovery)
                SetStatus("OFF", "Отключено", "Настройки доступны. Нажмите «Подключить» для запуска.");
            RefreshButtons();
        }

        /// <summary>
        /// Показать прогноз по действующим правилам и последнее наблюдение.
        /// </summary>
        void Verify() => VerifyRoute(null);

        /// <summary>
        /// Для обеих команд использовать один действующий снимок. Сохранённое правило задаёт только пример ввода.
        /// </summary>
        /// <param name="sample">Группа редактора либо отсутствие начального условия для Ctrl+K.</param>
        void VerifyRoute(RouteGroup sample)
        {
            if (routesUnavailable || settings == null)
                return;
            try
            {
                using (var dialog = new RouteInspector(runningSettings ?? settings, sample, session != null,
                    checks, decisions, observed, pendingSettings ? settings : null))
                {
                    inspector = dialog;
                    try
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK)
                            return;
                    }
                    finally { inspector = null; }
                    if (dialog.Selected != null)
                        OpenGroup(dialog.Selected.Id);
                }
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Найти сохранённую группу по ключу из активной конфигурации.
        /// </summary>
        /// <param name="id">Внутренний идентификатор профиля.</param>
        void OpenGroup(string id)
        {
            ShowRoutes();
            if (page is RoutesPage routes)
                routes.Open(id);
        }

        /// <summary>
        /// Принять новую ревизию, сохранив работающий сеанс до переподключения.
        /// </summary>
        /// <param name="data">Проверенный снимок настроек.</param>
        void OnSettingsSaved(ClientSettings data)
        {
            settings = data;
            pendingSettings = session != null;
            if (!pendingSettings && !needsRecovery)
                SetStatus("OFF", "Отключено", data.Active == null ? "Правила сохранены. Сейчас работает обычная сеть." :
                    "Выбран профиль «" + data.Active.Name + "». Сейчас работает обычная сеть.");
            RefreshButtons();
        }

        /// <summary>
        /// Согласовать доступность действий с состоянием сессии и хранилища.
        /// </summary>
        void RefreshNavigation()
        {
            trayProfiles.Enabled = !isBusy && !routesUnavailable;
            create.Enabled = settings != null && !routesUnavailable;
            verify.Enabled = settings != null && !routesUnavailable;
            RefreshOverview(true);
        }

        /// <summary>
        /// Обновить наблюдения только на видимом обзоре.
        /// </summary>
        /// <param name="force">Обновить сразу, без ожидания таймера.</param>
        void RefreshOverview(bool force = false)
        {
            if (section != DesktopPage.Home || !force && !Visible)
                return;
            banner.RefreshClock();
            bool active = session != null && runningSettings != null && !isDisconnecting &&
                (connection.Code == "ONLINE" || connection.Code == "PARTIAL" || connection.Code == "STARTING");
            banner.SetExits(active ? runningSettings : null, decisions.Values, checks, capped, originCountry);
            overview.UpdateState(routesUnavailable ? null : runningSettings ?? settings, checks, decisions, capped,
                pendingSettings, trafficUnavailable, session != null, force);
        }

        /// <summary>
        /// Обновлять подтверждённые источники в фоне при свободном интерфейсе.
        /// Не применять устаревшие ответы после редактирования или запуска сессии.
        /// </summary>
        async void CheckSubscriptions()
        {
            if (refreshing || section != DesktopPage.Home || settings == null || isBusy || !Enabled || routesUnavailable)
                return;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now < nextRefresh)
                return;
            nextRefresh = now + 60;
            refreshing = true;
            try
            {
                foreach (var source in settings.Subscriptions.Where(source => SubscriptionClient.Due(source, now)).ToArray())
                {
                    var previous = settings;
                    ClientSettings next;
                    try
                    {
                        var preview = await Task.Run(() =>
                            SubscriptionClient.Check(source, UserSettings.SubscriptionKey, CancellationToken.None));
                        var change = new SubscriptionChange(previous, source, preview, now);
                        next = change.Next;
                    }
                    catch (Exception ex)
                    {
                        next = SubscriptionChange.Failure(previous, source.Id, ex is DisplayError ?
                            ex.Message : "Обновление не удалось. Повторите проверку позже.", now);
                    }
                    if (IsDisposed || !Enabled || isBusy || section != DesktopPage.Home || settings != previous)
                        return;
                    UserSettings.Save(next);
                    settings = next;
                    var updated = next.Subscriptions.Single(subscription => subscription.Id == source.Id);
                    journal.Add(updated.LastSuccess == now ? EventId.SubscriptionUpdated : EventId.SubscriptionFailed);
                    RefreshButtons();
                    Invalidate();
                }
            }
            catch (Exception) { if (!IsDisposed) journal.Add(EventId.SubscriptionFailed); }
            finally { refreshing = false; }
        }

        /// <summary>
        /// Обновить список профилей в трее.
        /// </summary>
        void FillProfiles()
        {
            while (trayProfiles.DropDownItems.Count > 0)
            {
                var old = trayProfiles.DropDownItems[0];
                trayProfiles.DropDownItems.RemoveAt(0);
                old.Dispose();
            }
            try
            {
                foreach (var entry in UserSettings.List())
                {
                    var option = new ToolStripMenuItem(entry.Name.Replace("&", "&&"))
                    {
                        Checked = entry.Id == settings?.Active?.Slot,
                        BackColor = Theme.Box,
                        ForeColor = Theme.Text
                    };
                    option.Click += (sender, args) => SelectProfile(entry);
                    trayProfiles.DropDownItems.Add(option);
                }
            }
            catch { journal.Add(EventId.CredentialReadFailed); }
            var manage = new ToolStripMenuItem("Управление профилями…") { BackColor = Theme.Box, ForeColor = Theme.Mint };
            manage.Click += (sender, args) =>
            {
                ShowWindow();
                if (Enabled)
                    ShowProfiles();
            };
            trayProfiles.DropDownItems.Add(manage);
        }

        /// <summary>
        /// Сохранить только профиль, для которого ядро подтвердило выход в интернет.
        /// </summary>
        void SaveLogin()
        {
            saveLoginOnSuccess = false;
            try
            {
                // Хранилище присваивает новую ревизию. Сетевой процесс продолжает присылать исходную.
                var saved = runningSettings.Copy();
                UserSettings.Save(saved);
                settings = saved;
                if (page != overview)
                    Navigate(section, true);
                else
                    RefreshButtons();
            }
            catch
            {
                journal.Add(EventId.CredentialSaveFailed);
                Warn("Вход выполнен. Windows не удалось сохранить данные.");
            }
        }

    }
}
