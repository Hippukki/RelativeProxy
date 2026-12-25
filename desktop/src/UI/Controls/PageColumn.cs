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
            DoubleBuffered = true;
            WrapContents = false;
            FlowDirection = FlowDirection.TopDown;
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            Font = Theme.Font(Px(14));
            Resize += (s, e) => Fit();
            VisibleChanged += (s, e) => Fit();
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
            int width = Math.Max(Px(100), ClientSize.Width - Padding.Horizontal -
                (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth) - Px(2));
            child.Width = width;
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
                Text = text, UseMnemonic = false, Font = Theme.Font(Px(size), bold),
                ForeColor = color ?? Theme.Soft, TextAlign = ContentAlignment.MiddleLeft
            });
            label.TextChanged += (s, e) => Fit(label);
            return label;
        }

        /// <summary>
        /// Создать кнопку действия для отдельной строки или панели команд.
        /// </summary>
        /// <param name="text">Отображаемый текст.</param>
        /// <param name="action">Действие пользователя.</param>
        /// <param name="style">Оформление кнопки.</param>
        /// <param name="glyph">Значок действия.</param>
        /// <returns>Подготовленная кнопка действия.</returns>
        public AppButton Button(string text, Action action, Surface style = Surface.Secondary, Glyph glyph = Glyph.None)
        {
            var button = new AppButton(ScaleFactor, text, style, glyph) { AccessibleName = text };
            button.Click += (s, e) =>
            {
                try { action(); }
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
            var row = new TableLayoutPanel { ColumnCount = controls.Length, RowCount = 1, BackColor = Theme.Ink };
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < controls.Length; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / controls.Length));
                var control = controls[i];
                control.TabIndex = i;
                control.Dock = DockStyle.Fill;
                control.Margin = new Padding(i == 0 ? 0 : Px(4), 0, i == controls.Length - 1 ? 0 : Px(4), 0);
                row.Controls.Add(control, i, 0);
            }
            return Append(row, 43);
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
            Note(title, Theme.Text, 14, true);
            var input = new TextBox
            {
                Text = text, AccessibleName = title, MaxLength = limit, Font = Theme.Font(Px(16)),
                BackColor = Theme.Box, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
                UseSystemPasswordChar = secret, Dock = DockStyle.Fill
            };
            var wrapper = Append(new Panel { BackColor = Theme.Box, Padding = new Padding(Px(12), Px(10), Px(12), 0) }, 44);
            wrapper.Controls.Add(input);
            wrapper.Click += (s, e) => input.Focus();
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
            return Append(new CheckBox
            {
                Text = text, AccessibleName = text, Checked = initial, ForeColor = Theme.Text,
                BackColor = Theme.Ink, UseMnemonic = false, AutoEllipsis = true
            }, 32);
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
            Note(title, Theme.Text, 14, true);
            var combo = new ComboBox
            {
                AccessibleName = title, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                Font = Theme.Font(Px(16)), BackColor = Theme.Box, ForeColor = Theme.Text, MaxDropDownItems = 12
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
