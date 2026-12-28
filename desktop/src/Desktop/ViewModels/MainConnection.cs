// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy
{
    /// <remarks>Подтверждения и обновление открытых экранов по событиям службы подключения.</remarks>
    internal sealed partial class MainViewModel
    {
        /// <summary>
        /// Обновить только строки, зависящие от нового измерения.
        /// </summary>
        /// <param name="id">Ключ выхода или null для всех выходов.</param>
        private void OnReading(string id)
        {
            (Page as ConnectionsViewModel)?.UpdateChecks(id);
            inspector?.RefreshDecision();
        }

        /// <summary>
        /// Отобразить подтверждённое назначение или ожидание повторной проверки.
        /// </summary>
        /// <param name="id">Ключ группы или null при остановке ядра.</param>
        private void OnRoute(string id)
        {
            inspector?.RefreshDecision(id);
            (Page as RoutesViewModel)?.Refresh(id);
        }

        /// <summary>
        /// Закрыть проверку прежних правил и показать сохранённые настройки.
        /// </summary>
        /// <param name="next">Подтверждённое действие после остановки.</param>
        private void OnEnd(AfterDisconnect next)
        {
            inspector?.Close();
            UpdateClock();
            Navigate(Section, true);
            RefreshButtons();
            if (next == AfterDisconnect.Exit)
                ExitReady?.Invoke();
            else if (next == AfterDisconnect.Reconnect && !routesUnavailable)
                _ = ConnectLogin(settings.Copy(), false);
        }

        /// <summary>
        /// Выбрать действие подключения с учётом текущего сеанса.
        /// </summary>
        /// <returns>Дождаться решения пользователя без блокировки интерфейса.</returns>
        [RelayCommand]
        public async Task Connect()
        {
            if (Saving || Sheets.IsOpen || Connection.Disconnecting)
                return;
            if (Connection.Active != null)
            {
                var current = Connection.Active;
                ShowWindow();
                if (!await Sheets.Ask("Отключить все маршруты?",
                    "Туннель и блокировка будут сняты. Приложения смогут использовать обычную сеть Windows.", "Отключить"))
                    return;
                Connection.Disconnect(current);
                return;
            }
            if (Connection.Busy)
                return;
            if (Connection.NeedsRecovery)
            {
                await Restore();
                return;
            }
            if (routesUnavailable)
            {
                RetrySettings();
                return;
            }
            if (settings.Connections.Count == 0 && settings.AllGroups.Any(group => group.Target == "active") ||
                settings.Single && settings.Active == null)
            {
                ShowWindow();
                Navigate(DesktopPage.Connections);
                return;
            }
            await ConnectLogin(settings.Copy(), false);
        }

        /// <summary>
        /// Запустить сессию из сохранённой конфигурации или редактора разового входа.
        /// </summary>
        /// <param name="snapshot">Действующий снимок подключений и правил.</param>
        /// <param name="saveLogin">Сохранить ручной вход после успешного запроса.</param>
        /// <returns>Завершение проверки параметров запуска.</returns>
        internal async Task ConnectLogin(ClientSettings snapshot, bool saveLogin)
        {
            if (Saving || Connection.Busy || Connection.Active != null || routesUnavailable || Connection.NeedsRecovery)
                return;
            ShowWindow();
            try
            {
                var active = new SessionPlan(snapshot);
                if (snapshot.Active == null && active.Routes.All(route => route.Servers.Length == 0 && !route.AllowDirect))
                {
                    Navigate(DesktopPage.Connections);
                    Warn("Выберите доступный сервер или исправьте назначения в разделе «Маршруты».");
                    return;
                }
                if (active.Servers.Values.Any(server => server.Scheme == "http") && !await Sheets.Ask("HTTP без шифрования",
                    "До выбранного HTTP-прокси логин и пароль передаются без шифрования.", "Подключить"))
                    return;
                Navigate(DesktopPage.Home);
                _ = Connection.RunAsync(active, saveLogin);
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                SetStatus("ERROR", "Проверьте настройки", DisplayError.SafeMessage(ex));
            }
        }

        /// <summary>
        /// Показать ошибку восстановления над текущей страницей.
        /// </summary>
        /// <returns>Ответ владельца системы или отмена.</returns>
        internal async Task Restore()
        {
            try
            { await Connection.RestoreAsync(); }
            catch (Exception ex) { Warn(DisplayError.SafeMessage(ex)); }
        }

        /// <summary>
        /// Завершить клиент после подтверждённого отключения.
        /// </summary>
        /// <returns>Завершение запроса на выход.</returns>
        [RelayCommand]
        internal async Task Exit()
        {
            if (Saving || Sheets.IsOpen || Connection.Disconnecting)
                return;
            if (Connection.Busy && Connection.Active == null)
            {
                ShowWindow();
                return;
            }
            if (Connection.Active != null)
            {
                ShowWindow();
                var closing = Connection.Active;
                if (!await Sheets.Ask("Выйти из Relative Proxy?", "Программа отключит туннель и снимет блокировку. " +
                    "Windows снова сможет подключаться к интернету напрямую.",
                    "Отключить и выйти"))
                    return;
                Connection.Disconnect(closing, AfterDisconnect.Exit);
                return;
            }
            ExitReady?.Invoke();
        }
    }
}
