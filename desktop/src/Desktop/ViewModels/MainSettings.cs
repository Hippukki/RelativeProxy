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
            if (refreshing || Saving || Section != DesktopPage.Home || settings == null || isBusy || Sheets.IsOpen || routesUnavailable)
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
                        var token = lifetime.Token;
                        next = await Task.Run(async () =>
                        {
                            var preview = await SubscriptionClient.Check(source, SubscriptionKey, token).ConfigureAwait(false);
                            return new SubscriptionChange(previous, source, preview, now).Next;
                        }, token);
                    }
                    catch (Exception ex)
                    {
                        next = SubscriptionChange.Failure(previous, source.Id, ex is DisplayError ?
                            ex.Message : "Обновление не удалось. Повторите проверку позже.", now);
                    }
                    if (disposed || Saving || Sheets.IsOpen || isBusy || Section != DesktopPage.Home || settings != previous)
                        return;
                    await Persist(() => next);
                    var updated = next.Subscriptions.Single(subscription => subscription.Id == source.Id);
                    journal.Add(updated.LastSuccess == now ? EventId.SubscriptionUpdated : EventId.SubscriptionFailed);
                    RefreshButtons();
                }
            }
            catch (Exception) { if (!disposed) journal.Add(EventId.SubscriptionFailed); }
            finally { refreshing = false; }
        }

        /// <summary>
        /// Проверить и атомарно заменить снимок в фоновом потоке. После начала записи прерывать её нельзя.
        /// </summary>
        /// <param name="prepare">Подготовка отдельной копии без обращения к контролам.</param>
        /// <returns>Запись завершена, новая ревизия доступна интерфейсу.</returns>
        private async Task Persist(Func<ClientSettings> prepare)
        {
            if (routesUnavailable) throw new DisplayError("Сначала восстановите доступ к настройкам.");
            if (Saving) throw new DisplayError("Дождитесь сохранения предыдущего изменения.");
            Saving = true;
            try
            {
                settings = await Task.Run(() =>
                {
                    var next = prepare();
                    store.Commit(next);
                    return next;
                });
            }
            finally { Saving = false; }
        }

        /// <summary>
        /// Записать уже подготовленный и проверенный пользователем черновик.
        /// </summary>
        /// <param name="next">Снимок для сохранения.</param>
        /// <returns>Завершение записи.</returns>
        internal Task SaveAsync(ClientSettings next) => SaveAsync(() => next);

        /// <summary>
        /// Выполнить локальную правку на копии, не сериализуя большую подписку в UI-потоке.
        /// </summary>
        /// <param name="edit">Изменение изолированного снимка.</param>
        /// <returns>Завершение записи.</returns>
        internal Task EditAsync(Action<ClientSettings> edit)
        {
            var original = settings;
            return SaveAsync(() =>
            {
                var copy = original.Copy();
                edit(copy);
                return copy;
            });
        }

        /// <summary>
        /// Согласовать открытые экраны только после успешной записи.
        /// </summary>
        /// <param name="prepare">Подготовка проверенной конфигурации.</param>
        /// <returns>Обновление представления.</returns>
        private async Task SaveAsync(Func<ClientSettings> prepare)
        {
            await Persist(prepare);
            pendingSettings = session != null;
            if (!pendingSettings && !needsRecovery)
                SetStatus("OFF", "Отключено", settings.Active == null ? "Правила сохранены. Сейчас работает обычная сеть." :
                    "Выбран профиль «" + settings.Active.Name + "». Сейчас работает обычная сеть.");
            else
                RefreshButtons();
            (Page as ConnectionsViewModel)?.Refresh();
            (Page as RoutesViewModel)?.Refresh();
            (Page as TrafficViewModel)?.Refresh();
        }

        /// <summary>
        /// Переключение из трея разрешено только без действующего сеанса.
        /// </summary>
        /// <param name="id">Сохранённое подключение.</param>
        /// <returns>Обновление активного профиля.</returns>
        public async Task SelectProfile(string id)
        {
            if (!CanSwitch || Sheets.IsOpen) return;
            try
            {
                var selected = settings.Connections.Single(item => item.Id == id && item.Manual);
                if (settings.ActiveId != id) await EditAsync(copy => copy.ActiveId = id);
                Navigate(DesktopPage.Home);
                if (!needsRecovery)
                    SetStatus("OFF", "Профиль выбран", selected.Name + "  ·  Нажмите «Подключить» для запуска туннеля.");
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Сохранить только профиль, для которого ядро подтвердило выход в интернет.
        /// </summary>
        /// <returns>Запись копии без смены рабочей ревизии ядра.</returns>
        private async Task SaveLogin()
        {
            saveLoginOnSuccess = false;
            try
            {
                // Хранилище присваивает новую ревизию. Сетевой процесс продолжает присылать исходную.
                await Persist(runningSettings.Copy);
                Navigate(Section, true);
            }
            catch
            {
                journal.Add(EventId.CredentialSaveFailed);
                Warn("Вход выполнен. Windows не удалось сохранить данные.");
            }
        }
    }
}
