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
        /// Выбранный план маршрутов.
        /// </summary>
        TrafficPlan plan = TrafficPlan.All;

        /// <summary>
        /// Сохранённые подключения и назначения текущей версии данных.
        /// </summary>
        ClientSettings settings;

        /// <summary>
        /// Подтверждённые правки для следующего подключения не меняют текущий выход.
        /// </summary>
        bool pendingSettings;

        /// <summary>
        /// Следующее время проверки расписания в секундах Unix.
        /// </summary>
        long nextRefresh;

        /// <summary>
        /// Защита от параллельного запуска автоматических обновлений.
        /// </summary>
        bool refreshing;

        /// <summary>
        /// Признак подключения с управляемыми выходами вместо ручного ввода в старой форме.
        /// </summary>
        bool Managed => settings != null && (!settings.LegacyRoutes ||
            settings.Rest.Target == "direct" && settings.Groups.All(g => g.Target == "direct") ||
            settings.ActiveId != null && settings.Active?.Manual != true);

        /// <summary>
        /// Запись текущего профиля.
        /// </summary>
        ProfileSlot selected;

        /// <summary>
        /// Признак ошибки чтения маршрутов.
        /// </summary>
        bool routesUnavailable;

        /// <summary>
        /// Кнопка управления профилями.
        /// </summary>
        readonly AppButton profiles;

        /// <summary>
        /// Кнопка редактора маршрутов.
        /// </summary>
        readonly AppButton routes;

        /// <summary>
        /// Подменю выбора профиля в трее.
        /// </summary>
        readonly ToolStripMenuItem trayProfiles;

        /// <summary>
        /// Загрузить сохранённый профиль и маршруты.
        /// </summary>
        void LoadSettings()
        {
            try
            {
                settings = UserSettings.Load();
                routesUnavailable = false;
                try { plan = settings.LegacyPlan(); }
                catch (DisplayError) when (Managed) { plan = TrafficPlan.All; }
                var active = settings.Active;
                selected = null;
                saved = null;
                usingSavedLogin = false;
                if (active != null && active.Manual)
                {
                    selected = new ProfileSlot(active.Slot, active.Name);
                    saved = active.Server.Proxy();
                    UseSaved();
                }
                else
                {
                    host.Clear();
                    port.Clear();
                    user.Clear();
                    pass.Clear();
                }
            }
            catch
            {
                routesUnavailable = true;
                journal.Add(EventId.SettingsUnavailable);
                SetStatus("ERROR", "Настройки недоступны", "Проверьте хранилище Windows и повторите запуск. Данные не перезаписаны.");
            }
        }

        /// <summary>
        /// Переключиться на сохранённый профиль.
        /// </summary>
        /// <param name="slot">Запись профиля в хранилище Windows.</param>
        void SelectProfile(ProfileSlot slot)
        {
            if (isBusy || !Enabled)
                return;
            var old = selected;
            try
            {
                UserSettings.Select(slot);
                LoadSettings();
                RefreshButtons();
                if (!needsRecovery)
                    SetStatus("OFF", "Профиль выбран", slot.Name + "  ·  Нажмите «Подключить» для запуска туннеля.");
            }
            catch (Exception e)
            {
                selected = old;
                ShowWindow();
                Warn(Session.SafeMessage(e));
            }
        }

        /// <summary>
        /// Открыть управление профилями и применить выбор.
        /// </summary>
        void ShowProfiles()
        {
            if (isBusy)
                return;
            try
            {
                Profile draft = null;
                if (!usingSavedLogin)
                    try
                    {
                        draft = ReadInput();
                    }
                    catch (DisplayError) { }
                using (var dialog = new ProfilesWindow(draft))
                    dialog.ShowDialog(this);
                if (settings?.Revision != UserSettings.Load().Revision)
                    LoadSettings();
                if (!needsRecovery && !routesUnavailable)
                    SetStatus("OFF", "Отключено", settings?.Active == null ? "Выберите подключение." :
                        settings.Active.Name + " · Нажмите «Подключить».");
                RefreshButtons();
            }
            catch (Exception ex)
            {
                journal.Add(EventId.CredentialReadFailed);
                Warn(Session.SafeMessage(ex));
            }
        }

        /// <summary>
        /// Обновлять подтверждённые источники в фоне при свободном интерфейсе.
        /// Не применять устаревшие ответы после редактирования или запуска сессии.
        /// </summary>
        async void CheckSubscriptions()
        {
            if (refreshing || settings == null || isBusy || !Enabled || routesUnavailable)
                return;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now < nextRefresh)
                return;
            nextRefresh = now + 60;
            refreshing = true;
            try
            {
                foreach (var source in settings.Subscriptions.Where(s => SubscriptionClient.Due(s, now)).ToArray())
                {
                    var previous = settings;
                    ClientSettings next;
                    try
                    {
                        var preview = await Task.Run(() => SubscriptionClient.Check(source.Url, CancellationToken.None));
                        var change = new SubscriptionChange(previous, source, preview, now);
                        next = change.Next;
                    }
                    catch (Exception ex)
                    {
                        next = SubscriptionChange.Failure(previous, source.Id, ex is DisplayError ?
                            ex.Message : "Обновление не удалось. Повторите проверку позже.", now);
                    }
                    if (IsDisposed || !Enabled || isBusy || settings != previous)
                        return;
                    UserSettings.Save(next);
                    settings = next;
                    var updated = next.Subscriptions.Single(s => s.Id == source.Id);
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
                        Checked = usingSavedLogin && entry.Id == selected?.Id,
                        BackColor = Theme.Box,
                        ForeColor = Theme.Text
                    };
                    option.Click += (s, e) => SelectProfile(entry);
                    trayProfiles.DropDownItems.Add(option);
                }
            }
            catch { journal.Add(EventId.CredentialReadFailed); }
            var manage = new ToolStripMenuItem("Управление профилями…") { BackColor = Theme.Box, ForeColor = Theme.Mint };
            manage.Click += (s, e) =>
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
                UserSettings.Save(runningSettings);
                settings = runningSettings;
                var entry = settings.Active;
                selected = new ProfileSlot(entry.Slot, entry.Name);
                saved = entry.Server.Proxy();
                UseSaved();
            }
            catch
            {
                journal.Add(EventId.CredentialSaveFailed);
                Warn("Вход выполнен. Windows не удалось сохранить данные.");
            }
        }

        /// <summary>
        /// Заполнить форму сохранёнными данными и скрыть пароль.
        /// </summary>
        void UseSaved()
        {
            usingSavedLogin = true;
            SetScheme(saved.Scheme == "https");
            host.Text = saved.Host;
            port.Text = saved.Port.ToString();
            user.Text = saved.User;
            pass.UseSystemPasswordChar = true;
            pass.Text = "••••••••";
            remember.Checked = true;
            RefreshButtons();
        }

        /// <summary>
        /// Подготовить поля к замене данных входа.
        /// </summary>
        void EditProfile()
        {
            usingSavedLogin = false;
            user.Clear();
            pass.Clear();
            remember.Checked = false;
            secret.Reveal(false);
            RefreshButtons();
            user.Focus();
        }

        /// <summary>
        /// Удалить выбранный профиль после подтверждения.
        /// </summary>
        void Forget()
        {
            if (isBusy || saved == null)
                return;
            if (!Prompt.Ask(this, "Удалить сохранённый вход?", "Адрес, логин и пароль будут удалены из диспетчера учётных данных Windows. Для следующего входа понадобятся данные прокси.",
                "Удалить", Notice.Error))
                return;
            try
            {
                UserSettings.Forget(selected);
                settings = UserSettings.Load();
                if (UserSettings.CleanupFailed)
                    Warn("Windows не удалила старую запись из диспетчера учётных данных. Проверьте раздел RelativeProxy/Desktop.");
                selected = null;
                saved = null;
                EditProfile();
                host.Clear();
                port.Clear();
                SetStatus("OFF", "Запись удалена", "Вход удалён из диспетчера учётных данных Windows.");
            }
            catch
            {
                journal.Add(EventId.CredentialDeleteFailed);
                Warn("Не удалось удалить сохранённый вход.");
            }
        }

        /// <summary>
        /// Получить настройки текущего подключения.
        /// </summary>
        /// <returns>Сохранённый профиль или проверенные данные формы.</returns>
        Profile ReadInput()
        {
            if (usingSavedLogin)
                return saved;
            return new Profile(tls ? "https" : "http", host.Text, port.Text.Trim(), user.Text, pass.Text);
        }

        /// <summary>
        /// Открыть редактор и применить сохранённый план.
        /// </summary>
        void ShowRoutes()
        {
            try
            {
                if (settings == null || routesUnavailable)
                {
                    Warn("Не удалось загрузить сохранённые настройки. Проверьте хранилище Windows.");
                    return;
                }
                using (var dialog = new GroupListWindow(UserSettings.Load(), session != null, checks, exits, observed,
                    OnRoutesSaved))
                    dialog.ShowDialog(this);
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Отделить сохранённую конфигурацию от работающей до явного переподключения.
        /// </summary>
        /// <param name="data">Снимок после проверки и записи.</param>
        void OnRoutesSaved(ClientSettings data)
        {
            pendingSettings = session != null;
            if (!pendingSettings)
            {
                LoadSettings();
                if (!needsRecovery)
                    SetStatus("OFF", "Маршруты сохранены", "Групп · " + data.Groups.Count + ". Применятся при подключении.");
            }
            RefreshButtons();
        }

        /// <summary>
        /// Открыть локальные данные без переключения сессии.
        /// </summary>
        void ShowTraffic()
        {
            try
            {
                using (var dialog = new EditorWindow("Трафик", "Закрыть", 740, 788))
                {
                    if (trafficUnavailable)
                        dialog.Body.Note("Архив не записан полностью. Проверьте доступ к диску.", Theme.Amber);
                    dialog.Body.Append(new TrafficPage(dialog.Body.ScaleFactor, UserSettings.Load(),
                        session != null, OnRoutesSaved), trafficUnavailable ? 530 : 575);
                    dialog.ShowDialog(this);
                }
            }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Обновить кнопки профилей и маршрутов и передать план браузеру.
        /// </summary>
        void RefreshNavigation()
        {
            profiles.Enabled = trayProfiles.Enabled = !isBusy;
            string label = settings?.Active == null ? "Подключения" : "Подключения  ·  " + settings.Active.Name;
            profiles.Text = label.Length > 30 ? label.Substring(0, 29) + "…" : label;
            Hint(profiles, isBusy ? "Для смены профиля отключите туннель" : label + "  ·  Добавить или выбрать сервер");
            routes.Text = routesUnavailable ? "Маршруты  ·  Проверьте настройки" : pendingSettings ?
                "Маршруты · Есть изменения" : Managed ? "Маршруты · " + settings.Groups.Count + " групп" :
                "Маршруты  ·  " + plan.Label;
            Hint(routes, isBusy ? "Посмотреть активные правила" : "Списки приложений и сайтов для прокси и прямого доступа");
            region.Plan = settings?.Single == true ? TrafficPlan.All : plan;
        }
    }
}
