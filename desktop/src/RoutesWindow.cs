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
        const int RowsPerPage = 5;
        readonly List<RouteEntry> items;
        readonly bool isReadOnly;
        readonly int[] pages = { 0, 0 };
        readonly AppButton proxyButton, directButton, websiteButton, applicationButton, browseButton;
        readonly ServerField domainField, applicationField;
        readonly AppButton[,] moveButtons = new AppButton[2, RowsPerPage], removeButtons = new AppButton[2, RowsPerPage];
        readonly AppButton[] previousPage = new AppButton[2], nextPage = new AppButton[2];
        readonly ToolTip hints = new ToolTip { InitialDelay = 280 };
        readonly RouteEntry[][] columnEntries = new RouteEntry[2][];
        bool isApplicationRule, defaultProxy;
        public TrafficPlan Result
        {
            get; private set;
        }
        TextBox Input
        {
            get
            {
                return isApplicationRule ? applicationField.Input : domainField.Input;
            }
        }
        public RoutesWindow(TrafficPlan plan, bool readOnly = false) : base(808, 654)
        {
            Text = "Маршруты";
            StartPosition = FormStartPosition.CenterParent;
            items = plan.Items.ToList();
            isReadOnly = readOnly;
            CancelButton = ButtonAt("", 752, 15, 38, 38, Close, Surface.Close, Glyph.Close);
            proxyButton = ButtonAt("Через прокси", 439, 75, 171, 38, () => SetDefaultRoute(true), Surface.ChoiceOn, Glyph.Shield, 14);
            directButton = ButtonAt("Напрямую", 614, 75, 161, 38, () => SetDefaultRoute(false), Surface.Choice, Glyph.Right, 14);
            proxyButton.BackColor = directButton.BackColor = Theme.Box;
            websiteButton = ButtonAt("Сайт", 28, 134, 94, 34, () => SelectRuleType(false), Surface.ChoiceOn, Glyph.Globe, 14);
            applicationButton = ButtonAt("Программа", 127, 134, 138, 34, () => SelectRuleType(true), Surface.Choice, Glyph.Apps, 14);
            domainField = Place(new ServerField(scale, "Домен или ссылка", "example.org или ссылка на сайт", 2048, Glyph.Globe, 390), 28, 180, 381, 42);
            applicationField = Place(new ServerField(scale, "Имя программы", "chrome.exe", 255, Glyph.Apps, 330), 28, 180, 327, 42);
            browseButton = ButtonAt("", 361, 180, 48, 42, SelectExecutable, Surface.Secondary, Glyph.Folder);
            SetHint(browseButton, "Выбрать файл программы");
            var addProxy = ButtonAt("Через прокси", 420, 180, 176, 42, () => AddRule(true), Surface.ChoiceOn, Glyph.Plus, 14);
            var addDirect = ButtonAt("Напрямую", 607, 180, 173, 42, () => AddRule(false), Surface.Secondary, Glyph.Plus, 14);
            foreach (var button in new[] { proxyButton, directButton, addProxy, addDirect, browseButton })
                button.Enabled = !isReadOnly;
            domainField.Input.ReadOnly = applicationField.Input.ReadOnly = isReadOnly;
            for (int columnIndex = 0; columnIndex < 2; columnIndex++)
            {
                int column = columnIndex, x = 28 + column * 386;
                for (int row = 0; row < RowsPerPage; row++)
                {
                    int rowIndex = row, y = 282 + 38 * rowIndex;
                    var arrow = moveButtons[column, rowIndex] = ButtonAt("", x + 287, y, 33, 32, () => MoveEntry(column, rowIndex), Surface.Bare, column == 0 ? Glyph.Right : Glyph.Left);
                    var trash = removeButtons[column, rowIndex] = ButtonAt("", x + 322, y, 33, 32, () => RemoveEntry(column, rowIndex), Surface.Bare, Glyph.Remove);
                    SetHint(arrow, column == 0 ? "Перенести в «Напрямую»" : "Перенести в «Через прокси»");
                    SetHint(trash, "Убрать правило");
                    trash.ForeColor = Theme.Rose;
                    arrow.BackColor = trash.BackColor = Theme.Box;
                }
                previousPage[column] = ButtonAt("", x + 9, 478, 42, 30, () => { pages[column]--; RefreshLists(); }, Surface.Bare, Glyph.Left);
                nextPage[column] = ButtonAt("", x + 315, 478, 42, 30, () => { pages[column]++; RefreshLists(); }, Surface.Bare, Glyph.Right);
                previousPage[column].BackColor = nextPage[column].BackColor = Theme.Box;
                SetHint(previousPage[column], "Предыдущая страница");
                SetHint(nextPage[column], "Следующая страница");
            }
            ButtonAt("Проверить правило", 28, 581, 218, 46, Preview, Surface.Secondary, Glyph.Pulse, 14);
            if (!isReadOnly)
                ButtonAt("Отмена", 406, 581, 138, 46, Close, Surface.Bare);
            ButtonAt(isReadOnly ? "Закрыть" : "Сохранить", 556, 581, 224, 46, () => { if (isReadOnly) Close(); else SavePlan(); }, Surface.Main, Glyph.Done, 15);
            SetDefaultRoute(plan.DefaultProxy);
            SelectRuleType(false);
            RefreshLists();
            if (!isReadOnly)
                ActiveControl = domainField.Input;
            MouseMove += (sender, e) =>
            {
                string title = "";
                int row = (e.Y - Px(282)) / Px(38), column = e.X < Px(405) ? 0 : 1;
                if (e.Y >= Px(282) && e.Y < Px(472) && row < RowsPerPage && e.X >= Px(28 + 386 * column) && e.X < Px(311 + 386 * column))
                    title = columnEntries[column].ElementAtOrDefault(pages[column] * RowsPerPage + row)?.Name ?? "";
                if ((hints.GetToolTip(this) ?? "") != title)
                    hints.SetToolTip(this, title);
            };
        }
        void SetHint(Control button, string text)
        {
            button.AccessibleName = text;
            hints.SetToolTip(button, text);
        }
        void SetDefaultRoute(bool proxy)
        {
            defaultProxy = proxy;
            proxyButton.Style = proxy ? Surface.ChoiceOn : Surface.Choice;
            directButton.Style = proxy ? Surface.Choice : Surface.ChoiceOn;
            Invalidate();
        }
        void SelectRuleType(bool isApp)
        {
            isApplicationRule = isApp;
            websiteButton.Style = isApplicationRule ? Surface.Choice : Surface.ChoiceOn;
            applicationButton.Style = isApplicationRule ? Surface.ChoiceOn : Surface.Choice;
            domainField.Visible = !isApplicationRule;
            applicationField.Visible = browseButton.Visible = isApplicationRule;
            if (!isReadOnly)
                Input.Focus();
            Invalidate();
        }
        void SelectExecutable()
        {
            using (var open = new OpenFileDialog { Title = "Выберите программу", Filter = "Приложения Windows (*.exe)|*.exe", CheckFileExists = true, RestoreDirectory = true })
                if (open.ShowDialog(this) == DialogResult.OK)
                    Input.Text = Path.GetFileName(open.FileName);
        }
        void RefreshLists()
        {
            for (int column = 0; column < 2; column++)
            {
                columnEntries[column] = items.Where(x => x.Proxy == (column == 0)).ToArray();
                var list = columnEntries[column];
                pages[column] = Math.Min(pages[column], Math.Max(0, (list.Length - 1) / RowsPerPage));
                previousPage[column].Enabled = pages[column] > 0;
                nextPage[column].Enabled = (pages[column] + 1) * RowsPerPage < list.Length;
                for (int rowIndex = 0; rowIndex < RowsPerPage; rowIndex++)
                    removeButtons[column, rowIndex].Visible = moveButtons[column, rowIndex].Visible = !isReadOnly && pages[column] * RowsPerPage + rowIndex < list.Length;
            }
            Invalidate();
        }
        void AddRule(bool proxy)
        {
            if (isReadOnly)
                return;
            try
            {
                var rule = new RouteEntry(isApplicationRule, proxy, Input.Text);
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
        void MoveEntry(int column, int rowIndex)
        {
            if (isReadOnly)
                return;
            var entry = columnEntries[column][pages[column] * RowsPerPage + rowIndex];
            items.Remove(entry);
            items.Insert(0, entry.Move());
            pages[1 - column] = 0;
            RefreshLists();
        }
        void RemoveEntry(int column, int rowIndex)
        {
            if (isReadOnly)
                return;
            items.Remove(columnEntries[column][pages[column] * RowsPerPage + rowIndex]);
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
        void SavePlan()
        {
            try
            {
                if (domainField.Input.Text.Trim().Length != 0 || applicationField.Input.Text.Trim().Length != 0)
                {
                    SelectRuleType(domainField.Input.Text.Trim().Length == 0);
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
        void DrawList(Graphics g, int column)
        {
            int x = 28 + 386 * column;
            var list = columnEntries[column];
            var accent = column == 0 ? Theme.Mint : Theme.Sky;
            Theme.Rect(g, Area(x, 239, 366, 276), 13 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Symbol(g, column == 0 ? Glyph.Shield : Glyph.Right, Px(x + 24), Px(260), Px(18), accent);
            Theme.Write(g, (column == 0 ? "Через прокси" : "Напрямую") + "   ·   " + list.Length, Area(x + 43, 245, 306, 30), accent, 15 * scale, true);
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(279), Px(x + 352), Px(279), Math.Max(1f, scale));
            if (list.Length == 0)
            {
                Theme.Symbol(g, column == 0 ? Glyph.Shield : Glyph.Routes, Px(x + 183), Px(348), Px(29), Theme.Hint);
                Theme.Write(g, "Нет правил", Area(x + 14, 371, 338, 30), Theme.Soft, 15 * scale, true, Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, "Добавьте сайт или программу выше.", Area(x + 14, 401, 338, 22), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            for (int rowIndex = 0; rowIndex < RowsPerPage; rowIndex++)
            {
                int index = pages[column] * RowsPerPage + rowIndex, y = 282 + 38 * rowIndex;
                if (index >= list.Length)
                    break;
                var entry = list[index];
                Theme.Symbol(g, entry.App ? Glyph.Apps : Glyph.Globe, Px(x + 24), Px(y + 16), Px(16), Theme.Hint);
                Theme.Write(g, entry.Name, Area(x + 43, y, isReadOnly ? 304 : 238, 32), Theme.Text, 14 * scale);
            }
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(474), Px(x + 352), Px(474), Math.Max(1f, scale));
            Theme.Write(g, list.Length == 0 ? "—" : (pages[column] + 1) + " / " + ((list.Length + RowsPerPage - 1) / RowsPerPage),
                Area(x + 58, 478, 250, 30), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (columnEntries[1] == null)
                return;
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Routes, Px(41), Px(36), Px(24), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 290, 42), Theme.Text, 23 * scale, true);
            Theme.Write(g, isReadOnly ? "Для изменений отключите туннель" : "Для всех профилей", Area(372, 17, 362, 36), isReadOnly ? Theme.Amber : Theme.Hint, 14 * scale, false, Theme.Row | TextFormatFlags.Right);
            Theme.Rect(g, Area(28, 69, 752, 50), 12 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, "Остальной трафик", Area(44, 76, 290, 36), Theme.Text, 15 * scale, true);
            Theme.Write(g, isApplicationRule ? "Имя файла .exe во всех папках компьютера." : "Правило охватывает поддомены. Путь в ссылке не учитывается.",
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
        string routeLabel = "Укажите домен, программу или оба значения.", explanation = "Проверка выполняется без запросов к сети.";
        Color accent = Theme.Soft;
        public RoutePreview(TrafficPlan draft) : base(524, 406)
        {
            plan = draft;
            Text = "Проверить правило";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 467, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            domain = Place(new ServerField(scale, "Сайт", "example.org", 2048, Glyph.Globe, 468), 28, 92, 468, 40).Input;
            program = Place(new ServerField(scale, "Программа", "chrome.exe", 255, Glyph.Apps, 468), 28, 172, 468, 40).Input;
            AcceptButton = ButtonAt("Проверить", 28, 329, 468, 48, CheckRule, Surface.Main, Glyph.Pulse, 15);
            domain.TextChanged += ClearResult;
            program.TextChanged += ClearResult;
            ActiveControl = domain;
        }
        void ClearResult(object sender, EventArgs e)
        {
            accent = Theme.Soft;
            routeLabel = "Нажмите «Проверить»";
            explanation = "Проверка выполняется без запросов к сети.";
            Invalidate();
        }
        void CheckRule()
        {
            try
            {
                string applicationName = program.Text.Trim().Length == 0 ? null : RouteEntry.AppName(program.Text);
                string domainName = domain.Text.Trim().Length == 0 ? null : RouteEntry.Domain(domain.Text);
                if (applicationName == null && domainName == null)
                    throw new DisplayError("Введите домен или имя программы.");
                var match = plan.Match(applicationName, domainName);
                bool proxy = match?.Proxy ?? plan.DefaultProxy;
                routeLabel = proxy ? "Через прокси" : "Напрямую";
                accent = proxy ? Theme.Mint : Theme.Sky;
                explanation = match == null ? "Маршрут по умолчанию" : (match.App ? "Программа  ·  " : "Сайт  ·  ") + match.Name;
            }
            catch (DisplayError ex) { accent = Theme.Amber; routeLabel = "Проверьте ввод"; explanation = ex.Message; }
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
            Theme.Write(g, routeLabel, Area(43, 236, 438, 31), accent, 16 * scale, true);
            Theme.Write(g, explanation, Area(43, 265, 438, 40), Theme.Soft, 13 * scale, false, Theme.Wrap);
        }
    }
}
