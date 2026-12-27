// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Настройки хранятся отдельно от снимка, с которым запущен рабочий процесс.</remarks>
    internal sealed partial class MainViewModel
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
        /// <returns>Завершение проверки выпуска.</returns>
        async Task RefreshCatalog()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!CheckCatalog || now < nextCatalogCheck || routesUnavailable)
                return;
            nextCatalogCheck = now + 60;
            try
            {
                bool changed = await Task.Run(() => Catalog.Check(now, false));
                if (changed && !disposed && Sheets.IsIdle && Section == DesktopPage.Home)
                    RefreshOverview(true);
            }
            catch (Exception) { if (!disposed) nextCatalogCheck = now + 3600; }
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
        /// Загрузить проверенные настройки либо предложить повтор при ошибке хранилища.
        /// </summary>
        void LoadSettings()
        {
            try
            {
                settings = store.Load();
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
        /// Предупредить о блокировке, оставшейся после предыдущего сеанса.
        /// </summary>
        void CheckPreviousSession()
        {
            try
            {
                if (Guard.Installed())
                {
                    journal.Add(EventId.ExistingBlock);
                    needsRecovery = true;
                    SetStatus("RECOVER", "Обнаружена блокировка", "Если туннель запущен в другом сеансе, отключите его там. " +
                        "После сбоя нажмите «Восстановить сеть».");
                }
            }
            catch { /* Сетевой процесс повторит проверку WFP с правами администратора. */ }
        }

        /// <summary>
        /// Обновлять подтверждённые источники в фоне при свободном интерфейсе.
        /// Не применять устаревшие ответы после редактирования или запуска сессии.
        /// </summary>
        /// <returns>Завершение текущей серии обновлений.</returns>
        async Task CheckSubscriptions()
        {
            if (refreshing || Section != DesktopPage.Home || settings == null || isBusy || Sheets.IsOpen || routesUnavailable)
                return;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now < nextRefresh)
                return;
            nextRefresh = now + 60;
            refreshing = true;
            try
            {
                foreach (var source in settings.Subscriptions.Where(source => SubscriptionPolicy.Due(source, now)).ToArray())
                {
                    var previous = settings;
                    ClientSettings next;
                    try
                    {
                        var preview = await Task.Run(() =>
                            SubscriptionClient.Check(source, SubscriptionKey, lifetime.Token));
                        var change = new SubscriptionChange(previous, source, preview, now);
                        next = change.Next;
                    }
                    catch (Exception ex)
                    {
                        next = SubscriptionChange.Failure(previous, source.Id, ex is DisplayError ?
                            ex.Message : "Обновление не удалось. Повторите проверку позже.", now);
                    }
                    if (disposed || Sheets.IsOpen || isBusy || Section != DesktopPage.Home || settings != previous)
                        return;
                    store.Commit(next);
                    settings = next;
                    var updated = next.Subscriptions.Single(subscription => subscription.Id == source.Id);
                    journal.Add(updated.LastSuccess == now ? EventId.SubscriptionUpdated : EventId.SubscriptionFailed);
                    RefreshButtons();

                }
            }
            catch (Exception) { if (!disposed) journal.Add(EventId.SubscriptionFailed); }
            finally { refreshing = false; }
        }


        /// <summary>
        /// Сохранить только проверенный черновик. Старая ревизия отклоняется общим хранилищем.
        /// </summary>
        /// <param name="next">Копия настроек с изменениями.</param>
        internal void Save(ClientSettings next)
        {
            if (routesUnavailable) throw new DisplayError("Сначала восстановите доступ к настройкам.");
            store.Commit(next);
            settings = next;
            pendingSettings = session != null;
            if (!pendingSettings && !needsRecovery)
                SetStatus("OFF", "Отключено", next.Active == null ? "Правила сохранены. Сейчас работает обычная сеть." :
                    "Выбран профиль «" + next.Active.Name + "». Сейчас работает обычная сеть.");
            RefreshButtons();
            (Page as ConnectionsViewModel)?.Refresh();
            (Page as RoutesViewModel)?.Refresh();
            (Page as TrafficViewModel)?.Refresh();
        }

        /// <summary>
        /// Переключение из трея разрешено только без действующего сеанса.
        /// </summary>
        /// <param name="id">Сохранённое подключение.</param>
        public void SelectProfile(string id)
        {
            if (!CanSwitch || Sheets.IsOpen) return;
            try
            {
                var next = settings.Copy();
                var selected = next.Connections.Single(item => item.Id == id && item.Manual);
                next.ActiveId = selected.Id;
                Save(next);
                Navigate(DesktopPage.Home);
                if (!needsRecovery)
                    SetStatus("OFF", "Профиль выбран", selected.Name + "  ·  Нажмите «Подключить» для запуска туннеля.");
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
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
                store.Commit(saved);
                settings = saved;
                Navigate(Section, true);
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
