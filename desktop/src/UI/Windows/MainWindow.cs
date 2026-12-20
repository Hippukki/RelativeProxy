using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed partial class MainWindow : DesktopWindow
    {
        readonly TunnelStatus banner;
        readonly ConnectionStrip readings;
        readonly AppButton logs, help, chrome;
        readonly ChromeRegion region = new ChromeRegion();
        readonly TextBox host, port, user, pass;
        readonly ServerField secret;
        readonly AppButton http, https, connect, test, forget, edit, restore, guard;
        readonly Toggle remember, startup;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem trayAction;
        readonly System.Windows.Forms.Timer wakeTimer;
        readonly ToolTip hints = new ToolTip { InitialDelay = 380, ReshowDelay = 150, AutoPopDelay = 6500 };
        TrayNotice notice;
        readonly Journal journal;
        JournalWindow journalWindow;
        readonly SessionStatus connection = new SessionStatus();
        bool tls = true;
        bool usingSavedLogin, saveLoginOnSuccess;
        bool isBusy, isDisconnecting, exitRequested, needsRecovery;
        Profile saved;
        Session session;

        protected override void Hint(Control c, string text)
        {
            c.AccessibleName = text;
            hints.SetToolTip(c, text);
        }

        AppButton ActionButton(string label, Action action, Surface surface, Glyph glyph = Glyph.None, int size = 14, bool bold = true)
        {
            return ButtonAt(label, 0, 0, 40, 36, action, surface, glyph, size, bold);
        }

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
            catch { startup.Enabled = false; journal.Add(EventId.SettingsUnavailable); }
            startup.Click += (s, e) =>
            {
                try
                {
                    Program.Auto = startup.Checked;
                }
                catch { journal.Add(EventId.SettingsUnavailable); startup.Checked = !startup.Checked; Warn("Не удалось изменить настройку автозапуска."); }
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
            trayAction = new ToolStripMenuItem("Подключить", null, (s, e) => ConnectClicked());
            trayProfiles = new ToolStripMenuItem("Профили");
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
            tray = new NotifyIcon { Icon = Icon, Text = Program.Title, ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += (s, e) => ShowWindow();
            wakeTimer = new System.Windows.Forms.Timer { Interval = 400 };
            wakeTimer.Tick += (s, e) =>
            {
                if (wake.WaitOne(0))
                    ShowWindow();
                region.Tick();
                ChromeColor();
            };
            ChromeColor();
            wakeTimer.Start();
            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && !exitRequested)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            Deactivate += (s, e) => secret.Reveal(false);
            VisibleChanged += (s, e) => { if (!Visible) { secret.Reveal(false); journalWindow?.Hide(); } };
            SetScheme(true);
            SetStatus("OFF", "Отключено", "Для подключения Windows запросит права администратора.");
            LoadSettings();
            try
            {
                if (Guard.Installed())
                {
                    journal.Add(EventId.ExistingBlock);
                    needsRecovery = true;
                    SetStatus("RECOVER", "Обнаружена блокировка", "Если туннель запущен в другом сеансе, отключите его там. После сбоя нажмите «Восстановить сеть».");
                }
            }
            catch { /* The worker verifies WFP again with admin rights. */ }
            RefreshButtons();
            ActiveControl = usingSavedLogin || needsRecovery ? (Control)connect : host;
            if (minimized)
                Shown += (s, e) => BeginInvoke(new Action(Hide));
            built = true;
            ResumeLayout(true);
            PerformLayout();
        }

        // Design units are converted once at the edges of each row. Labels use
        // their field bounds and controls sharing a row never own the same pixels.
        void ChromeColor()
        {
            var color = region.Ready ? Theme.Mint : region.Connected ? Theme.Sky : Theme.Soft;
            if (chrome.ForeColor != color)
                chrome.ForeColor = color;
        }

        void ShowChrome()
        {
            using (var window = new ChromeWindow(region))
                window.ShowDialog(this);
            ChromeColor();
        }

        void ShowJournal()
        {
            if (journalWindow == null || journalWindow.IsDisposed)
                journalWindow = new JournalWindow(journal);
            if (!journalWindow.Visible)
                journalWindow.Show(this);
            journalWindow.Activate();
            journalWindow.BringToFront();
        }

        void ProtocolHelp()
        {
            string note = protocolTip.Length > 0 ? protocolTip + "\n\n" : "";
            Prompt.Tell(this, "HTTP или HTTPS?", note + "Протокол определяет, как клиент подключается к прокси. Для HTTPS серверу нужны TLS и действительный сертификат.\n\nЧерез HTTP-прокси можно открывать HTTPS-сайты. Логин и пароль самого прокси передаются без шифрования.");
        }

        void GuardHelp()
        {
            if (plan.Split)
            {
                Prompt.Tell(this, "Раздельное туннелирование", "Прямые подключения используют IP вашей сети. DNS и проверка IP идут через прокси. При сбое прокси защищённые соединения блокируются.\n\nЕсли сетевой модуль остановится, прямые подключения тоже могут прерваться. Отключите туннель вручную, чтобы вернуть обычный доступ.");
                return;
            }
            Prompt.Tell(this, "Блокировка при обрыве", "TCP-соединения и системные DNS-запросы идут через прокси. UDP блокируется, кроме служебных исключений.\n\nПри обрыве прямой доступ остаётся закрытым. Отключение вручную снимает блокировку. После перезагрузки Windows защиту нужно включить заново.");
        }

        void DismissNotice()
        {
            if (notice != null)
            {
                if (!notice.IsDisposed)
                    notice.Close();
                notice = null;
            }
        }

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

        void Warn(string message)
        {
            ShowWindow();
            Prompt.Tell(this, "Внимание", message, Notice.Caution);
        }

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

        void SetScheme(bool secure)
        {
            tls = secure;
            http.Style = secure ? Surface.Choice : Surface.ChoiceOn;
            https.Style = secure ? Surface.ChoiceOn : Surface.Choice;
            http.AccessibleName = secure ? "HTTP" : "HTTP, выбран";
            https.AccessibleName = secure ? "HTTPS, выбран" : "HTTPS";
        }

        void SetStatus(string tag, string title, string text)
        {
            region.SetTunnel(tag == "ONLINE");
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

        void RefreshButtons()
        {
            RefreshNavigation();
            bool locked = isBusy || usingSavedLogin;
            foreach (var input in new[] { host, port, user, pass })
                input.ReadOnly = locked;
            remember.Enabled = !locked;
            http.Enabled = https.Enabled = !isBusy;
            protocolTip = isBusy
                ? (session == null ? "Смена протокола доступна после завершения операции." :
                   isDisconnecting ? "Дождитесь отключения туннеля." : "Для смены протокола отключите туннель.")
                : usingSavedLogin ? "Для смены протокола нажмите «Изменить»."
                : saved != null ? "Введите логин и пароль. Стрелка отменяет изменения." : "";
            string tip = usingSavedLogin ? "Для смены протокола понадобятся логин и пароль." : "";
            hints.SetToolTip(http, tip.Length > 0 ? tip : "До HTTP-прокси пароль передаётся без шифрования");
            hints.SetToolTip(https, tip.Length > 0 ? tip : "Для прокси с поддержкой TLS");
            Hint(help, (protocolTip.Length == 0 ? "" : protocolTip + " ") + "Как выбрать протокол прокси");
            remember.Visible = !usingSavedLogin;
            remember.Text = saved != null ? "Заменить вход" : "Запомнить вход";
            edit.Visible = forget.Visible = saved != null;
            edit.IconGlyph = usingSavedLogin ? Glyph.Edit : Glyph.Undo;
            edit.Text = usingSavedLogin ? "Изменить" : "";
            edit.ForeColor = usingSavedLogin ? Theme.Mint : Theme.Soft;
            Hint(edit, usingSavedLogin ? "Изменить HTTP/HTTPS, адрес, порт или данные входа" : "Вернуть сохранённый вход");
            edit.Enabled = forget.Enabled = !isBusy;
            restore.Enabled = !isBusy;
            test.Enabled = !isBusy && !needsRecovery;
            bool active = session != null;
            connect.Enabled = !isDisconnecting && (!isBusy || active);
            connect.Text = isDisconnecting ? "Отключаем…" : active ? "Отключить и вернуть сеть" : needsRecovery ? "Восстановить сеть" : "Подключить";
            connect.Style = needsRecovery ? Surface.Caution : Surface.Main;
            connect.IconGlyph = needsRecovery ? Glyph.Undo : Glyph.Power;
            trayAction.Enabled = connect.Enabled;
            trayAction.Text = connect.Text;
            PerformLayout();
            Invalidate();
        }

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
