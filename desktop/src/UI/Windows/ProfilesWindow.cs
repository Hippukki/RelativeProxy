using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class ProfilesWindow : AppWindow
    {
        const int PerPage = 5;
        readonly ProfileSlot[] entries;
        readonly AppButton[] rows = new AppButton[PerPage];
        readonly AppButton previous, next, choose, rename;
        readonly TextBox name;
        readonly Profile draft;
        ProfileSlot current;
        int page;
        public ProfileSlot Selected
        {
            get; private set;
        }
        public ProfilesWindow(ProfileSlot[] slots, ProfileSlot active, Profile input, TrafficPlan plan = null) : base(566, 564)
        {
            Text = "Профили прокси";
            StartPosition = FormStartPosition.CenterParent;
            entries = slots;
            draft = input;
            ButtonAt("Связать устройство", 298, 15, 201, 38, () => { using (var w = new PairWindow(entries, current, plan)) w.ShowDialog(this); }, Surface.Secondary, Glyph.Signal, 13).Enabled = entries.Length > 0 || plan != null;
            current = slots.FirstOrDefault(x => x.Id == active?.Id) ?? slots.FirstOrDefault();
            page = Math.Max(0, Array.IndexOf(slots, current)) / PerPage;
            CancelButton = ButtonAt("", 510, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            for (int i = 0; i < rows.Length; i++)
            {
                int row = i;
                rows[i] = ButtonAt("", 28, 103 + 45 * i, 510, 40, () => SelectRow(row), Surface.Secondary, Glyph.Server, 14);
            }
            previous = ButtonAt("Назад", 28, 333, 104, 34, () => { page--; RefreshList(); }, Surface.Bare, Glyph.Left, 13, false);
            next = ButtonAt("Далее", 434, 333, 104, 34, () => { page++; RefreshList(); }, Surface.Bare, Glyph.Right, 13, false);
            name = Place(new ServerField(scale, "Название профиля", "Название профиля", 28, Glyph.Edit, 317), 28, 402, 317, 42).Input;
            rename = ButtonAt("Переименовать", 357, 402, 181, 42, Rename, Surface.Secondary, Glyph.None, 14);
            ButtonAt("Новый профиль", 28, 482, 238, 54, New, Surface.Secondary, Glyph.Plus, 15);
            choose = ButtonAt("Выбрать", 278, 482, 260, 54, Use, Surface.Main, Glyph.Done, 16);
            RefreshList();
        }
        void SelectRow(int index)
        {
            current = entries[page * PerPage + index];
            RefreshList();
        }
        void RefreshList()
        {
            int start = page * PerPage;
            if (current != null && Array.IndexOf(entries, current) / PerPage != page)
                current = entries[start];
            for (int i = 0; i < PerPage; i++)
            {
                var slot = entries.ElementAtOrDefault(start + i);
                rows[i].Visible = slot != null;
                if (slot == null)
                    continue;
                rows[i].Text = slot.Name;
                rows[i].Style = current == slot ? Surface.ChoiceOn : Surface.Secondary;
                rows[i].IconGlyph = current == slot ? Glyph.Done : Glyph.Server;
            }
            next.Enabled = start + PerPage < entries.Length;
            previous.Enabled = page > 0;
            name.Text = current?.Name ?? "";
            name.ReadOnly = current == null;
            rename.Enabled = choose.Enabled = current != null;
            Invalidate();
        }
        void Rename()
        {
            try
            {
                var entry = ProfileSlot.Create(entries, name.Text, current.Id);
                var value = Credentials.Load(current);
                if (value == null)
                    throw new DisplayError("Профиль не найден.");
                Credentials.Save(value, entry);
                entries[Array.IndexOf(entries, current)] = entry;
                current = entry;
                RefreshList();
            }
            catch (Exception e) { Prompt.Tell(this, "Название не изменено", Session.SafeMessage(e), Notice.Caution); }
        }
        void New()
        {
            using (var form = new NewProfileWindow(entries, draft))
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    Selected = form.CreatedSlot;
                    DialogResult = DialogResult.OK;
                }
        }
        void Use()
        {
            Selected = current;
            DialogResult = DialogResult.OK;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Server, Px(41), Px(35), Px(23), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 231, 42), Theme.Text, 22 * scale, true);
            Theme.Write(g, "Профиль также можно выбрать в меню значка в трее.", Area(27, 62, 514, 26), Theme.Soft, 14 * scale);
            if (entries.Length == 0)
            {
                Theme.Rect(g, Area(28, 103, 510, 220), 14 * scale, Theme.Box, Theme.Stroke, scale);
                Theme.Symbol(g, Glyph.Server, Px(283), Px(169), Px(31), Theme.Hint);
                Theme.Write(g, "Пока нет сохранённых профилей", Area(39, 194, 488, 28), Theme.Text, 16 * scale, true, Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, "Нажмите «Новый профиль», чтобы добавить сервер.", Area(39, 225, 488, 28), Theme.Soft, 14 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            Theme.Write(g, entries.Length == 0 ? "0 профилей" : (page + 1) + " / " + ((entries.Length + PerPage - 1) / PerPage),
                Area(150, 333, 266, 34), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            Theme.Write(g, "Название выбранного профиля", Area(28, 372, 510, 26), Theme.Soft, 14 * scale);
        }
    }

    internal sealed class NewProfileWindow : AppWindow
    {
        readonly ProfileSlot[] slots;
        readonly TextBox name, host, port, user, pass;
        readonly AppButton http, https;
        bool tls;
        public ProfileSlot CreatedSlot
        {
            get; private set;
        }
        public NewProfileWindow(ProfileSlot[] entries, Profile draft) : base(574, 488)
        {
            slots = entries;
            Text = "Новый профиль";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 518, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            name = Field("Название", "Например, Работа", 28, 100, 518, 28, Glyph.Edit);
            http = ButtonAt("HTTP", 286, 156, 111, 38, () => Scheme(false), Surface.Choice);
            https = ButtonAt("HTTPS", 400, 156, 146, 38, () => Scheme(true), Surface.ChoiceOn, Glyph.Lock);
            Scheme(draft?.Scheme != "http");
            host = Field("Адрес сервера", "proxy.example.com", 28, 231, 369, 253, Glyph.Server);
            port = Field("Порт", "8080", 410, 231, 136, 5, Glyph.Port);
            user = Field("Логин", "Имя пользователя", 28, 311, 252, 256, Glyph.User);
            pass = Field("Пароль", "Пароль прокси", 294, 311, 252, 768, Glyph.Key, true);
            if (draft != null)
            {
                host.Text = draft.Host;
                port.Text = draft.Port.ToString();
                user.Text = draft.User;
                pass.Text = draft.Password;
            }
            ButtonAt("Отмена", 28, 408, 180, 51, Close, Surface.Secondary);
            ButtonAt("Сохранить и выбрать", 220, 408, 326, 51, Save, Surface.Main, Glyph.Done, 15);
            ActiveControl = name;
            Deactivate += (sender, e) => ((ServerField)pass.Parent).Reveal(false);
        }
        TextBox Field(string title, string hint, int x, int y, int width, int max, Glyph glyph, bool hidden = false)
        {
            return Place(new ServerField(scale, title, hint, max, glyph, width, hidden), x, y, width, 43).Input;
        }
        void Scheme(bool secure)
        {
            tls = secure;
            http.Style = tls ? Surface.Choice : Surface.ChoiceOn;
            https.Style = tls ? Surface.ChoiceOn : Surface.Choice;
        }
        void Save()
        {
            try
            {
                var entry = ProfileSlot.Create(slots, name.Text);
                var profile = new Profile(tls ? "https" : "http", host.Text, port.Text.Trim(), user.Text, pass.Text);
                Credentials.Save(profile, entry);
                CreatedSlot = entry;
                pass.Clear();
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Prompt.Tell(this, "Профиль не сохранён", Session.SafeMessage(ex), Notice.Caution); }
        }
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
