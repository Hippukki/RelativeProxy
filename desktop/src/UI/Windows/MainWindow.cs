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
        /// Кнопка журнала.
        /// </summary>
        readonly AppButton logs;

        /// <summary>
        /// Кнопка связи с Chrome.
        /// </summary>
        readonly AppButton chrome;

        /// <summary>
        /// Координатор региона браузера.
        /// </summary>
        readonly ChromeRegion region = new ChromeRegion();

        /// <summary>
        /// Кнопка управления подключением.
        /// </summary>
        readonly AppButton connect;

        /// <summary>
        /// Управление автозапуском и восстановлением сети.
        /// </summary>
        readonly AppButton preferences;

        /// <summary>
        /// Кнопка справки о блокировке.
        /// </summary>
        readonly AppButton guard;

        /// <summary>
        /// Перенос выбранных подключений на телефон.
        /// </summary>
        readonly AppButton transfer;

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
        /// Не повторять одно и то же сообщение об оставшейся записи при смене экранов.
        /// </summary>
        bool cleanupReported;

        /// <summary>
        /// Текущий сетевой сеанс.
        /// </summary>
        Session session;

        /// <summary>
        /// Назначить доступное имя и всплывающую подсказку.
        /// </summary>
        /// <param name="control">Элемент управления.</param>
        /// <param name="text">Текст подсказки.</param>
        protected override void Hint(Control control, string text)
        {
            control.AccessibleName = text;
            hints.SetToolTip(control, text);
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
        /// <param name="uiScale">Коэффициент масштаба или ноль для автоматического выбора по экрану.</param>
        public MainWindow(bool minimized, EventWaitHandle wake, Journal events, float uiScale = 0) : base(uiScale)
        {
            journal = events;
            SuspendLayout();
            Icon = Icon.ExtractAssociatedIcon(Session.Exe);
            ShowInTaskbar = !minimized;
            WindowHints();
            navigation = CreateNavigation();
            logs = SideButton("Журнал", ShowJournal, Glyph.File, 10);
            transfer = SideButton("Перенос по QR", ShowTransfer, Glyph.Qr, 11);
            chrome = SideButton("Регион Chrome", ShowChrome, Glyph.Globe, 12);
            preferences = SideButton("Настройки", ShowPreferences, Glyph.Settings, 13);
            guard = SideButton("Защита при обрыве", GuardHelp, Glyph.Shield, 14);
            verify = ActionButton("Проверить маршрут", Verify, Surface.Secondary, Glyph.Search, 13);
            verify.TabIndex = 5;
            create = ActionButton("Добавить", AddItem, Surface.Main, Glyph.Plus, 13);
            create.TabIndex = 6;
            Hint(create, "Добавить");
            create.Visible = false;
            Hint(verify, "Проверить маршрут сайта или программы · Ctrl+K");
            banner = Place(new TunnelStatus(scale), 0, 0, 700, 156);
            banner.TabIndex = 7;
            connect = CreateConnectionAction();
            overview = Place(new OverviewPage(scale, OpenGroup, ShowTraffic, ShowProfiles, ShowRoutes), 0, 0, 700, 380);
            overview.TabIndex = 8;
            trayAction = new ToolStripMenuItem("Подключить", null, (sender, args) => ConnectClicked());
            trayProfiles = new ToolStripMenuItem("Профили");
            tray = CreateTrayIcon();
            wakeTimer = new System.Windows.Forms.Timer { Interval = 400 };
            wakeTimer.Tick += (sender, args) => PollDesktop(wake);

            ChromeColor();
            BindWindowEvents();
            SetStatus("OFF", "Отключено", "Для подключения Windows запросит права администратора.");
            LoadSettings();
            RefreshButtons();
            Navigate(DesktopPage.Home);
            ActiveControl = connect;
            if (minimized)
                Shown += (sender, args) => BeginInvoke(new Action(Hide));
            built = true;
            ResumeLayout(true);
            PerformLayout();
        }

        /// <summary>
        /// Создать постоянные разделы в порядке клавиатурных сочетаний.
        /// </summary>
        /// <returns>Кнопки переключения страниц.</returns>
        AppButton[] CreateNavigation() => new[]
        {
            Nav("Обзор", DesktopPage.Home, Glyph.Apps),
            Nav("Подключения", DesktopPage.Connections, Glyph.Server),
            Nav("Маршруты", DesktopPage.Routes, Glyph.Routes),
            Nav("Трафик", DesktopPage.Traffic, Glyph.Chart)
        };

        /// <summary>
        /// Разместить единственную команду сеанса с общим фоном карточки.
        /// </summary>
        /// <returns>Кнопка управления туннелем.</returns>
        AppButton CreateConnectionAction()
        {
            var action = new AppButton(scale, "Подключить", Surface.Main, Glyph.Power, 13)
            {
                Backdrop = banner.PaintBehind,
                TabIndex = 0
            };
            action.Click += (sender, args) => ConnectClicked();
            banner.Controls.Add(action);
            return action;
        }

        /// <summary>
        /// Обновить состояние окна и подключённых служб по системному таймеру.
        /// </summary>
        /// <param name="wake">Сигнал повторного запуска программы.</param>
        void PollDesktop(EventWaitHandle wake)
        {
            if (wake.WaitOne(0))
                ShowWindow();
            region.Tick();
            session?.RequestBrowser(region.Connected && !isDisconnecting);
            ChromeColor();
            RefreshCatalog();
            CheckSubscriptions();
            RefreshOverview();

            if (!Visible || !Enabled || cleanupReported || !UserSettings.CleanupFailed)
                return;
            cleanupReported = true;
            journal.Add(EventId.CredentialDeleteFailed);
            Warn("Windows не удалила прежнюю запись входа. " +
                "Проверьте раздел RelativeProxy/Desktop в диспетчере учётных данных. " +
                "Не удаляйте действующие записи.");
        }

        /// <summary>
        /// Подключить системные службы после успешного создания окна и до начала обработки сообщений.
        /// </summary>
        public void StartDesktop()
        {
            region.RestoreRegistration();
            ChromeColor();
            tray.Visible = true;
            CheckPreviousSession();
            RefreshButtons();
            wakeTimer.Start();
        }

        /// <summary>
        /// Предложить выбор данных для переноса без начала обмена до подтверждения.
        /// </summary>
        void ShowTransfer()
        {
            if (routesUnavailable || settings == null)
                return;
            try
            { TransferWindow.Show(this, settings); }
            catch (Exception ex) { Warn(Session.SafeMessage(ex)); }
        }

        /// <summary>
        /// Прочитать параметр Windows только при открытии его редактора.
        /// </summary>
        void ShowPreferences()
        {
            bool? auto = null;
            try
            { auto = Program.Auto; }
            catch (Exception) { journal.Add(EventId.SettingsUnavailable); }
            using (var dialog = new PreferencesWindow(auto, isBusy, SaveStartup))
            {
                if (dialog.ShowDialog(this) == DialogResult.Retry)
                    RestoreClicked();
            }
        }

        /// <summary>
        /// Сохранить выбор пользователя или оставить окно открытым при ошибке.
        /// </summary>
        /// <param name="enabled">Истина для запуска в трее при входе.</param>
        void SaveStartup(bool enabled)
        {
            try
            { Program.Auto = enabled; }
            catch (Exception)
            {
                journal.Add(EventId.SettingsUnavailable);
                throw new DisplayError("Не удалось изменить настройку автозапуска.");
            }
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
            menu.Items.Add("Открыть Relative Proxy", null, (sender, args) => ShowWindow());
            trayProfiles.DropDown.BackColor = Theme.Box;
            trayProfiles.DropDown.Renderer = new ToolStripProfessionalRenderer(new TrayPalette());
            menu.Opening += (sender, args) => FillProfiles();
            menu.Items.Add(trayProfiles);
            menu.Items.Add(trayAction);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выйти", null, (sender, args) => ExitClicked());
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = Theme.Text;
                if (!(item is ToolStripSeparator))
                    item.Padding = new Padding(Px(8), Px(6), Px(8), Px(6));
            }
            var icon = new NotifyIcon { Icon = Icon, Text = Program.Title, ContextMenuStrip = menu };
            icon.DoubleClick += (sender, args) => ShowWindow();
            return icon;
        }

        /// <summary>
        /// Настроить скрытие окна и защиту поля пароля при потере фокуса.
        /// </summary>
        void BindWindowEvents()
        {
            FormClosing += (sender, args) =>
            {
                if (args.CloseReason == CloseReason.UserClosing && !exitRequested)
                {
                    args.Cancel = true;
                    Hide();
                }
            };
            VisibleChanged += (sender, args) =>
            {
                if (Visible)
                    return;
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
                    SetStatus("RECOVER", "Обнаружена блокировка", "Если туннель запущен в другом сеансе, отключите его там. " +
                        "После сбоя нажмите «Восстановить сеть».");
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
        /// Пояснить последствия остановки сервера и снятия защиты.
        /// </summary>
        void GuardHelp()
        {
            Prompt.Tell(this, "Защита сети", "Сессия разрешает только заданные выходы. Прямые маршруты показывают сайтам обычный IP. " +
                "Для HTTP и HTTPS недоступна передача UDP. При отказе сервера действует выбранный порядок замены.\n\n" +
                "После сбоя сетевого процесса блокировка может сохраниться. Нажмите «Восстановить сеть» после остановки туннеля. " +
                "Ручное отключение снимает блокировку. После перезагрузки подключитесь заново.");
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
        /// Согласовать статус подключения в окне, трее и расширении.
        /// </summary>
        /// <param name="tag">Код состояния.</param>
        /// <param name="title">Краткий заголовок.</param>
        /// <param name="text">Пояснение.</param>
        void SetStatus(string tag, string title, string text)
        {
            region.SetTunnel(session != null && !SessionStatus.IsTerminal(tag));
            if (tag == "HELD" || tag == "UNSAFE" || tag == "DEGRADED" || isDisconnecting)
                region.Reset();
            connection.SetCode(tag);
            bool warning = connection.IsWarning;
            bool armed = connection.GuardActive;
            banner.Set(tag, title, text, warning);
            Hint(banner, title + " · " + text);
            Invalidate();
            guard.ForeColor = armed ? Theme.Mint : warning ? Theme.Amber : Theme.Soft;
            guard.Caption = armed ? "Включена" : warning ? "Проверьте сеть" : "Туннель отключён";
            Hint(guard, guard.Text + " · " + guard.Caption);
            guard.Invalidate();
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
            RefreshConnectionActions();
            PerformLayout();
            Invalidate();
        }

        /// <summary>
        /// Согласовать команды подключения в окне и трее.
        /// </summary>
        void RefreshConnectionActions()
        {
            transfer.Enabled = settings != null && !routesUnavailable;
            bool active = session != null;
            connect.Enabled = !isDisconnecting && (!isBusy || active);
            if (isDisconnecting)
                connect.Text = "Отключаем…";
            else if (active)
                connect.Text = "Отключить";
            else
                connect.Text = needsRecovery ? "Восстановить сеть" : routesUnavailable ? "Повторить" : "Подключить";
            connect.Style = needsRecovery ? Surface.Caution : active ? Surface.Connected : Surface.Main;
            connect.AccessibleName = connect.Text;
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
