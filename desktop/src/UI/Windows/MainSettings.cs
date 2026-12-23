// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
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
                var entries = Credentials.List();
                if (entries.Length > 0)
                {
                    var id = UserSettings.Last;
                    selected = entries.FirstOrDefault(x => x.Id == id) ?? entries.First();
                    LoadSelected();
                }
            }
            catch
            {
                journal.Add(EventId.CredentialReadFailed);
                SetStatus(
                "ERROR", "Вход недоступен", "Windows не вернула сохранённые данные. Можно ввести их вручную.");
            }
            try
            {
                plan = UserSettings.Read();
            }
            catch
            {
                routesUnavailable = true;
                journal.Add(EventId.SettingsUnavailable);
                SetStatus("ERROR", "Проверьте маршруты", "Не удалось прочитать правила. Откройте «Маршруты» и сохраните их заново.");
            }
        }

        /// <summary>
        /// Получить данные выбранного профиля из хранилища.
        /// </summary>
        void LoadSelected()
        {
            var current = Credentials.Load(selected);
            if (current == null)
                throw new DisplayError("Выбранный профиль удалён.");
            saved = current;
            UseSaved();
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
                selected = slot;
                LoadSelected();
                try
                {
                    UserSettings.Last = slot.Id;
                }
                catch { journal.Add(EventId.SettingsUnavailable); }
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
                var entries = Credentials.List();
                using (var dialog = new ProfilesWindow(entries, selected, draft, routesUnavailable ? null : plan))
                {
                    var choice = dialog.ShowDialog(this);
                    if (selected != null)
                        selected = entries.FirstOrDefault(x => x.Id == selected.Id) ?? selected;
                    if (choice == DialogResult.OK)
                        SelectProfile(dialog.Selected);
                }
                RefreshButtons();
            }
            catch (Exception ex)
            {
                journal.Add(EventId.CredentialReadFailed);
                Warn(Session.SafeMessage(ex));
            }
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
                foreach (var entry in Credentials.List())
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
        /// Сохранить подтверждённые данные входа.
        /// </summary>
        /// <param name="p">Профиль подключения.</param>
        void SaveLogin(Profile p)
        {
            var slot = selected;
            if (slot == null)
            {
                var profiles = Credentials.List();
                var label = profiles.Length == 0 ? "Основной" : p.Host.Length <= 28 ? p.Host : "Прокси";
                int index = 2;
                while (profiles.Any(x => x.Name.Equals(label, StringComparison.OrdinalIgnoreCase)))
                    label = "Профиль " + index++;
                slot = ProfileSlot.Create(profiles, label);
            }
            Credentials.Save(p, slot);
            selected = slot;
            try
            {
                UserSettings.Last = slot.Id;
            }
            catch { journal.Add(EventId.SettingsUnavailable); }
            saved = p;
            UseSaved();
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
                Credentials.Forget(selected);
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
            using (var dialog = new RoutesWindow(plan, isBusy))
                if (dialog.ShowDialog(this) == DialogResult.OK && !isBusy)
                {
                    plan = dialog.Result;
                    routesUnavailable = false;
                    if (!needsRecovery)
                        SetStatus("OFF", "Маршруты сохранены", plan.Label + ". Правила применятся при подключении.");
                    RefreshButtons();
                }
        }

        /// <summary>
        /// Обновить кнопки профилей и маршрутов и передать план браузеру.
        /// </summary>
        void RefreshNavigation()
        {
            profiles.Enabled = trayProfiles.Enabled = !isBusy;
            string label = selected == null ? "Профили прокси" : "Профили  ·  " + selected.Name;
            profiles.Text = label.Length > 30 ? label.Substring(0, 29) + "…" : label;
            Hint(profiles, isBusy ? "Для смены профиля отключите туннель" : label + "  ·  Добавить или выбрать сервер");
            routes.Text = routesUnavailable ? "Маршруты  ·  Проверьте настройки" : "Маршруты  ·  " + plan.Label;
            Hint(routes, isBusy ? "Посмотреть активные правила" : "Списки приложений и сайтов для прокси и прямого доступа");
            region.Plan = plan;
        }
    }
}
