using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class RoutesWindow : AppWindow
    {
        const int PerPage = 5;
        readonly List<RouteEntry> items;
        readonly bool locked;
        readonly int[] pages = { 0, 0 };
        readonly AppButton useProxy, direct, website, application, file;
        readonly ServerField domainField, appField;
        readonly AppButton[,] move = new AppButton[2, PerPage], remove = new AppButton[2, PerPage];
        readonly AppButton[] prev = new AppButton[2], next = new AppButton[2];
        readonly ToolTip hints = new ToolTip { InitialDelay = 280 };
        readonly RouteEntry[][] lists = new RouteEntry[2][];
        bool app, defaultProxy;
        public TrafficPlan Result
        {
            get; private set;
        }
        TextBox Input
        {
            get
            {
                return app ? appField.Input : domainField.Input;
            }
        }
        public RoutesWindow(TrafficPlan plan, bool readOnly = false) : base(808, 654)
        {
            Text = "Маршруты";
            StartPosition = FormStartPosition.CenterParent;
            items = plan.Items.ToList();
            locked = readOnly;
            CancelButton = ButtonAt("", 752, 15, 38, 38, Close, Surface.Close, Glyph.Close);
            useProxy = ButtonAt("Через прокси", 439, 75, 171, 38, () => Default(true), Surface.ChoiceOn, Glyph.Shield, 14);
            direct = ButtonAt("Напрямую", 614, 75, 161, 38, () => Default(false), Surface.Choice, Glyph.Right, 14);
            useProxy.BackColor = direct.BackColor = Theme.Box;
            website = ButtonAt("Сайт", 28, 134, 94, 34, () => Switch(false), Surface.ChoiceOn, Glyph.Globe, 14);
            application = ButtonAt("Программа", 127, 134, 138, 34, () => Switch(true), Surface.Choice, Glyph.Apps, 14);
            domainField = Place(new ServerField(scale, "Домен или ссылка", "example.org или ссылка на сайт", 2048, Glyph.Globe, 390), 28, 180, 381, 42);
            appField = Place(new ServerField(scale, "Имя программы", "chrome.exe", 255, Glyph.Apps, 330), 28, 180, 327, 42);
            file = ButtonAt("", 361, 180, 48, 42, Pick, Surface.Secondary, Glyph.Folder);
            Hint(file, "Выбрать файл программы");
            var addProxy = ButtonAt("Через прокси", 420, 180, 176, 42, () => Add(true), Surface.ChoiceOn, Glyph.Plus, 14);
            var addDirect = ButtonAt("Напрямую", 607, 180, 173, 42, () => Add(false), Surface.Secondary, Glyph.Plus, 14);
            foreach (var button in new[] { useProxy, direct, addProxy, addDirect, file })
                button.Enabled = !locked;
            domainField.Input.ReadOnly = appField.Input.ReadOnly = locked;
            for (int col = 0; col < 2; col++)
            {
                int c = col, x = 28 + c * 386;
                for (int row = 0; row < PerPage; row++)
                {
                    int r = row, y = 282 + 38 * r;
                    var arrow = move[c, r] = ButtonAt("", x + 287, y, 33, 32, () => MoveEntry(c, r), Surface.Bare, c == 0 ? Glyph.Right : Glyph.Left);
                    var trash = remove[c, r] = ButtonAt("", x + 322, y, 33, 32, () => RemoveEntry(c, r), Surface.Bare, Glyph.Remove);
                    Hint(arrow, c == 0 ? "Перенести в «Напрямую»" : "Перенести в «Через прокси»");
                    Hint(trash, "Убрать правило");
                    trash.ForeColor = Theme.Rose;
                    arrow.BackColor = trash.BackColor = Theme.Box;
                }
                prev[c] = ButtonAt("", x + 9, 478, 42, 30, () => { pages[c]--; RefreshLists(); }, Surface.Bare, Glyph.Left);
                next[c] = ButtonAt("", x + 315, 478, 42, 30, () => { pages[c]++; RefreshLists(); }, Surface.Bare, Glyph.Right);
                prev[c].BackColor = next[c].BackColor = Theme.Box;
                Hint(prev[c], "Предыдущая страница");
                Hint(next[c], "Следующая страница");
            }
            ButtonAt("Проверить правило", 28, 581, 218, 46, Preview, Surface.Secondary, Glyph.Pulse, 14);
            if (!locked)
                ButtonAt("Отмена", 406, 581, 138, 46, Close, Surface.Bare);
            ButtonAt(locked ? "Закрыть" : "Сохранить", 556, 581, 224, 46, () => { if (locked) Close(); else Save(); }, Surface.Main, Glyph.Done, 15);
            Default(plan.DefaultProxy);
            Switch(false);
            RefreshLists();
            if (!locked)
                ActiveControl = domainField.Input;
            MouseMove += (sender, e) =>
            {
                string title = "";
                int row = (e.Y - Px(282)) / Px(38), c = e.X < Px(405) ? 0 : 1;
                if (e.Y >= Px(282) && e.Y < Px(472) && row < PerPage && e.X >= Px(28 + 386 * c) && e.X < Px(311 + 386 * c))
                    title = lists[c].ElementAtOrDefault(pages[c] * PerPage + row)?.Name ?? "";
                if ((hints.GetToolTip(this) ?? "") != title)
                    hints.SetToolTip(this, title);
            };
        }
        void Hint(Control button, string text)
        {
            button.AccessibleName = text;
            hints.SetToolTip(button, text);
        }
        void Default(bool proxy)
        {
            defaultProxy = proxy;
            useProxy.Style = proxy ? Surface.ChoiceOn : Surface.Choice;
            direct.Style = proxy ? Surface.Choice : Surface.ChoiceOn;
            Invalidate();
        }
        void Switch(bool isApp)
        {
            app = isApp;
            website.Style = app ? Surface.Choice : Surface.ChoiceOn;
            application.Style = app ? Surface.ChoiceOn : Surface.Choice;
            domainField.Visible = !app;
            appField.Visible = file.Visible = app;
            if (!locked)
                Input.Focus();
            Invalidate();
        }
        void Pick()
        {
            using (var open = new OpenFileDialog { Title = "Выберите программу", Filter = "Приложения Windows (*.exe)|*.exe", CheckFileExists = true, RestoreDirectory = true })
                if (open.ShowDialog(this) == DialogResult.OK)
                    Input.Text = Path.GetFileName(open.FileName);
        }
        void RefreshLists()
        {
            for (int c = 0; c < 2; c++)
            {
                lists[c] = items.Where(x => x.Proxy == (c == 0)).ToArray();
                var list = lists[c];
                pages[c] = Math.Min(pages[c], Math.Max(0, (list.Length - 1) / PerPage));
                prev[c].Enabled = pages[c] > 0;
                next[c].Enabled = (pages[c] + 1) * PerPage < list.Length;
                for (int r = 0; r < PerPage; r++)
                    remove[c, r].Visible = move[c, r].Visible = !locked && pages[c] * PerPage + r < list.Length;
            }
            Invalidate();
        }
        void Add(bool proxy)
        {
            if (locked)
                return;
            try
            {
                var rule = new RouteEntry(app, proxy, Input.Text);
                var existing = items.FirstOrDefault(x => x.Key == rule.Key);
                if (existing != null)
                {
                    if (existing.Proxy == proxy)
                        throw new DisplayError("Правило уже есть в этом списке.");
                    if (!Prompt.Ask(this, "Перенести правило?", "Сайт или приложение уже есть в другом списке. После переноса маршрут изменится.", "Перенести", Notice.Information))
                        return;
                    items.Remove(existing);
                }
                if (items.Count >= TrafficPlan.Limit)
                    throw new DisplayError("Для обоих списков действует общий лимит в 128 правил.");
                items.Insert(0, rule);
                pages[proxy ? 0 : 1] = 0;
                Input.Clear();
                Input.Focus();
                RefreshLists();
            }
            catch (DisplayError e) { Prompt.Tell(this, "Проверьте правило", e.Message, Notice.Caution); }
        }
        void MoveEntry(int c, int r)
        {
            if (locked)
                return;
            var entry = lists[c][pages[c] * PerPage + r];
            items.Remove(entry);
            items.Insert(0, entry.Move());
            pages[1 - c] = 0;
            RefreshLists();
        }
        void RemoveEntry(int c, int r)
        {
            if (locked)
                return;
            items.Remove(lists[c][pages[c] * PerPage + r]);
            RefreshLists();
        }
        void Preview()
        {
            try
            {
                using (var preview = new RoutePreview(new TrafficPlan(defaultProxy, items)))
                    preview.ShowDialog(this);
            }
            catch (DisplayError e) { Prompt.Tell(this, "Проверьте списки", e.Message, Notice.Caution); }
        }
        void Save()
        {
            try
            {
                if (domainField.Input.Text.Trim().Length != 0 || appField.Input.Text.Trim().Length != 0)
                {
                    Switch(domainField.Input.Text.Trim().Length == 0);
                    throw new DisplayError("Добавьте введённое правило в список или очистите поле.");
                }
                var plan = new TrafficPlan(defaultProxy, items);
                if (plan.Split && !Prompt.Ask(this, "Разрешить прямой выход?",
                    (defaultProxy ? "Трафик из списка «Напрямую»" : "Весь трафик вне правил прокси") +
                    " будет использовать IP вашей сети. Если домен неизвестен, действует правило приложения или маршрут по умолчанию.\n\nСистемный DNS идёт через прокси. Правила общие для всех профилей. Если включена связь с Chrome, расширение получит домены из правил.",
                    "Сохранить правила"))
                    return;
                UserSettings.Save(plan);
                Result = plan;
                DialogResult = DialogResult.OK;
            }
            catch (Exception e) { Prompt.Tell(this, "Правила не сохранены", e is DisplayError ? e.Message : "Проверьте доступ к параметрам пользователя Windows.", Notice.Caution); }
        }
        void DrawList(Graphics g, int c)
        {
            int x = 28 + 386 * c;
            var list = lists[c];
            var accent = c == 0 ? Theme.Mint : Theme.Sky;
            Theme.Rect(g, Area(x, 239, 366, 276), 13 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Symbol(g, c == 0 ? Glyph.Shield : Glyph.Right, Px(x + 24), Px(260), Px(18), accent);
            Theme.Write(g, (c == 0 ? "Через прокси" : "Напрямую") + "   ·   " + list.Length, Area(x + 43, 245, 306, 30), accent, 15 * scale, true);
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(279), Px(x + 352), Px(279), Math.Max(1f, scale));
            if (list.Length == 0)
            {
                Theme.Symbol(g, c == 0 ? Glyph.Shield : Glyph.Routes, Px(x + 183), Px(348), Px(29), Theme.Hint);
                Theme.Write(g, "Нет правил", Area(x + 14, 371, 338, 30), Theme.Soft, 15 * scale, true, Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, "Добавьте сайт или программу выше.", Area(x + 14, 401, 338, 22), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            for (int r = 0; r < PerPage; r++)
            {
                int index = pages[c] * PerPage + r, y = 282 + 38 * r;
                if (index >= list.Length)
                    break;
                var entry = list[index];
                Theme.Symbol(g, entry.App ? Glyph.Apps : Glyph.Globe, Px(x + 24), Px(y + 16), Px(16), Theme.Hint);
                Theme.Write(g, entry.Name, Area(x + 43, y, locked ? 304 : 238, 32), Theme.Text, 14 * scale);
            }
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(474), Px(x + 352), Px(474), Math.Max(1f, scale));
            Theme.Write(g, list.Length == 0 ? "—" : (pages[c] + 1) + " / " + ((list.Length + PerPage - 1) / PerPage),
                Area(x + 58, 478, 250, 30), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (lists[1] == null)
                return;
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Routes, Px(41), Px(36), Px(24), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 290, 42), Theme.Text, 23 * scale, true);
            Theme.Write(g, locked ? "Для изменений отключите туннель" : "Для всех профилей", Area(372, 17, 362, 36), locked ? Theme.Amber : Theme.Hint, 14 * scale, false, Theme.Row | TextFormatFlags.Right);
            Theme.Rect(g, Area(28, 69, 752, 50), 12 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, "Остальной трафик", Area(44, 76, 290, 36), Theme.Text, 15 * scale, true);
            Theme.Write(g, app ? "Имя файла .exe во всех папках компьютера." : "Правило охватывает поддомены. Путь в ссылке не учитывается.",
                Area(273, 134, 507, 34), Theme.Soft, 13 * scale, false, Theme.Row | TextFormatFlags.Right);
            DrawList(g, 0);
            DrawList(g, 1);
            Theme.Write(g, "Сначала учитывается самый точный домен, затем программа. DNS идёт через прокси.", Area(28, 529, 752, 31), Theme.Soft, 14 * scale);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                hints?.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class RoutePreview : AppWindow
    {
        readonly TextBox domain, program;
        readonly TrafficPlan plan;
        string result = "Укажите домен, программу или оба значения.", reason = "Проверка выполняется без запросов к сети.";
        Color accent = Theme.Soft;
        public RoutePreview(TrafficPlan draft) : base(524, 406)
        {
            plan = draft;
            Text = "Проверить правило";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 467, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            domain = Place(new ServerField(scale, "Сайт", "example.org", 2048, Glyph.Globe, 468), 28, 92, 468, 40).Input;
            program = Place(new ServerField(scale, "Программа", "chrome.exe", 255, Glyph.Apps, 468), 28, 172, 468, 40).Input;
            AcceptButton = ButtonAt("Проверить", 28, 329, 468, 48, Check, Surface.Main, Glyph.Pulse, 15);
            domain.TextChanged += Clear;
            program.TextChanged += Clear;
            ActiveControl = domain;
        }
        void Clear(object sender, EventArgs e)
        {
            accent = Theme.Soft;
            result = "Нажмите «Проверить»";
            reason = "Проверка выполняется без запросов к сети.";
            Invalidate();
        }
        void Check()
        {
            try
            {
                string app = program.Text.Trim().Length == 0 ? null : RouteEntry.AppName(program.Text);
                string host = domain.Text.Trim().Length == 0 ? null : RouteEntry.Domain(domain.Text);
                if (app == null && host == null)
                    throw new DisplayError("Введите домен или имя программы.");
                var match = plan.Match(app, host);
                bool proxy = match?.Proxy ?? plan.DefaultProxy;
                result = proxy ? "Через прокси" : "Напрямую";
                accent = proxy ? Theme.Mint : Theme.Sky;
                reason = match == null ? "Маршрут по умолчанию" : (match.App ? "Программа  ·  " : "Сайт  ·  ") + match.Name;
            }
            catch (DisplayError ex) { accent = Theme.Amber; result = "Проверьте ввод"; reason = ex.Message; }
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Write(g, Text, Area(28, 14, 430, 42), Theme.Text, 21 * scale, true);
            Theme.Write(g, "Сайт", Area(28, 60, 468, 26), Theme.Soft, 14 * scale);
            Theme.Write(g, "Программа", Area(28, 140, 468, 26), Theme.Soft, 14 * scale);
            Theme.Rect(g, Area(28, 228, 468, 83), 11 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, result, Area(43, 236, 438, 31), accent, 16 * scale, true);
            Theme.Write(g, reason, Area(43, 265, 438, 40), Theme.Soft, 13 * scale, false, Theme.Wrap);
        }
    }
}
