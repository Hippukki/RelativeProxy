// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Вертикальная область экрана с прокруткой, переносом текста и единым порядком обхода с клавиатуры.
    /// </summary>
    internal class PageColumn : FlowLayoutPanel
    {
        /// <summary>
        /// Масштаб активного окна.
        /// </summary>
        public readonly float ScaleFactor;

        /// <summary>
        /// Команда добавления записи в заголовке текущей страницы.
        /// </summary>
        public Action AddItem { get; protected set; }

        /// <summary>
        /// Защита от повторной раскладки при изменении ширины дочерних полей.
        /// </summary>
        bool fitting;

        /// <summary>
        /// Подготовить гибкую область содержимого.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        public PageColumn(float scale)
        {
            ScaleFactor = scale;
            AutoScroll = true;
            Theme.DarkScroll(this);
            DoubleBuffered = true;
            WrapContents = false;
            FlowDirection = FlowDirection.TopDown;
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            Font = Theme.Font(Px(14));
            Resize += (sender, args) => Fit();
            VisibleChanged += (sender, args) => Fit();
        }

        /// <summary>
        /// Пересчитать размер макета в пиксели.
        /// </summary>
        /// <param name="units">Размер в единицах макета.</param>
        /// <returns>Размер в пикселях.</returns>
        public int Px(int units) => Math.Max(1, (int)Math.Round(units * ScaleFactor));

        /// <summary>
        /// Оставить место для полосы прокрутки, чтобы текст не прыгал при появлении ошибки.
        /// </summary>
        void Fit()
        {
            if (fitting || IsDisposed)
                return;
            fitting = true;
            SuspendLayout();
            try
            {
                foreach (Control child in Controls)
                    Fit(child);
            }
            finally
            {
                ResumeLayout(true);
                fitting = false;
            }
        }

        /// <summary>
        /// Измерить подпись с учётом переносов или растянуть поле до края колонки.
        /// </summary>
        /// <param name="child">Добавляемый элемент.</param>
        void Fit(Control child)
        {
            int reserved = AutoScroll && !VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
            int width = Math.Max(Px(100), ClientSize.Width - Padding.Horizontal - reserved - (AutoScroll ? Px(2) : 0));
            child.Width = width;
            if (child is TableLayoutPanel row && row.Tag is Control[] buttons)
                FitActions(row, buttons, width);
            if (child is CheckBox check)
                check.Height = Math.Max(Px(32), TextRenderer.MeasureText(check.Text, check.Font,
                    new Size(Math.Max(1, width - Px(34)), int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Px(7));
            if (child is Label label)
                child.Height = Math.Max(label.Font.Height + Px(5),
                    TextRenderer.MeasureText(label.Text, label.Font, new Size(width, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height + Px(5));
        }

        /// <summary>
        /// Добавить элемент фиксированной высоты и назначить ему место в порядке фокуса.
        /// </summary>
        /// <param name="child">Добавляемый элемент.</param>
        /// <param name="height">Высота макета в единицах интерфейса.</param>
        /// <param name="gap">Отступ после элемента.</param>
        /// <returns>Добавленный элемент управления.</returns>
        public T Append<T>(T child, int height = 0, int gap = 9) where T : Control
        {
            child.Margin = new Padding(0, 0, 0, gap > 0 ? Px(gap) : 0);
            child.TabIndex = Controls.Count;
            if (height > 0)
                child.Height = Px(height);
            Fit(child);
            Controls.Add(child);
            return child;
        }

        /// <summary>
        /// Создать многострочную подпись с автоматическим подбором высоты.
        /// </summary>
        /// <param name="text">Отображаемый текст.</param>
        /// <param name="color">Цвет текста или стандартный цвет подсказки.</param>
        /// <param name="size">Размер шрифта в единицах макета.</param>
        /// <param name="bold">Признак полужирного начертания.</param>
        /// <returns>Подпись с переносом строк.</returns>
        public Label Note(string text, Color? color = null, int size = 14, bool bold = false)
        {
            var label = Append(new Label
            {
                Text = text,
                UseMnemonic = false,
                Font = Theme.Font(Px(size), bold),
                ForeColor = color ?? Theme.Soft,
                TextAlign = ContentAlignment.MiddleLeft
            });
            label.TextChanged += (sender, args) => Fit(label);
            return label;
        }

        /// <summary>
        /// Показать заметное пояснение или результат проверки.
        /// </summary>
        /// <param name="title">Заголовок или пустая строка.</param>
        /// <param name="detail">Текст без реквизитов.</param>
        /// <param name="accent">Цвет статуса.</param>
        /// <param name="glyph">Символ.</param>
        /// <returns>Созданная карточка для обновления при вводе.</returns>
        public InfoCard Info(string title, string detail, Color accent, Glyph glyph = Glyph.Info)
        {
            var card = Append(new InfoCard(ScaleFactor), 0, 12);
            card.Set(title, detail, accent, glyph);
            return card;
        }

        /// <summary>
        /// Добавить заголовок раздела и компактную команду у его правой границы.
        /// </summary>
        /// <param name="title">Название раздела.</param>
        /// <param name="action">Действие или переход в соседний раздел.</param>
        /// <param name="size">Размер заголовка.</param>
        /// <param name="context">Уточнение к показателям раздела для широкого окна.</param>
        public void Section(string title, AppButton action = null, int size = 18, string context = null)
        {
            var bar = Append(new Panel { BackColor = Theme.Ink }, 39, 7);
            var heading = new Label
            {
                Text = title,
                UseMnemonic = false,
                Font = Theme.Font(Px(size), true),
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                AutoEllipsis = true
            };
            bar.Controls.Add(heading);
            if (context != null)
            {
                var help = new Label
                {
                    Text = context,
                    Font = Theme.Font(Px(13)),
                    ForeColor = Theme.Soft,
                    TextAlign = ContentAlignment.MiddleLeft,
                    AutoSize = true,
                    UseMnemonic = false
                };
                heading.Controls.Add(help);
                int start = TextRenderer.MeasureText(title, heading.Font).Width + Px(11);
                void Align()
                {
                    help.Location = new Point(start, (heading.Height - help.Height) / 2);
                    help.Visible = heading.Width > start + help.PreferredWidth + Px(6);
                }
                heading.Resize += (sender, args) => Align();
                Align();
            }
            if (action == null)
                return;

            int width = TextRenderer.MeasureText(action.Text, action.Font).Width + Px(47);
            action.Dock = DockStyle.Right;
            bar.Controls.Add(action);
            bar.Resize += (sender, args) => action.Width = Math.Min(width, Math.Max(Px(86), bar.Width / 2));
            action.Width = Math.Min(width, Math.Max(Px(86), bar.Width / 2));
        }

        /// <summary>
        /// Создать кнопку действия для отдельной строки или панели команд.
        /// </summary>
        /// <param name="text">Отображаемый текст.</param>
        /// <param name="action">Действие пользователя.</param>
        /// <param name="style">Оформление кнопки.</param>
        /// <param name="glyph">Значок действия.</param>
        /// <returns>Подготовленная кнопка действия.</returns>
        /// <param name="size">Размер подписи при масштабе 100%.</param>
        public AppButton Button(string text, Action action, Surface style = Surface.Secondary, Glyph glyph = Glyph.None, int size = 13)
        {
            var button = new AppButton(ScaleFactor, text, style, glyph, size) { AccessibleName = text };
            button.Click += (sender, args) =>
            {
                try
                { action(); }
                catch (Exception ex) { Prompt.Tell(FindForm(), "Не удалось выполнить действие", Session.SafeMessage(ex), Notice.Caution); }
            };
            return button;
        }

        /// <summary>
        /// Разместить элементы в строке с равномерным разделением ширины.
        /// </summary>
        /// <param name="controls">Элементы слева направо.</param>
        /// <returns>Панель с добавленными элементами.</returns>
        public TableLayoutPanel Row(params Control[] controls)
        {
            var row = new TableLayoutPanel { BackColor = Theme.Ink, Tag = controls };
            return Append(row, 43, controls[0] is MetricCard ? 15 : 9);
        }

        /// <summary>
        /// Добавить карточку с описанием и безопасным вызовом команды.
        /// </summary>
        /// <param name="title">Название действия.</param>
        /// <param name="detail">Подпись.</param>
        /// <param name="glyph">Пиктограмма.</param>
        /// <param name="accent">Цвет категории.</param>
        /// <param name="click">Команда.</param>
        /// <returns>Кнопка для фокуса и доступности.</returns>
        public EntryCard Entry(string title, string detail, Glyph glyph, Color accent, Action click)
        {
            var card = new EntryCard(ScaleFactor, title, detail, glyph, accent, () =>
            {
                try
                { click(); }
                catch (Exception ex) { Prompt.Tell(FindForm(), title, Session.SafeMessage(ex), Notice.Caution); }
            });
            return Append(card, 72, 12);
        }

        /// <summary>
        /// Добавить компактный выбор из нескольких взаимоисключающих вариантов.
        /// </summary>
        /// <param name="labels">Названия вариантов.</param>
        /// <param name="selected">Выбранный вариант.</param>
        /// <param name="choose">Команда изменения выбора.</param>
        /// <returns>Строка переключателей.</returns>
        public TableLayoutPanel Segments(string[] labels, int selected, Action<int> choose)
        {
            var bar = new TableLayoutPanel
            {
                ColumnCount = labels.Length,
                RowCount = 1,
                BackColor = Theme.Sidebar,
                Padding = new Padding(Px(4))
            };
            for (int index = 0; index < labels.Length; index++)
            {
                int choice = index;
                var button = Button(labels[index], () => choose(choice),
                    index == selected ? Surface.ChoiceOn : Surface.Choice);
                button.Dock = DockStyle.Fill;
                button.TabIndex = index;
                button.Margin = Padding.Empty;
                button.BackColor = bar.BackColor;
                if (index == selected)
                    button.AccessibleDescription = "Выбрано";
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / labels.Length));
                bar.Controls.Add(button, index, 0);
            }
            return Append(bar, 46, 14);
        }

        /// <summary>
        /// На узком экране вынести действия в отдельные строки, сохраняя читаемые подписи.
        /// </summary>
        /// <param name="row">Панель одной команды или нескольких связанных действий.</param>
        /// <param name="buttons">Элементы управления в порядке обхода клавишей Tab.</param>
        /// <param name="width">Доступное место в пикселях.</param>
        void FitActions(TableLayoutPanel row, Control[] buttons, int width)
        {
            bool metrics = buttons[0] is MetricCard;
            int minWidth = metrics ? 115 : 137;
            bool stacked = buttons.Length > 1 && width < Px(minWidth * buttons.Length);
            int columns = stacked ? buttons.Length == 4 && width >= Px(280) ? 2 : 1 : buttons.Length;
            int lines = buttons.Length / columns;
            if (row.ColumnCount == columns && row.RowCount == lines)
                return;
            row.SuspendLayout();
            try
            {
                row.Controls.Clear();
                row.ColumnStyles.Clear();
                row.RowStyles.Clear();
                row.ColumnCount = columns;
                row.RowCount = lines;
                row.Height = Px(lines * (metrics ? 108 : 43) + (lines - 1) * 6);
                for (int column = 0; column < columns; column++)
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
                for (int line = 0; line < lines; line++)
                    row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / lines));
                for (int index = 0; index < buttons.Length; index++)
                {
                    var button = buttons[index];
                    button.TabIndex = index;
                    button.Dock = DockStyle.Fill;
                    int vertical = stacked ? Px(3) : 0;
                    int horizontal = Px(metrics ? 6 : 4);
                    button.Margin = new Padding(index % columns == 0 ? 0 : horizontal, vertical,
                        index % columns == columns - 1 ? 0 : horizontal, vertical);
                    row.Controls.Add(button, index % columns, index / columns);
                }
            }
            finally { row.ResumeLayout(true); }
        }

        /// <summary>
        /// Добавить поле ввода. Секреты скрыты с первой вставки.
        /// </summary>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="text">Отображаемый текст.</param>
        /// <param name="limit">Максимальная длина в символах.</param>
        /// <param name="secret">Скрыть значение на экране.</param>
        /// <returns>Доступное для чтения и редактирования поле.</returns>
        public TextBox Input(string title, string text = "", int limit = 128, bool secret = false)
        {
            Note(title, Theme.Soft, 13, true);
            var input = new TextBox
            {
                Text = text,
                AccessibleName = title,
                MaxLength = limit,
                Font = Theme.Font(Px(15)),
                BackColor = Theme.Box,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                UseSystemPasswordChar = secret,
                Dock = DockStyle.Fill
            };
            Append(new InputPanel(input, ScaleFactor), 44, 13);
            return input;
        }

        /// <summary>
        /// Добавить компактный поиск с необязательным фильтром справа.
        /// </summary>
        /// <param name="title">Подсказка и доступное имя.</param>
        /// <param name="filter">Кнопка переключения фильтра.</param>
        /// <returns>Поле для применения поискового запроса.</returns>
        public TextBox Search(string title, AppButton filter = null)
        {
            var input = new TextBox { AccessibleName = title, Font = Theme.Font(Px(14)), MaxLength = 128 };
            var box = new InputPanel(input, ScaleFactor, title) { Dock = DockStyle.Fill };
            var row = Append(new Panel { BackColor = Theme.Ink }, 43, 13);
            row.Controls.Add(box);
            if (filter != null)
            {
                filter.Dock = DockStyle.Right;
                filter.Width = Px(148);
                row.Controls.Add(filter);
                row.Resize += (sender, args) =>
                {
                    filter.IconOnly = row.Width < Px(540);
                    filter.Width = Px(filter.IconOnly ? 48 : 148);
                };
            }
            return input;
        }

        /// <summary>
        /// Добавить независимый флажок.
        /// </summary>
        /// <param name="text">Отображаемый текст.</param>
        /// <param name="initial">Исходное состояние переключателя.</param>
        /// <returns>Встроенный флажок.</returns>
        public CheckBox Check(string text, bool initial)
        {
            return Append(new TickBox(ScaleFactor, text, initial), 32);
        }

        /// <summary>
        /// Создать список с явным выбором без свободного ввода.
        /// </summary>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="items">Доступные варианты.</param>
        /// <param name="selected">Номер первоначально выбранного варианта.</param>
        /// <returns>Раскрывающийся список.</returns>
        public ComboBox Choice(string title, string[] items, int selected = 0)
        {
            Note(title, Theme.Soft, 13, true);
            var combo = new ChoiceBox(ScaleFactor) { AccessibleName = title };
            combo.DropDown += (sender, args) =>
            {
                int maximum = Screen.FromControl(combo).WorkingArea.Width - Px(32);
                int content = combo.Items.Cast<object>().Select(item =>
                    TextRenderer.MeasureText(item.ToString(), combo.Font).Width).DefaultIfEmpty().Max();
                combo.DropDownWidth = Math.Min(maximum, Math.Max(combo.Width, content + Px(42)));
            };
            combo.Items.AddRange(items);
            combo.SelectedIndex = selected >= items.Length ? -1 : selected;
            return Append(combo);
        }

        /// <summary>
        /// Освободить элементы прежнего представления без накопления оконных дескрипторов.
        /// </summary>
        public void ClearPage()
        {
            foreach (var control in Controls.Cast<Control>().ToArray())
                control.Dispose();
            AutoScrollPosition = Point.Empty;
        }
    }
}
