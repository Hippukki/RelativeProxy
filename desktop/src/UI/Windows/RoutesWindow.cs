// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно редактирования и просмотра маршрутов.
    /// </summary>
    internal sealed class RoutesWindow : AppWindow
    {
        /// <summary>
        /// Количество строк на странице.
        /// </summary>
        const int RowsPerPage = RoutePage.Size;

        /// <summary>
        /// Начало первой колонки.
        /// </summary>
        const int FirstColumnX = 28;

        /// <summary>
        /// Расстояние между началами колонок.
        /// </summary>
        const int ColumnSpacing = 386;

        /// <summary>
        /// Верхняя граница первой строки.
        /// </summary>
        const int FirstRowY = 282;

        /// <summary>
        /// Высота строки списка.
        /// </summary>
        const int RowHeight = 38;

        /// <summary>
        /// Общий черновик двух списков.
        /// </summary>
        readonly RouteEditor editor;

        /// <summary>
        /// Признак открытия без разрешения на изменения.
        /// </summary>
        readonly bool isReadOnly;

        /// <summary>
        /// Выбор прокси по умолчанию.
        /// </summary>
        readonly AppButton proxyButton;

        /// <summary>
        /// Выбор прямого маршрута по умолчанию.
        /// </summary>
        readonly AppButton directButton;

        /// <summary>
        /// Кнопка ввода сайта.
        /// </summary>
        readonly AppButton websiteButton;

        /// <summary>
        /// Кнопка ввода программы.
        /// </summary>
        readonly AppButton applicationButton;

        /// <summary>
        /// Кнопка выбора исполняемого файла.
        /// </summary>
        readonly AppButton browseButton;

        /// <summary>
        /// Поле домена или ссылки.
        /// </summary>
        readonly ServerField domainField;

        /// <summary>
        /// Поле имени программы.
        /// </summary>
        readonly ServerField applicationField;

        /// <summary>
        /// Кнопки переноса между колонками.
        /// </summary>
        readonly AppButton[,] moveButtons = new AppButton[2, RowsPerPage];

        /// <summary>
        /// Кнопки удаления правил.
        /// </summary>
        readonly AppButton[,] removeButtons = new AppButton[2, RowsPerPage];

        /// <summary>
        /// Кнопки предыдущих страниц.
        /// </summary>
        readonly AppButton[] previousPage = new AppButton[2];

        /// <summary>
        /// Кнопки следующих страниц.
        /// </summary>
        readonly AppButton[] nextPage = new AppButton[2];

        /// <summary>
        /// Подсказки к правилам и действиям.
        /// </summary>
        readonly ToolTip hints = new ToolTip { InitialDelay = 280 };

        /// <summary>
        /// Признак ввода правила для программы.
        /// </summary>
        bool isApplicationRule;

        /// <summary>
        /// Сохранённый план или <see langword="null"/> при закрытии без сохранения.
        /// </summary>
        public TrafficPlan Result { get; private set; }

        /// <summary>
        /// Активное поле ввода правила.
        /// </summary>
        TextBox Input => isApplicationRule ? applicationField.Input : domainField.Input;

        /// <summary>
        /// Подготовить редактор маршрутов.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <param name="readOnly">Признак режима просмотра.</param>
        public RoutesWindow(TrafficPlan plan, bool readOnly = false) : base(808, 654)
        {
            Text = "Маршруты";
            StartPosition = FormStartPosition.CenterParent;
            editor = new RouteEditor(plan);
            isReadOnly = readOnly;
            CancelButton = ButtonAt("", 752, 15, 38, 38, Close, Surface.Close, Glyph.Close);
            proxyButton = ButtonAt("Через прокси", 439, 75, 171, 38, () => SetDefaultRoute(true), Surface.ChoiceOn, Glyph.Shield, 14);
            directButton = ButtonAt("Напрямую", 614, 75, 161, 38, () => SetDefaultRoute(false), Surface.Choice, Glyph.Right, 14);
            proxyButton.BackColor = directButton.BackColor = Theme.Box;
            websiteButton = ButtonAt("Сайт", 28, 134, 94, 34, () => SelectRuleType(false), Surface.ChoiceOn, Glyph.Globe, 14);
            applicationButton = ButtonAt("Программа", 127, 134, 138, 34, () => SelectRuleType(true), Surface.Choice, Glyph.Apps, 14);
            domainField = Place(new ServerField(scale, "Домен или ссылка", "example.org или ссылка на сайт", 2048, Glyph.Globe, 390),
                28, 180, 381, 42);
            applicationField = Place(new ServerField(scale, "Имя программы", "chrome.exe", 255, Glyph.Apps, 330), 28, 180, 327, 42);
            browseButton = ButtonAt("", 361, 180, 48, 42, SelectExecutable, Surface.Secondary, Glyph.Folder);
            SetHint(browseButton, "Выбрать файл программы");
            var addProxy = ButtonAt("Через прокси", 420, 180, 176, 42, () => AddRule(true), Surface.ChoiceOn, Glyph.Plus, 14);
            var addDirect = ButtonAt("Напрямую", 607, 180, 173, 42, () => AddRule(false), Surface.Secondary, Glyph.Plus, 14);
            foreach (var button in new[] { proxyButton, directButton, addProxy, addDirect, browseButton })
                button.Enabled = !isReadOnly;
            domainField.Input.ReadOnly = applicationField.Input.ReadOnly = isReadOnly;

            CreateColumn(0);
            CreateColumn(1);

            ButtonAt("Проверить правило", 28, 581, 218, 46, Preview, Surface.Secondary, Glyph.Pulse, 14);
            if (!isReadOnly)
                ButtonAt("Отмена", 406, 581, 138, 46, Close, Surface.Bare);
            ButtonAt(isReadOnly ? "Закрыть" : "Сохранить", 556, 581, 224, 46,
                isReadOnly ? (Action)Close : SavePlan, Surface.Main, Glyph.Done, 15);

            SetDefaultRoute(plan.DefaultProxy);
            SelectRuleType(false);
            RefreshLists();
            if (!isReadOnly)
                ActiveControl = domainField.Input;
            MouseMove += ShowRuleHint;
        }

        /// <summary>
        /// Выбрать список по колонке.
        /// </summary>
        /// <param name="column">Номер списка маршрутов.</param>
        /// <returns>Страница правил прокси или прямых подключений.</returns>
        RoutePage PageFor(int column) => column == 0 ? editor.Proxy : editor.Direct;

        /// <summary>
        /// Рассчитать положение колонки.
        /// </summary>
        /// <param name="column">Номер списка маршрутов.</param>
        /// <returns>Координата левого края в единицах макета.</returns>
        static int ColumnLeft(int column) => FirstColumnX + column * ColumnSpacing;

        /// <summary>
        /// Добавить команды строк и навигацию колонки.
        /// </summary>
        /// <param name="column">Номер списка маршрутов.</param>
        void CreateColumn(int column)
        {
            int x = ColumnLeft(column);
            for (int row = 0; row < RowsPerPage; row++)
            {
                int rowIndex = row;
                int y = FirstRowY + RowHeight * row;
                var arrow = ButtonAt("", x + 287, y, 33, 32, () => MoveEntry(column, rowIndex),
                    Surface.Bare, column == 0 ? Glyph.Right : Glyph.Left);
                var trash = ButtonAt("", x + 322, y, 33, 32, () => RemoveEntry(column, rowIndex),
                    Surface.Bare, Glyph.Remove);

                SetHint(arrow, column == 0 ? "Перенести в «Напрямую»" : "Перенести в «Через прокси»");
                SetHint(trash, "Убрать правило");
                trash.ForeColor = Theme.Rose;
                arrow.BackColor = trash.BackColor = Theme.Box;
                moveButtons[column, row] = arrow;
                removeButtons[column, row] = trash;
            }

            previousPage[column] = ButtonAt("", x + 9, 478, 42, 30,
                () => ChangePage(column, -1), Surface.Bare, Glyph.Left);
            nextPage[column] = ButtonAt("", x + 315, 478, 42, 30,
                () => ChangePage(column, 1), Surface.Bare, Glyph.Right);
            previousPage[column].BackColor = nextPage[column].BackColor = Theme.Box;
            SetHint(previousPage[column], "Предыдущая страница");
            SetHint(nextPage[column], "Следующая страница");
        }

        /// <summary>
        /// Перейти на соседнюю страницу.
        /// </summary>
        /// <param name="column">Номер колонки.</param>
        /// <param name="offset">Изменение индекса страницы.</param>
        void ChangePage(int column, int offset)
        {
            var page = PageFor(column);
            page.SelectPage(page.PageIndex + offset);
            RefreshLists();
        }

        /// <summary>
        /// Показать полное имя правила под указателем.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Координаты указателя и состояние кнопок.</param>
        void ShowRuleHint(object sender, MouseEventArgs e)
        {
            int column = e.X < Px(405) ? 0 : 1;
            int left = ColumnLeft(column);
            string title = "";
            if (e.Y >= Px(FirstRowY) && e.Y < Px(FirstRowY + RowsPerPage * RowHeight) &&
                e.X >= Px(left) && e.X < Px(left + 283))
            {
                int row = (e.Y - Px(FirstRowY)) / Px(RowHeight);
                title = PageFor(column).EntryAt(row)?.Name ?? "";
            }

            if ((hints.GetToolTip(this) ?? "") != title)
                hints.SetToolTip(this, title);
        }

        /// <summary>
        /// Назначить кнопке подсказку и доступное имя.
        /// </summary>
        /// <param name="button">Целевая кнопка.</param>
        /// <param name="text">Текст действия.</param>
        void SetHint(Control button, string text)
        {
            button.AccessibleName = text;
            hints.SetToolTip(button, text);
        }

        /// <summary>
        /// Изменить маршрут для трафика без совпадений.
        /// </summary>
        /// <param name="proxy">Признак подключения через прокси.</param>
        void SetDefaultRoute(bool proxy)
        {
            editor.DefaultProxy = proxy;
            proxyButton.Style = proxy ? Surface.ChoiceOn : Surface.Choice;
            directButton.Style = proxy ? Surface.Choice : Surface.ChoiceOn;
            Invalidate();
        }

        /// <summary>
        /// Переключить ввод между программой и сайтом.
        /// </summary>
        /// <param name="isApp">Признак выбора программы.</param>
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

        /// <summary>
        /// Перенести имя выбранного файла в поле программы.
        /// </summary>
        void SelectExecutable()
        {
            using (var open = new OpenFileDialog
            {
                Title = "Выберите программу",
                Filter = "Приложения Windows (*.exe)|*.exe",
                CheckFileExists = true,
                RestoreDirectory = true
            })
                if (open.ShowDialog(this) == DialogResult.OK)
                    Input.Text = Path.GetFileName(open.FileName);
        }

        /// <summary>
        /// Согласовать кнопки и навигацию с черновиком.
        /// </summary>
        void RefreshLists()
        {
            for (int column = 0; column < 2; column++)
            {
                var page = PageFor(column);
                previousPage[column].Enabled = page.HasPrevious;
                nextPage[column].Enabled = page.HasNext;
                for (int row = 0; row < RowsPerPage; row++)
                {
                    bool canEdit = !isReadOnly && page.EntryAt(row) != null;
                    removeButtons[column, row].Visible = canEdit;
                    moveButtons[column, row].Visible = canEdit;
                }
            }
            Invalidate();
        }

        /// <summary>
        /// Добавить введённое правило в выбранный список.
        /// </summary>
        /// <param name="proxy">Признак подключения через прокси.</param>
        void AddRule(bool proxy)
        {
            if (isReadOnly)
                return;
            try
            {
                var rule = new RouteEntry(isApplicationRule, proxy, Input.Text);
                if (!editor.TryAdd(rule, ConfirmMove))
                    return;

                Input.Clear();
                Input.Focus();
                RefreshLists();
            }
            catch (DisplayError e)
            {
                Prompt.Tell(this, "Проверьте правило", e.Message, Notice.Caution);
            }
        }

        /// <summary>
        /// Запросить согласие на смену маршрута существующего правила.
        /// </summary>
        /// <returns>Истина при подтверждении переноса.</returns>
        bool ConfirmMove()
        {
            return Prompt.Ask(this, "Перенести правило?",
                "Сайт или приложение уже есть в другом списке. После переноса маршрут изменится.",
                "Перенести", Notice.Information);
        }

        /// <summary>
        /// Переместить правило в другую колонку.
        /// </summary>
        /// <param name="column">Номер списка маршрутов.</param>
        /// <param name="row">Номер строки на странице, начиная с нуля.</param>
        void MoveEntry(int column, int row)
        {
            if (isReadOnly)
                return;

            editor.Move(PageFor(column).EntryAt(row));
            RefreshLists();
        }

        /// <summary>
        /// Удалить правило из выбранной строки.
        /// </summary>
        /// <param name="column">Номер списка маршрутов.</param>
        /// <param name="row">Номер строки на странице, начиная с нуля.</param>
        void RemoveEntry(int column, int row)
        {
            if (isReadOnly)
                return;

            editor.Remove(PageFor(column).EntryAt(row));
            RefreshLists();
        }

        /// <summary>
        /// Проверить черновик и открыть окно проверки маршрута.
        /// </summary>
        void Preview()
        {
            try
            {
                using (var preview = new RoutePreview(editor.BuildPlan()))
                    preview.ShowDialog(this);
            }
            catch (DisplayError e)
            {
                Prompt.Tell(this, "Проверьте списки", e.Message, Notice.Caution);
            }
        }

        /// <summary>
        /// Проверить ввод и сохранить план после необходимых подтверждений.
        /// </summary>
        void SavePlan()
        {
            try
            {
                bool hasDomain = !string.IsNullOrWhiteSpace(domainField.Input.Text);
                if (hasDomain || !string.IsNullOrWhiteSpace(applicationField.Input.Text))
                {
                    SelectRuleType(!hasDomain);
                    throw new DisplayError("Добавьте введённое правило в список или очистите поле.");
                }
                var plan = editor.BuildPlan();
                if (plan.Split && !Prompt.Ask(this, "Разрешить прямой выход?",
                    (plan.DefaultProxy ? "Трафик из списка «Напрямую»" : "Весь трафик вне правил прокси") +
                    " будет использовать IP вашей сети. Если домен неизвестен, действует правило приложения или маршрут по умолчанию.\n\nСистемный DNS идёт через прокси. Правила общие для всех профилей. Если включена связь с Chrome, расширение получит домены из правил.",
                    "Сохранить правила"))
                    return;
                UserSettings.Save(plan);
                Result = plan;
                DialogResult = DialogResult.OK;
            }
            catch (Exception e)
            {
                Prompt.Tell(this, "Правила не сохранены", e is DisplayError ? e.Message : "Проверьте доступ к параметрам пользователя Windows.",
                    Notice.Caution);
            }
        }

        /// <summary>
        /// Нарисовать колонку маршрутов с навигацией.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="column">Номер списка маршрутов.</param>
        void DrawList(Graphics g, int column)
        {
            int x = ColumnLeft(column);
            var page = PageFor(column);
            var accent = column == 0 ? Theme.Mint : Theme.Sky;
            Theme.Rect(g, Area(x, 239, 366, 276), 13 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Symbol(g, column == 0 ? Glyph.Shield : Glyph.Right, Px(x + 24), Px(260), Px(18), accent);
            Theme.Write(g, (column == 0 ? "Через прокси" : "Напрямую") + "   ·   " + page.Count,
                Area(x + 43, 245, 306, 30), accent, 15 * scale, true);
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(279), Px(x + 352), Px(279), Math.Max(1f, scale));
            if (page.Count == 0)
            {
                Theme.Symbol(g, column == 0 ? Glyph.Shield : Glyph.Routes, Px(x + 183), Px(348), Px(29), Theme.Hint);
                Theme.Write(g, "Нет правил", Area(x + 14, 371, 338, 30), Theme.Soft, 15 * scale,
                    true, Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, "Добавьте сайт или программу выше.", Area(x + 14, 401, 338, 22),
                    Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            for (int rowIndex = 0; rowIndex < RowsPerPage; rowIndex++)
            {
                var entry = page.EntryAt(rowIndex);
                if (entry == null)
                    break;

                int y = FirstRowY + RowHeight * rowIndex;
                Theme.Symbol(g, entry.App ? Glyph.Apps : Glyph.Globe, Px(x + 24), Px(y + 16), Px(16), Theme.Hint);
                Theme.Write(g, entry.Name, Area(x + 43, y, isReadOnly ? 304 : 238, 32), Theme.Text, 14 * scale);
            }
            Theme.Line(g, Theme.Stroke, Px(x + 14), Px(474), Px(x + 352), Px(474), Math.Max(1f, scale));
            Theme.Write(g, page.Count == 0 ? "—" : (page.PageIndex + 1) + " / " + page.PageCount,
                Area(x + 58, 478, 250, 30), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>
        /// Нарисовать редактор с обеими колонками.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (editor == null)
                return;
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Routes, Px(41), Px(36), Px(24), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 290, 42), Theme.Text, 23 * scale, true);
            Theme.Write(g, isReadOnly ? "Для изменений отключите туннель" : "Для всех профилей",
                Area(372, 17, 362, 36), isReadOnly ? Theme.Amber : Theme.Hint, 14 * scale, false, Theme.Row | TextFormatFlags.Right);
            Theme.Rect(g, Area(28, 69, 752, 50), 12 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, "Остальной трафик", Area(44, 76, 290, 36), Theme.Text, 15 * scale, true);
            Theme.Write(g, isApplicationRule ? "Имя файла .exe во всех папках компьютера." : "Правило охватывает поддомены. Путь в ссылке не учитывается.",
                Area(273, 134, 507, 34), Theme.Soft, 13 * scale, false, Theme.Row | TextFormatFlags.Right);
            DrawList(g, 0);
            DrawList(g, 1);
            Theme.Write(g, "Сначала учитывается самый точный домен, затем программа. DNS идёт через прокси.",
                Area(28, 529, 752, 31), Theme.Soft, 14 * scale);
        }

        /// <summary>
        /// Освободить ресурсы подсказок.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                hints?.Dispose();
            base.Dispose(disposing);
        }
    }
}
