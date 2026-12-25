// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows.Forms;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Форма создания профиля прокси.
    /// </summary>
    internal sealed class NewProfileWindow : AppWindow
    {
        /// <summary>
        /// Сохранённые профили для проверки названий.
        /// </summary>
        readonly ProfileSlot[] slots;

        /// <summary>
        /// Исходная запись при редактировании без замены её идентификатора.
        /// </summary>
        readonly ProfileSlot original;

        /// <summary>
        /// Поле названия.
        /// </summary>
        readonly TextBox name;

        /// <summary>
        /// Поле адреса сервера.
        /// </summary>
        readonly TextBox host;

        /// <summary>
        /// Поле номера порта.
        /// </summary>
        readonly TextBox port;

        /// <summary>
        /// Поле логина.
        /// </summary>
        readonly TextBox user;

        /// <summary>
        /// Поле пароля.
        /// </summary>
        readonly TextBox pass;

        /// <summary>
        /// Переключатель HTTP.
        /// </summary>
        readonly AppButton http;

        /// <summary>
        /// Переключатель HTTPS.
        /// </summary>
        readonly AppButton https;

        /// <summary>
        /// Признак выбора HTTPS.
        /// </summary>
        bool tls;

        /// <summary>
        /// Ревизия настроек, на которой открыт редактор.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Признак работающего туннеля.
        /// </summary>
        readonly bool running;

        /// <summary>
        /// Выбор сохранения только после успешной проверки.
        /// </summary>
        readonly Toggle remember;

        /// <summary>
        /// Снимок ручного входа или отсутствие при обычном сохранении.
        /// </summary>
        public ClientSettings Login { get; private set; }

        /// <summary>
        /// Запомнить введённые данные после подтверждения выбранного выхода.
        /// </summary>
        public bool Remember => remember.Checked;

        /// <summary>
        /// Заполнить форму создания или редактирования профиля.
        /// </summary>
        /// <param name="data">Исходная ревизия профилей.</param>
        /// <param name="current">Изменяемая запись или отсутствие для новой.</param>
        /// <param name="running">Признак работающего туннеля.</param>
        public NewProfileWindow(ClientSettings data, ConnectionRecord current, bool running) : base(574, 580)
        {
            settings = data;
            this.running = running;
            var draft = current?.Server.Proxy();
            var edit = current == null ? null : new ProfileSlot(current.Slot, current.Name);
            slots = data.Connections
                .Where(connection => connection.Manual)
                .Select(connection => new ProfileSlot(connection.Slot, connection.Name)).ToArray();
            original = edit;
            Text = edit == null ? "Новый профиль" : "Изменить профиль";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 518, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            name = Field("Название", "Например, Работа", 28, 100, 518, 28, Glyph.Edit);
            name.Text = edit?.Name ?? "";
            http = ButtonAt("HTTP", 286, 156, 111, 38, () => Scheme(false), Surface.Choice);
            https = ButtonAt("HTTPS", 400, 156, 146, 38, () => Scheme(true), Surface.ChoiceOn, Glyph.Lock);
            Scheme(draft?.Scheme != "http");
            host = Field("Адрес сервера", "proxy.example.com", 28, 231, 369, 253, Glyph.Server);
            port = Field("Порт", "8080", 410, 231, 136, 5, Glyph.Port);
            user = Field("Логин", "Имя пользователя", 28, 311, 252, 256, Glyph.User);
            user.UseSystemPasswordChar = true;
            pass = Field("Пароль", "Пароль прокси", 294, 311, 252, 768, Glyph.Key, true);
            if (draft != null)
            {
                host.Text = draft.Host;
                port.Text = draft.Port.ToString();
                user.Text = draft.User;
                pass.Text = draft.Password;
            }
            ButtonAt("", 238, 156, 38, 38, () => Prompt.Tell(this, "HTTP или HTTPS?",
                "Выберите протокол самого прокси. HTTPS требует действительного сертификата. " +
                    "При HTTP данные входа передаются серверу без шифрования."), Surface.Bare, Glyph.Info)
                .AccessibleName = "Как выбрать протокол";
            remember = Place(new Toggle(scale, "Сохранить после успешного входа"), 28, 404, 336, 38);
            remember.Enabled = !running;
            ButtonAt("Проверить", 392, 404, 154, 38, CheckInput, Surface.Secondary, Glyph.Pulse).Enabled = !running;
            ButtonAt("Отмена", 28, 506, 105, 46, Close, Surface.Secondary);
            ButtonAt("Подключить", 143, 506, 166, 46, () => Submit(true), Surface.Secondary, Glyph.Power).Enabled = !running;
            AcceptButton = ButtonAt(edit == null ? "Сохранить и выбрать" : "Сохранить",
                319, 506, 227, 46, () => Submit(false), Surface.Main, Glyph.Done);
            ((AppButton)CancelButton).AccessibleName = "Закрыть";
            ActiveControl = name;
            Deactivate += (sender, args) => ((ServerField)pass.Parent).Reveal(false);
        }

        /// <summary>
        /// Разместить подписанное поле ввода.
        /// </summary>
        /// <param name="title">Название поля.</param>
        /// <param name="hint">Подсказка.</param>
        /// <param name="left">Левый край.</param>
        /// <param name="top">Верхний край.</param>
        /// <param name="width">Ширина поля.</param>
        /// <param name="max">Ограничение длины.</param>
        /// <param name="glyph">Значок.</param>
        /// <param name="hidden">Признак скрытия текста.</param>
        /// <returns>Редактор значения.</returns>
        TextBox Field(string title, string hint, int left, int top, int width, int max, Glyph glyph, bool hidden = false)
        {
            return Place(new ServerField(scale, title, hint, max, glyph, width, hidden), left, top, width, 43).Input;
        }

        /// <summary>
        /// Обновить выбранный протокол.
        /// </summary>
        /// <param name="secure">Признак подключения по HTTPS.</param>
        void Scheme(bool secure)
        {
            tls = secure;
            http.Style = tls ? Surface.Choice : Surface.ChoiceOn;
            https.Style = tls ? Surface.ChoiceOn : Surface.Choice;
        }

        /// <summary>
        /// Проверить введённые данные стандартным валидатором профиля.
        /// </summary>
        /// <returns>Параметры для входа.</returns>
        Profile ReadInput() => new Profile(tls ? "https" : "http", host.Text, port.Text.Trim(), user.Text, pass.Text);

        /// <summary>
        /// Проверить CONNECT до запуска TUN, не сохраняя введённые данные.
        /// </summary>
        async void CheckInput()
        {
            try
            {
                var profile = ReadInput();
                if (original != null)
                {
                    var existing = settings.Connections.Single(connection => connection.Slot == original.Id);
                    if (TrafficStorage.Closed(settings).Contains(existing.Id))
                        throw new DisplayError("Проверка остановлена по лимиту. Откройте раздел «Трафик».");
                }
                if (profile.Scheme == "http" && !Prompt.Ask(this, "Проверка HTTP",
                    "Пароль передаётся до прокси без шифрования.", "Проверить"))
                    return;
                Enabled = false;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Task.Run(() => Probe.CheckProxy(profile, profile.Resolve()));
                if (!IsDisposed)
                {
                    Enabled = true;
                    Prompt.Tell(this, "Прокси отвечает", "Сервер принял CONNECT за " + clock.ElapsedMilliseconds + " мс. Сеть не менялась.");
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    Enabled = true;
                    Prompt.Tell(this, "Проверка не пройдена", Session.SafeMessage(ex), Notice.Caution);
                }
            }
        }

        /// <summary>
        /// Разделить сохранение, разовое подключение и сохранение после подтверждённого входа.
        /// </summary>
        /// <param name="connect">Запустить туннель сразу после проверки формы.</param>
        void Submit(bool connect)
        {
            try
            {
                var profile = ReadInput();
                var entry = connect && (!Remember || string.IsNullOrWhiteSpace(name.Text))
                    ? original
                    : ProfileSlot.Create(slots, name.Text, original?.Id ?? 0);
                var next = settings.WithLogin(profile, entry, !connect || Remember);
                if (!connect && original != null)
                    next.ActiveId = settings.ActiveId;
                if (connect && !new SessionPlan(next).Servers.ContainsKey(next.ActiveId))
                    throw new DisplayError("Этот профиль не входит в действующие правила. " +
                        "Сохраните его и выберите режим одного подключения.");
                string id = entry == null ? next.ActiveId : next.Connections.Single(connection => connection.Slot == entry.Id).Id;
                if (!RouteReview.Confirm(this, settings, next, null, running, id))
                    return;
                if (connect)
                    Login = next;
                else
                    UserSettings.Save(next);
                pass.Clear();
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                Prompt.Tell(this, "Профиль не сохранён", Session.SafeMessage(ex), Notice.Caution);
            }
        }

        /// <summary>
        /// Нарисовать подписи полей и сведения о хранении данных.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            var graphics = eventArgs.Graphics;
            Theme.Line(graphics, Theme.Stroke, 0, Px(63), Width, Px(63), scale);
            Theme.Line(graphics, Theme.Stroke, 0, Px(491), Width, Px(491), scale);
            Theme.Symbol(graphics, Glyph.Server, Px(41), Px(36), Px(24), Theme.Mint);
            Theme.Write(graphics, Text, Area(64, 14, 231, 42), Theme.Text, 22 * scale, true);
            Theme.Write(graphics, "Название профиля", Area(28, 70, 480, 26), Theme.Soft, 14 * scale);
            Theme.Write(graphics, "Протокол прокси", Area(28, 156, 242, 38), Theme.Text, 15 * scale, true);
            Theme.Write(graphics, "Адрес сервера", Area(28, 202, 350, 24), Theme.Soft, 14 * scale);
            Theme.Write(graphics, "Порт", Area(410, 202, 130, 24), Theme.Soft, 14 * scale);
            Theme.Write(graphics, "Логин", Area(28, 282, 252, 24), Theme.Soft, 14 * scale);
            Theme.Write(graphics, "Пароль", Area(294, 282, 252, 24), Theme.Soft, 14 * scale);
            Theme.Write(graphics, "Для сохранения используется диспетчер учётных данных Windows.",
                Area(28, 363, 518, 28), Theme.Hint, 14 * scale);
            Theme.Write(graphics, running ? "Отключите туннель для проверки или разового входа." :
                "«Подключить» без флажка — разовый вход. Название не требуется.",
                Area(28, 452, 518, 42), Theme.Soft, 14 * scale, false, Theme.Wrap);
        }
    }
}
