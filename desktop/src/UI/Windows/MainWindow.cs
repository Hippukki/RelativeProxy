// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Главное окно управления прокси и сетевым сеансом.
    /// </summary>
    internal sealed partial class MainWindow : DesktopWindow
    {
        /// <summary>
        /// Панель состояния туннеля.
        /// </summary>
        readonly TunnelStatus banner;

        /// <summary>
        /// Панель адреса выхода и задержки.
        /// </summary>
        readonly ConnectionStrip readings;

        /// <summary>
        /// Кнопка журнала.
        /// </summary>
        readonly AppButton logs;

        /// <summary>
        /// Переход к расходу устройства и настройке платных профилей.
        /// </summary>
        readonly AppButton traffic;

        /// <summary>
        /// Кнопка справки о протоколе.
        /// </summary>
        readonly AppButton help;

        /// <summary>
        /// Кнопка связи с Chrome.
        /// </summary>
        readonly AppButton chrome;

        /// <summary>
        /// Координатор региона браузера.
        /// </summary>
        readonly ChromeRegion region = new ChromeRegion();

        /// <summary>
        /// Поле адреса прокси.
        /// </summary>
        readonly TextBox host;

        /// <summary>
        /// Поле порта прокси.
        /// </summary>
        readonly TextBox port;

        /// <summary>
        /// Поле логина.
        /// </summary>
        readonly TextBox user;

        /// <summary>
        /// Поле ввода пароля.
        /// </summary>
        readonly TextBox pass;

        /// <summary>
        /// Контейнер поля пароля с управлением видимостью.
        /// </summary>
        readonly ServerField secret;

        /// <summary>
        /// Кнопка выбора HTTP.
        /// </summary>
        readonly AppButton http;

        /// <summary>
        /// Кнопка выбора HTTPS.
        /// </summary>
        readonly AppButton https;

        /// <summary>
        /// Кнопка управления подключением.
        /// </summary>
        readonly AppButton connect;

        /// <summary>
        /// Кнопка проверки прокси.
        /// </summary>
        readonly AppButton test;

        /// <summary>
        /// Кнопка удаления данных входа.
        /// </summary>
        readonly AppButton forget;

        /// <summary>
        /// Кнопка изменения или возврата профиля.
        /// </summary>
        readonly AppButton edit;

        /// <summary>
        /// Кнопка восстановления сети.
        /// </summary>
        readonly AppButton restore;

        /// <summary>
        /// Кнопка справки о блокировке.
        /// </summary>
        readonly AppButton guard;

        /// <summary>
        /// Выбор сохранения данных входа.
        /// </summary>
        readonly Toggle remember;

        /// <summary>
        /// Переключатель автозапуска.
        /// </summary>
        readonly Toggle startup;

        /// <summary>
        /// Значок в области уведомлений.
        /// </summary>
        readonly NotifyIcon tray;

        /// <summary>
        /// Команда подключения в трее.
        /// </summary>
        readonly ToolStripMenuItem trayAction;

        /// <summary>
        /// Таймер активации окна и обновления региона.
        /// </summary>
        readonly System.Windows.Forms.Timer wakeTimer;

        /// <summary>
        /// Подсказки элементов главного окна.
        /// </summary>
        readonly ToolTip hints = new ToolTip { InitialDelay = 380, ReshowDelay = 150, AutoPopDelay = 6500 };

        /// <summary>
        /// Текущее предупреждение в трее.
        /// </summary>
        TrayNotice notice;

        /// <summary>
        /// Журнал приложения.
        /// </summary>
        readonly Journal journal;

        /// <summary>
        /// Окно просмотра журнала.
        /// </summary>
        JournalWindow journalWindow;

        /// <summary>
        /// Состояние сетевого сеанса для интерфейса.
        /// </summary>
        readonly SessionStatus connection = new SessionStatus();

        /// <summary>
        /// Признак выбора HTTPS.
        /// </summary>
        bool tls = true;

        /// <summary>
        /// Признак использования сохранённых данных входа.
        /// </summary>
        bool usingSavedLogin;

        /// <summary>
        /// Запрос на сохранение профиля после успешного входа.
        /// </summary>
        bool saveLoginOnSuccess;

        /// <summary>
        /// Признак выполняемой операции.
        /// </summary>
        bool isBusy;

        /// <summary>
        /// Признак ожидания остановки туннеля.
        /// </summary>
        bool isDisconnecting;

        /// <summary>
        /// Запрос завершения после отключения.
        /// </summary>
        bool exitRequested;

        /// <summary>
        /// Признак необходимости снять оставшиеся фильтры.
        /// </summary>
        bool needsRecovery;

        /// <summary>
        /// Последний загруженный профиль.
        /// </summary>
        Profile saved;

        /// <summary>
        /// Текущий сетевой сеанс.
        /// </summary>
        Session session;

        /// <summary>
        /// Назначить доступное имя и всплывающую подсказку.
        /// </summary>
        /// <param name="c">Элемент управления.</param>
        /// <param name="text">Текст подсказки.</param>
        protected override void Hint(Control c, string text)
        {
            c.AccessibleName = text;
            hints.SetToolTip(c, text);
        }

        /// <summary>
        /// Создать кнопку действия для последующей компоновки.
        /// </summary>
        /// <param name="label">Текст кнопки.</param>
        /// <param name="action">Обработчик нажатия.</param>
        /// <param name="surface">Оформление кнопки.</param>
        /// <param name="glyph">Значок.</param>
        /// <param name="size">Размер в пикселях.</param>
        /// <param name="bold">Признак полужирного начертания.</param>
        /// <returns>Кнопка, добавленная в окно.</returns>
        AppButton ActionButton(string label, Action action, Surface surface, Glyph glyph = Glyph.None, int size = 14, bool bold = true)
        {
            return ButtonAt(label, 0, 0, 40, 36, action, surface, glyph, size, bold);
        }

        /// <summary>
        /// Подготовить главное окно и команды трея.
        /// </summary>
        /// <param name="minimized">Признак запуска в трее.</param>
        /// <param name="wake">Событие активации из второго экземпляра.</param>
        /// <param name="events">Журнал приложения.</param>
        public MainWindow(bool minimized, EventWaitHandle wake, Journal events)
        {
            journal = events;
            SuspendLayout();
            Icon = Icon.ExtractAssociatedIcon(Session.Exe);
            ShowInTaskbar = !minimized;
            WindowHints();
            profiles = ActionButton("Профили прокси", ShowProfiles, Surface.Secondary, Glyph.Server, 14);
            routes = ActionButton("Маршруты", ShowRoutes, Surface.Secondary, Glyph.Routes, 14);
            profiles.TabIndex = 16;
            routes.TabIndex = 17;
            logs = ActionButton("Журнал", ShowJournal, Surface.Bare, Glyph.File, 14, false);
            logs.TabIndex = 20;
            traffic = ActionButton("Трафик", ShowTraffic, Surface.Bare, Glyph.Signal, 14, false);
            traffic.TabIndex = 18;
            Hint(traffic, "Открыть трафик и лимиты");
            Hint(logs, "Открыть локальный журнал подключения");
            banner = Place(new TunnelStatus(scale), 0, 0, 700, 156);
            readings = Place(new ConnectionStrip(scale), 0, 0, 700, 80);
            hints.SetToolTip(readings, "IP и страна относятся к прокси. При прямом подключении сайт видит IP вашей сети. Пинг — время установки TCP-соединения с прокси.");
            help = ActionButton("", ProtocolHelp, Surface.Bare, Glyph.Info);
            Hint(help, "Как выбрать протокол прокси");
            help.TabIndex = 19;
            help.ForeColor = Theme.Hint;
            http = ActionButton("HTTP", () => ChooseProtocol(false), Surface.Choice);
            https = ActionButton("HTTPS", () => ChooseProtocol(true), Surface.ChoiceOn, Glyph.Lock);
            http.BackColor = https.BackColor = Theme.Box;
            http.TabIndex = 1;
            https.TabIndex = 2;
            host = Place(new ServerField(scale, "Адрес сервера", "proxy.example.com", 253, Glyph.Server, 396), 0, 0, 396, 44).Input;
            port = Place(new ServerField(scale, "Порт", "8080", 5, Glyph.Port, 138), 0, 0, 138, 44).Input;
            user = Place(new ServerField(scale, "Логин", "Имя пользователя", 256, Glyph.User, 267), 0, 0, 267, 44).Input;
            user.UseSystemPasswordChar = true;
            secret = Place(new ServerField(scale, "Пароль", "Пароль прокси", 768, Glyph.Key, 267, true), 0, 0, 267, 44);
            pass = secret.Input;
            host.Parent.TabIndex = 3;
            port.Parent.TabIndex = 4;
            user.Parent.TabIndex = 5;
            secret.TabIndex = 6;
            remember = Place(new Toggle(scale, "Запомнить вход"), 0, 0, 238, 34);
            remember.TabIndex = 7;
            hints.SetToolTip(remember, "Хранить данные в диспетчере учётных данных Windows");
            edit = ActionButton("", () =>
            {
                if (usingSavedLogin)
                    EditProfile();
                else if (saved != null)
                    UseSaved();
            }, Surface.Bare, Glyph.Edit);
            edit.TabIndex = 8;
            forget = ActionButton("", Forget, Surface.Bare, Glyph.Remove);
            Hint(forget, "Удалить сохранённый вход");
            forget.ForeColor = Theme.Rose;
            forget.TabIndex = 9;
            startup = Place(new Toggle(scale, "Автозапуск в трее"), 0, 0, 267, 34);
            startup.TabIndex = 10;
            hints.SetToolTip(startup, "Запускать приложение при входе в Windows без подключения");
            try
            {
                startup.Checked = Program.Auto;
            }
            catch
            {
                startup.Enabled = false;
                journal.Add(EventId.SettingsUnavailable);
            }
            startup.Click += (s, e) =>
            {
                try
                {
                    Program.Auto = startup.Checked;
                }
                catch
                {
                    journal.Add(EventId.SettingsUnavailable);
                    startup.Checked = !startup.Checked;
                    Warn("Не удалось изменить настройку автозапуска.");
                }
            };
            test = ActionButton("Проверить", CheckClicked, Surface.Secondary, Glyph.Pulse, 15);
            connect = ActionButton("Подключить", ConnectClicked, Surface.Main, Glyph.Power, 16);
            test.TabIndex = 11;
            connect.TabIndex = 12;
            guard = ActionButton("Блокировка при обрыве", GuardHelp, Surface.Bare, Glyph.Shield, 13, false);
            guard.TabIndex = 13;
            Hint(guard, "Как работает блокировка при обрыве");
            restore = ActionButton("Восстановить сеть", RestoreClicked, Surface.Bare, Glyph.Undo, 13, false);
            chrome = ActionButton("Регион Chrome", ShowChrome, Surface.Bare, Glyph.Globe, 13, true);
            chrome.TabIndex = 15;
            Hint(chrome, "Связать Chrome с Desktop для языка, часового пояса и геолокации сайтов");
            restore.TabIndex = 14;
            restore.ForeColor = Theme.Hint;
            trayAction = new ToolStripMenuItem("Подключить", null, (s, e) => ConnectClicked());
            trayProfiles = new ToolStripMenuItem("Профили");
            tray = CreateTrayIcon();
            wakeTimer = new System.Windows.Forms.Timer { Interval = 400 };
            wakeTimer.Tick += (s, e) =>
            {
                if (wake.WaitOne(0))
                    ShowWindow();
                region.Tick();
                ChromeColor();
                CheckSubscriptions();
            };
            ChromeColor();
            wakeTimer.Start();
            BindWindowEvents();
            SetScheme(true);
            SetStatus("OFF", "Отключено", "Для подключения Windows запросит права администратора.");
            LoadSettings();
            CheckPreviousSession();
            RefreshButtons();
            ActiveControl = usingSavedLogin || Managed || needsRecovery ? (Control)connect : host;
            if (minimized)
                Shown += (s, e) => BeginInvoke(new Action(Hide));
            built = true;
            ResumeLayout(true);
            PerformLayout();
        }

        /// <summary>
        /// Создать значок приложения и меню команд подключения.
        /// </summary>
        /// <returns>Значок с настроенным контекстным меню.</returns>
        NotifyIcon CreateTrayIcon()
        {
            var menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                BackColor = Theme.Box,
                ForeColor = Theme.Text,
                Renderer = new ToolStripProfessionalRenderer(new TrayPalette()),
                Font = Theme.Font(14 * scale),
                Padding = new Padding(Px(4))
            };
            menu.Items.Add("Открыть Relative Proxy", null, (s, e) => ShowWindow());
            trayProfiles.DropDown.BackColor = Theme.Box;
            trayProfiles.DropDown.Renderer = new ToolStripProfessionalRenderer(new TrayPalette());
            menu.Opening += (s, e) => FillProfiles();
            menu.Items.Add(trayProfiles);
            menu.Items.Add(trayAction);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выйти", null, (s, e) => ExitClicked());
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = Theme.Text;
                if (!(item is ToolStripSeparator))
                    item.Padding = new Padding(Px(8), Px(6), Px(8), Px(6));
            }
            var icon = new NotifyIcon { Icon = Icon, Text = Program.Title, ContextMenuStrip = menu, Visible = true };
            icon.DoubleClick += (s, e) => ShowWindow();
            return icon;
        }

        /// <summary>
        /// Настроить скрытие окна и защиту поля пароля при потере фокуса.
        /// </summary>
        void BindWindowEvents()
        {
            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && !exitRequested)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            Deactivate += (s, e) => secret.Reveal(false);
            VisibleChanged += (s, e) =>
            {
                if (Visible)
                    return;
                secret.Reveal(false);
                journalWindow?.Hide();
            };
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
                    SetStatus("RECOVER", "Обнаружена блокировка", "Если туннель запущен в другом сеансе, отключите его там. После сбоя нажмите «Восстановить сеть».");
                }
            }
            catch { /* Сетевой процесс повторит проверку WFP с правами администратора. */ }
        }

        /// <summary>
        /// Обновить цвет индикатора связи с браузером.
        /// </summary>
        void ChromeColor()
        {
            var color = region.Ready ? Theme.Mint : region.Connected ? Theme.Sky : Theme.Soft;
            if (chrome.ForeColor != color)
                chrome.ForeColor = color;
        }

        /// <summary>
        /// Открыть окно настройки Chrome.
        /// </summary>
        void ShowChrome()
        {
            using (var window = new ChromeWindow(region))
                window.ShowDialog(this);
            ChromeColor();
        }

        /// <summary>
        /// Показать или активировать окно журнала.
        /// </summary>
        void ShowJournal()
        {
            if (journalWindow == null || journalWindow.IsDisposed)
                journalWindow = new JournalWindow(journal);
            if (!journalWindow.Visible)
                journalWindow.Show(this);
            journalWindow.Activate();
            journalWindow.BringToFront();
        }

        /// <summary>
        /// Показать условия выбора протокола прокси.
        /// </summary>
        void ProtocolHelp()
        {
            string note = protocolTip.Length > 0 ? protocolTip + "\n\n" : "";
            Prompt.Tell(this, "HTTP или HTTPS?", note + "Протокол определяет, как клиент подключается к прокси. Для HTTPS серверу нужны TLS и действительный сертификат.\n\nЧерез HTTP-прокси можно открывать HTTPS-сайты. Логин и пароль самого прокси передаются без шифрования.");
        }

        /// <summary>
        /// Объяснить работу блокировки для текущего режима.
        /// </summary>
        void GuardHelp()
        {
            if (plan.Split)
            {
                Prompt.Tell(this, "Раздельное туннелирование", "Прямые подключения используют IP вашей сети. DNS и проверка IP идут через прокси. При сбое прокси защищённые соединения блокируются.\n\nЕсли сетевой модуль остановится, прямые подключения тоже могут прерваться. Отключите туннель вручную, чтобы вернуть обычный доступ.");
                return;
            }
            Prompt.Tell(this, "Блокировка при обрыве", "TCP-соединения и системные DNS-запросы идут через прокси. UDP блокируется, кроме служебных исключений.\n\nПри обрыве прямой доступ остаётся закрытым. Отключение вручную снимает блокировку. После перезагрузки Windows защиту нужно включить заново.");
        }

        /// <summary>
        /// Закрыть текущее уведомление.
        /// </summary>
        void DismissNotice()
        {
            if (notice != null)
            {
                if (!notice.IsDisposed)
                    notice.Close();
                notice = null;
            }
        }

        /// <summary>
        /// Вернуть главное окно из трея и активировать его.
        /// </summary>
        void ShowWindow()
        {
            DismissNotice();
            if (!Enabled)
                return;
            ShowInTaskbar = true;
            RestoreFromTray();
            Show();
            Activate();
            BringToFront();
        }

        /// <summary>
        /// Показать предупреждение в главном окне.
        /// </summary>
        /// <param name="message">Пояснение для пользователя.</param>
        void Warn(string message)
        {
            ShowWindow();
            Prompt.Tell(this, "Внимание", message, Notice.Caution);
        }

        /// <summary>
        /// Подтвердить смену протокола для сохранённого входа.
        /// </summary>
        /// <param name="secure">Признак подключения по HTTPS.</param>
        void ChooseProtocol(bool secure)
        {
            if (isBusy || tls == secure)
                return;
            if (usingSavedLogin)
            {
                string name = secure ? "HTTPS" : "HTTP";
                var before = saved;
                if (!Prompt.Ask(this, "Перейти на " + name + "?",
                    "Профиль хранит протокол вместе с данными входа. Для перехода на " + name +
                    " введите логин и пароль заново.\n\nЧтобы сохранить изменения, включите «Заменить вход» и подключитесь. До успешного входа текущие данные сохранятся.",
                    "Изменить", Notice.Information) || isBusy || !usingSavedLogin || saved != before)
                    return;
                EditProfile();
            }
            SetScheme(secure);
        }

        /// <summary>
        /// Отметить выбранный протокол в форме.
        /// </summary>
        /// <param name="secure">Признак подключения по HTTPS.</param>
        void SetScheme(bool secure)
        {
            tls = secure;
            http.Style = secure ? Surface.Choice : Surface.ChoiceOn;
            https.Style = secure ? Surface.ChoiceOn : Surface.Choice;
            http.AccessibleName = secure ? "HTTP" : "HTTP, выбран";
            https.AccessibleName = secure ? "HTTPS, выбран" : "HTTPS";
        }

        /// <summary>
        /// Согласовать статус подключения в окне, трее и расширении.
        /// </summary>
        /// <param name="tag">Код состояния.</param>
        /// <param name="title">Краткий заголовок.</param>
        /// <param name="text">Пояснение.</param>
        void SetStatus(string tag, string title, string text)
        {
            region.SetTunnel(tag == "ONLINE" || tag == "PARTIAL");
            if (tag != "ONLINE" || connection.Code != "ONLINE")
                readings.Reset(tag == "ONLINE");
            connection.SetCode(tag);
            bool warning = connection.IsWarning;
            bool armed = connection.GuardActive;
            banner.Set(tag, title, text, warning);
            guard.ForeColor = armed ? Theme.Mint : warning ? Theme.Amber : Theme.Soft;
            tray.Text = "Relative Proxy · " + title;
            DismissNotice();
            if (warning && !Visible && IsHandleCreated)
            {
                notice = new TrayNotice(title, text, ShowWindow);
                notice.Show();
            }
        }

        /// <summary>
        /// Обновить доступность команд и расположение элементов.
        /// </summary>
        void RefreshButtons()
        {
            RefreshNavigation();
            RefreshLoginControls();
            RefreshConnectionActions();
            PerformLayout();
            Invalidate();
        }

        /// <summary>
        /// Обновить поля входа и подсказки протокола.
        /// </summary>
        void RefreshLoginControls()
        {
            foreach (var field in new Control[] { host.Parent, port.Parent, user.Parent, secret, http, https, help })
                field.Visible = !Managed;
            bool locked = isBusy || usingSavedLogin;
            foreach (var input in new[] { host, port, user, pass })
                input.ReadOnly = locked;
            remember.Enabled = !locked;
            http.Enabled = https.Enabled = !isBusy;
            protocolTip = ProtocolHint();
            string tip = usingSavedLogin ? "Для смены протокола понадобятся логин и пароль." : "";
            hints.SetToolTip(http, tip.Length > 0 ? tip : "До HTTP-прокси пароль передаётся без шифрования");
            hints.SetToolTip(https, tip.Length > 0 ? tip : "Для прокси с поддержкой TLS");
            Hint(help, (protocolTip.Length == 0 ? "" : protocolTip + " ") + "Как выбрать протокол прокси");
            remember.Visible = !Managed && !usingSavedLogin;
            remember.Text = saved != null ? "Заменить вход" : "Запомнить вход";
            edit.Visible = forget.Visible = !Managed && saved != null;
            edit.IconGlyph = usingSavedLogin ? Glyph.Edit : Glyph.Undo;
            edit.Text = usingSavedLogin ? "Изменить" : "";
            edit.ForeColor = usingSavedLogin ? Theme.Mint : Theme.Soft;
            Hint(edit, usingSavedLogin ? "Изменить HTTP/HTTPS, адрес, порт или данные входа" : "Вернуть сохранённый вход");
            edit.Enabled = forget.Enabled = !isBusy;
        }

        /// <summary>
        /// Определить причину ограничения выбора протокола.
        /// </summary>
        /// <returns>Текст подсказки или пустая строка.</returns>
        string ProtocolHint()
        {
            if (isBusy && session == null)
                return "Смена протокола доступна после завершения операции.";
            if (isBusy)
                return isDisconnecting ? "Дождитесь отключения туннеля." : "Для смены протокола отключите туннель.";
            if (usingSavedLogin)
                return "Для смены протокола нажмите «Изменить».";
            return saved != null ? "Введите логин и пароль. Стрелка отменяет изменения." : "";
        }

        /// <summary>
        /// Согласовать команды подключения в окне и трее.
        /// </summary>
        void RefreshConnectionActions()
        {
            restore.Enabled = !isBusy;
            test.Enabled = !isBusy && !needsRecovery;
            test.Text = Managed ? "Подключения" : "Проверить";
            bool active = session != null;
            connect.Enabled = !isDisconnecting && (!isBusy || active);
            if (isDisconnecting)
                connect.Text = "Отключаем…";
            else if (active)
                connect.Text = "Отключить и вернуть сеть";
            else
                connect.Text = needsRecovery ? "Восстановить сеть" : "Подключить";
            connect.Style = needsRecovery ? Surface.Caution : Surface.Main;
            connect.IconGlyph = needsRecovery ? Glyph.Undo : Glyph.Power;
            trayAction.Enabled = connect.Enabled;
            trayAction.Text = connect.Text;
        }

        /// <summary>
        /// Освободить таймеры, окна и значок приложения.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                wakeTimer?.Dispose();
                region?.Dispose();
                DismissNotice();
                hints?.Dispose();
                journalWindow?.Dispose();
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.ContextMenuStrip?.Dispose();
                    tray.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
