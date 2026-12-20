using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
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
        bool tls = true, usingSavedLogin, isBusy, hasBeenOnline, isDisconnecting, exitRequested, needsRecovery, saveLoginOnSuccess;
        Profile saved;
        Session session;
        string statusCode = "OFF";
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
        bool built;
        Rectangle schemeArea, profileLabel, section, protocolNote;
        string protocolTip = "";
        int contentLeft, contentRight, ruleY;
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!built || WindowState == FormWindowState.Minimized)
                return;
            int width = (int)Math.Round(ClientSize.Width / scale), height = (int)Math.Round(ClientSize.Height / scale);
            if (width < 600 || height < 560)
                return;
            int margin = Math.Min(40, width / 25);
            bool wide = width >= 1100;
            int content = Math.Min(wide ? 1300 : 918, width - 2 * margin);
            int start = (width - content) / 2;
            contentLeft = Px(start);
            contentRight = Px(start + content);
            logs.SetBounds(WindowButtonLeft - Px(123), (Px(TitleHeight) - Px(38)) / 2, Px(114), Px(38));

            int x, w, y, h, bottom;
            if (wide)
            {
                int left = (int)(content * .402f);
                h = Math.Min(484, (int)Math.Round((height - 60) * .668));
                y = (height - h) / 2 + 30;
                profiles.Bounds = Area(start, y - 56, left, 42);
                routes.Bounds = Area(start + left + 32, y - 56, content - left - 32, 42);
                x = start + left + 32;
                w = content - left - 32;
                int top = h * 49 / 100;
                banner.Bounds = Area(start, y, left, top);
                readings.Bounds = Area(start, y + top + 16, left, h - top - 16);
                bottom = y + h + 25;
            }
            else
            {
                int board = Math.Min(860, height - 60), center = (height - board + 60) / 2;
                int nav = center - 60 + TitleHeight, col = (content - 16) / 2;
                profiles.Bounds = Area(start, nav, col, 43);
                routes.Bounds = Area(start + col + 16, nav, content - col - 16, 43);
                float r = board / 752f;
                x = start;
                w = content;
                y = center + (int)Math.Round(340 * r);
                h = (int)Math.Round(334 * r);
                int top = center + TitleHeight, stripY = center + (int)Math.Round(240 * r);
                banner.Bounds = Area(x, top, w, stripY - top - (int)Math.Round(12 * r));
                readings.Bounds = Area(x, stripY, w, (int)Math.Round(80 * r));
                bottom = y + h + (int)Math.Round(18 * r);
            }
            LayoutFields(x, y, w, h);
            ruleY = Px(bottom);
            int foot = bottom + Math.Max(5, Math.Min(16, (height - bottom - 36) / 2));
            guard.Bounds = Area(start - 6, foot, 214, 36);
            chrome.Bounds = Area(start + (content - 152) / 2 + 10, foot, 152, 36);
            restore.Bounds = Area(start + content - 174, foot, 180, 36);
            Invalidate();
        }

        void LayoutFields(int x, int y, int width, int h)
        {
            int gap = 18, col = (width - gap) / 2, right = x + col + gap, end = x + width, portWidth = Math.Max(136, width / 4);
            Func<int, int> row = offset => y + (int)Math.Round(h * offset / 334f);
            int choiceHeight = Math.Min(48, Math.Max(36, row(44) - y));
            int choiceX = end - 218, center = y + choiceHeight / 2;
            bool note = protocolTip.Length != 0;
            int titleY = center - (note ? 11 : 0);
            section = Area(x, titleY - 13, 191, 26);
            help.Bounds = Area(x + 194, titleY - 13, 30, 26);
            protocolNote = Area(x + 1, center + 2, choiceX - x - 10, 20);
            schemeArea = Area(choiceX, y, 218, choiceHeight);
            http.Bounds = Area(choiceX + 5, y + 5, 91, choiceHeight - 10);
            https.Bounds = Area(choiceX + 99, y + 5, 114, choiceHeight - 10);
            int fieldHeight = Math.Min(55, row(129) - row(81));
            int first = row(81), second = row(165);
            host.Parent.Bounds = Area(x, first, width - portWidth - gap, fieldHeight);
            port.Parent.Bounds = Area(end - portWidth, first, portWidth, fieldHeight);
            user.Parent.Bounds = Area(x, second, col, fieldHeight);
            secret.Bounds = Area(right, second, end - right, fieldHeight);

            int optionHeight = Math.Min(40, row(263) - row(225)), optionY = row(244) - optionHeight / 2;
            int editWidth = usingSavedLogin ? 110 : optionHeight;
            int actionOffset = Math.Min(col - editWidth - optionHeight - 6, usingSavedLogin ? 150 : 192);
            edit.Bounds = Area(x + actionOffset, optionY, editWidth, optionHeight);
            forget.Bounds = Area(x + actionOffset + editWidth + 5, optionY, optionHeight, optionHeight);
            profileLabel = Area(x, optionY, actionOffset - 4, optionHeight);
            remember.Bounds = Area(x, optionY, saved != null ? actionOffset - 4 : col, optionHeight);
            startup.Bounds = Area(right, optionY, end - right, optionHeight);
            int buttonHeight = Math.Min(62, row(334) - row(280)), testWidth = width / 3;
            test.Bounds = Area(x, y + h - buttonHeight, testWidth, buttonHeight);
            connect.Bounds = Area(x + testWidth + gap, y + h - buttonHeight, width - testWidth - gap, buttonHeight);
        }
        void FieldLabel(Graphics g, Control field, string text)
        {
            int labelH = Px(ClientSize.Height < Px(680) ? 21 : 25);
            Theme.Write(g, text, new Rectangle(field.Left + Px(2), field.Top - labelH - Px(1), field.Width - Px(4), labelH),
                Theme.Soft, 14 * scale);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!built)
                return;
            var g = e.Graphics;
            int middle = Px(TitleHeight * .5f), logo = Px(30), titleX = Px(71);
            Theme.Symbol(g, Glyph.Logo, Px(41), middle, logo, Theme.Text);
            using (var face = Theme.Font(20 * scale, true))
            {
                var width = TextRenderer.MeasureText(g, "Relative Proxy", face, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, "Relative Proxy", face, new Rectangle(titleX, middle - Px(20), width + Px(6), Px(40)), Theme.Text, Theme.Row);
                int versionX = titleX + width + Px(12);
                if (versionX + Px(60) < logs.Left)
                    Theme.Write(g, "v0.6.2", new Rectangle(versionX, middle - Px(18), Px(60), Px(39)), Theme.Hint, 13 * scale);
            }
            Theme.Write(g, "Параметры прокси", section, Theme.Text,
                Theme.FittedSize(g, "Параметры прокси", section.Width, 18 * scale, 16 * scale), true);
            if (protocolTip.Length > 0)
                Theme.Write(g, protocolTip, protocolNote, isBusy ? Theme.Hint : Theme.Soft,
                    Theme.FittedSize(g, protocolTip, protocolNote.Width, 13 * scale, 11 * scale, false));
            Theme.Rect(g, schemeArea, 12 * scale, Theme.Box, Theme.Stroke, scale);
            FieldLabel(g, host.Parent, "Адрес сервера");
            FieldLabel(g, port.Parent, "Порт");
            FieldLabel(g, user.Parent, "Логин");
            FieldLabel(g, secret, "Пароль");
            Theme.Line(g, Theme.Raised, contentLeft, ruleY, contentRight, ruleY, Math.Max(1f, scale));
            if (usingSavedLogin)
            {
                Theme.Symbol(g, Glyph.Lock, profileLabel.Left + Px(11), profileLabel.Top + profileLabel.Height / 2, Px(19), Theme.Mint);
                var caption = profileLabel;
                caption.X += Px(29);
                caption.Width -= Px(29);
                Theme.Write(g, "Вход сохранён", caption, Theme.Soft,
                    Theme.FittedSize(g, "Вход сохранён", caption.Width, 14 * scale, 11 * scale, false));
            }
        }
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
            if (tag != "ONLINE" || statusCode != "ONLINE")
                readings.Reset(tag == "ONLINE");
            statusCode = tag;
            bool warning = tag == "ERROR" || tag == "HELD" || tag == "UNSAFE" || tag == "RECOVER" || tag == "DEGRADED";
            bool armed = tag == "GUARD" || tag == "AUTH" || tag == "STARTING" || tag == "ONLINE" || tag == "HELD";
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
        void Forget()
        {
            if (isBusy || saved == null)
                return;
            if (!Prompt.Ask(this, "Удалить сохранённый вход?", "Адрес, логин и пароль будут удалены из диспетчера учётных данных Windows. Для следующего входа понадобятся данные прокси.", "Удалить", Notice.Error))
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
            catch { journal.Add(EventId.CredentialDeleteFailed); Warn("Не удалось удалить сохранённый вход."); }
        }
        Profile ReadInput()
        {
            if (usingSavedLogin)
                return saved;
            return new Profile(tls ? "https" : "http", host.Text, port.Text.Trim(), user.Text, pass.Text);
        }
        bool Confirm(Profile p)
        {
            return p.Scheme != "http" || Prompt.Ask(this, "Подключение по HTTP",
                "Логин и пароль прокси передаются без шифрования. Их могут прочитать при перехвате трафика между компьютером и сервером.", "Продолжить по HTTP");
        }
        async void CheckClicked()
        {
            if (isBusy)
                return;
            try
            {
                var p = ReadInput();
                if (!Confirm(p))
                    return;
                isBusy = true;
                RefreshButtons();
                SetStatus("STAGE", "Проверяем прокси", "Проверяем CONNECT к 1.1.1.1:443. Настройки сети не меняются.");
                journal.Add(p.Scheme == "https" ? EventId.TestHttps : EventId.TestHttp);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                await Task.Run(() => Probe.CheckProxy(p, p.Resolve()));
                journal.Add(new Diagnostic(EventId.TestOk, 0, sw.ElapsedMilliseconds));
                SetStatus("TEST", "Прокси отвечает", "Прокси принял запрос CONNECT. Туннель отключён.");
            }
            catch (Exception ex) { journal.Error(ex); SetStatus("ERROR", "Проверка не пройдена", Session.SafeMessage(ex)); }
            finally { isBusy = false; RefreshButtons(); }
        }
        void UpdateSession(string kind, string msg, Profile p)
        {
            if (kind == "TRACE")
            {
                Diagnostic trace;
                if (Diagnostic.TryDecode(msg, out trace))
                    journal.Add(trace);
                return;
            }
            if (isDisconnecting && kind != "STOPPED" && kind != "ERROR" && kind != "RECOVER")
                return;
            switch (kind)
            {
                case "EXIT_IP":
                    if (statusCode == "ONLINE")
                    {
                        var info = ExitInfo.Decode(msg);
                        readings.SetExit(info);
                        region.SetExit(info);
                    }
                    break;
                case "PING":
                    if (statusCode == "ONLINE")
                        readings.SetLatency(msg);
                    break;
                case "STAGE":
                    journal.Add(EventId.WorkerConnected);
                    SetStatus(kind, "Подготовка", msg);
                    break;
                case "GUARD":
                    journal.Add(EventId.WfpArmed);
                    SetStatus(kind, "Прямой выход закрыт", msg);
                    break;
                case "AUTH":
                    journal.Add(EventId.ProxyAccepted);
                    if (saveLoginOnSuccess)
                    {
                        try
                        {
                            SaveLogin(p);
                        }
                        catch { journal.Add(EventId.CredentialSaveFailed); Warn("Вход выполнен. Windows не удалось сохранить данные."); }
                        saveLoginOnSuccess = false;
                    }
                    SetStatus(kind, "Вход выполнен", msg);
                    break;
                case "STARTING":
                    if (statusCode != "STARTING")
                        journal.Add(EventId.TunnelReady);
                    SetStatus(kind, "Подключение", msg);
                    break;
                case "ONLINE":
                    journal.Add(EventId.Online);
                    hasBeenOnline = true;
                    SetStatus(kind, "Подключено", msg);
                    break;
                case "DEGRADED":
                    journal.Add(EventId.Degraded);
                    SetStatus(kind, "Связь не подтверждена", msg);
                    break;
                case "HELD":
                    journal.Add(EventId.AccessBlocked);
                    SetStatus(kind, "Выход заблокирован", msg);
                    break;
                case "UNSAFE":
                    journal.Add(EventId.ProtectionUnverified);
                    SetStatus(kind, "Защита не подтверждена", msg);
                    break;
                case "STOPPED":
                    journal.Add(EventId.Stopped);
                    SetStatus("OFF", "Отключено", msg);
                    needsRecovery = false;
                    break;
                case "RECOVER":
                    journal.Add(EventId.RecoveryRequired);
                    needsRecovery = true;
                    SetStatus(kind, "Проверьте блокировку", msg);
                    break;
                case "ERROR":
                    journal.Add(EventId.SessionFailed);
                    SetStatus(kind, "Ошибка подключения", msg);
                    break;
            }
        }
        async void ConnectClicked()
        {
            if (!Enabled)
                return;
            if (session != null)
            {
                if (isDisconnecting)
                    return;
                journal.Add(EventId.UserDisconnect);
                isDisconnecting = true;
                RefreshButtons();
                SetStatus("STAGE", "Отключение", "Завершаем сетевой процесс и снимаем блокировку.");
                session.Disconnect();
                return;
            }
            if (isBusy)
                return;
            if (needsRecovery)
            {
                RestoreClicked();
                return;
            }
            if (routesUnavailable)
            {
                ShowWindow();
                ShowRoutes();
                return;
            }
            ShowWindow();
            Profile p;
            try
            {
                p = ReadInput();
            }
            catch (Exception ex) { journal.Error(ex); SetStatus("ERROR", "Проверьте поля", Session.SafeMessage(ex)); return; }
            if (!Confirm(p))
                return;
            isBusy = true;
            isDisconnecting = false;
            hasBeenOnline = false;
            saveLoginOnSuccess = !usingSavedLogin && remember.Checked;
            journal.Add(p.Scheme == "https" ? EventId.StartHttps : EventId.StartHttp);
            var current = new Session();
            session = current;
            RefreshButtons();
            SetStatus("STAGE", "Ожидаем разрешения", "Windows запросит права для TUN и блокировки прямого выхода.");
            try
            {
                await Task.Run(() => current.Run(p, plan, (code, message) => Invoke(new Action(() => UpdateSession(code, message, p)))));
            }
            catch (Win32Exception w) when (w.NativeErrorCode == 1223)
            {
                journal.Add(EventId.ElevationCancelled);
                SetStatus("OFF", "Подключение отменено", "Права не предоставлены. Сеть не менялась.");
            }
            catch (Exception ex)
            {
                journal.Error(ex);
                needsRecovery = !(ex is DisplayError) || hasBeenOnline || statusCode == "GUARD" || statusCode == "AUTH" || statusCode == "STARTING" || statusCode == "DEGRADED";
                SetStatus(needsRecovery ? "RECOVER" : "ERROR", needsRecovery ? "Проверьте блокировку" : "Не удалось подключиться",
                    needsRecovery ? "Связь с сетевым процессом потеряна. Для прямого доступа нажмите «Восстановить сеть»." : Session.SafeMessage(ex));
            }
            finally
            {
                session = null;
                isDisconnecting = isBusy = false;
                if (!usingSavedLogin && hasBeenOnline)
                    pass.Clear();
                RefreshButtons();
                if (exitRequested && !needsRecovery)
                    Close();
                else
                    exitRequested = false;
            }
        }
        async void RestoreClicked()
        {
            if (isBusy)
                return;
            isBusy = true;
            RefreshButtons();
            try
            {
                journal.Add(EventId.RestoreRequested);
                int code = Program.Admin() ? Program.Recover() : await Task.Run(() => Program.Recover());
                journal.Add(code == 0 ? EventId.RestoreOk : code == 2 ? EventId.RestoreCancelled : EventId.RestoreFailed);
                if (code == 0)
                {
                    needsRecovery = false;
                    SetStatus("OFF", "Блокировка снята", "Действуют обычные сетевые настройки Windows.");
                }
                else if (code != 2)
                    SetStatus("RECOVER", "Не удалось восстановить сеть", "Завершите активный туннель или перезагрузите Windows.");
            }
            catch (Win32Exception w) when (w.NativeErrorCode == 1223) { journal.Add(EventId.ElevationCancelled); }
            catch (Exception ex) { journal.Error(ex); Warn(Session.SafeMessage(ex)); }
            finally { isBusy = false; RefreshButtons(); }
        }
        void ExitClicked()
        {
            if (!Enabled || isDisconnecting)
                return;
            if (isBusy && session == null)
            {
                ShowWindow();
                return;
            }
            if (session != null)
            {
                ShowWindow();
                var closing = session;
                if (!Prompt.Ask(this, "Выйти из Relative Proxy?", "Программа отключит туннель и снимет блокировку. Windows снова сможет подключаться к интернету напрямую.", "Отключить и выйти"))
                    return;
                if (session != closing || isDisconnecting)
                    return;
                exitRequested = true;
                ConnectClicked();
                return;
            }
            exitRequested = true;
            Close();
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
