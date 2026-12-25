// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows.Forms;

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
        /// Сохранённая запись нового профиля.
        /// </summary>
        public ProfileSlot CreatedSlot { get; private set; }

        /// <summary>
        /// Заполнить форму создания профиля.
        /// </summary>
        /// <param name="entries">Существующие записи.</param>
        /// <param name="draft">Начальные параметры из главного окна.</param>
        /// <param name="edit">Редактируемая ячейка либо отсутствие для нового профиля.</param>
        public NewProfileWindow(ProfileSlot[] entries, Profile draft, ProfileSlot edit = null) : base(574, 488)
        {
            slots = entries;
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
            ButtonAt("Отмена", 28, 408, 180, 51, Close, Surface.Secondary);
            AcceptButton = ButtonAt(edit == null ? "Сохранить и выбрать" : "Сохранить", 220, 408, 326, 51, Save, Surface.Main, Glyph.Done, 15);
            ActiveControl = name;
            Deactivate += (sender, e) => ((ServerField)pass.Parent).Reveal(false);
        }

        /// <summary>
        /// Разместить подписанное поле ввода.
        /// </summary>
        /// <param name="title">Название поля.</param>
        /// <param name="hint">Подсказка.</param>
        /// <param name="x">Левый край.</param>
        /// <param name="y">Верхний край.</param>
        /// <param name="width">Ширина поля.</param>
        /// <param name="max">Ограничение длины.</param>
        /// <param name="glyph">Значок.</param>
        /// <param name="hidden">Признак скрытия текста.</param>
        /// <returns>Редактор значения.</returns>
        TextBox Field(string title, string hint, int x, int y, int width, int max, Glyph glyph, bool hidden = false)
        {
            return Place(new ServerField(scale, title, hint, max, glyph, width, hidden), x, y, width, 43).Input;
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
        /// Проверить данные и сохранить новый профиль.
        /// </summary>
        void Save()
        {
            try
            {
                var entry = ProfileSlot.Create(slots, name.Text, original?.Id ?? 0);
                var profile = new Profile(tls ? "https" : "http", host.Text, port.Text.Trim(), user.Text, pass.Text);
                UserSettings.Save(profile, entry, select: original == null);
                CreatedSlot = entry;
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
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Server, Px(41), Px(36), Px(24), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 231, 42), Theme.Text, 22 * scale, true);
            Theme.Write(g, "Название профиля", Area(28, 70, 480, 26), Theme.Soft, 14 * scale);
            Theme.Write(g, "Протокол прокси", Area(28, 156, 242, 38), Theme.Text, 15 * scale, true);
            Theme.Write(g, "Адрес сервера", Area(28, 202, 350, 24), Theme.Soft, 14 * scale);
            Theme.Write(g, "Порт", Area(410, 202, 130, 24), Theme.Soft, 14 * scale);
            Theme.Write(g, "Логин", Area(28, 282, 252, 24), Theme.Soft, 14 * scale);
            Theme.Write(g, "Пароль", Area(294, 282, 252, 24), Theme.Soft, 14 * scale);
            Theme.Write(g, "Данные хранятся в диспетчере учётных данных Windows.", Area(28, 363, 518, 28), Theme.Hint, 14 * scale);
        }
    }
}
