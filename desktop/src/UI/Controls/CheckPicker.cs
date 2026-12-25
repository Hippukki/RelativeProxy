// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Список множественного выбора с поиском, не сбрасывающим скрытые отметки.
    /// </summary>
    internal sealed class CheckPicker
    {
        /// <summary>
        /// Полный набор ключей и доступных подписей.
        /// </summary>
        readonly KeyValuePair<string, string>[] options;

        /// <summary>
        /// Отмеченные ключи независимо от состояния фильтра.
        /// </summary>
        readonly HashSet<string> selected;

        /// <summary>
        /// Список видимых строк с флажками.
        /// </summary>
        readonly TickList list;

        /// <summary>
        /// Короткий каталог в две колонки. Длинные списки остаются системными.
        /// </summary>
        readonly TableLayoutPanel grid;

        /// <summary>
        /// Размер флажков в сетке.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Последний сервис, получивший фокус в сетке.
        /// </summary>
        string focused;

        /// <summary>
        /// Поле поиска по подстроке названия.
        /// </summary>
        readonly TextBox search;

        /// <summary>
        /// Строка с числом отмеченных записей и полным названием текущей.
        /// </summary>
        readonly Label summary;

        /// <summary>
        /// Ключи строк последнего поиска в экранном порядке.
        /// </summary>
        string[] visible = Array.Empty<string>();

        /// <summary>
        /// При программной фильтрации не менять сохранённые отметки.
        /// </summary>
        bool filtering;

        /// <summary>
        /// Изменение состава, которое может затронуть доступные закрепления.
        /// </summary>
        public Action Changed { get; set; }

        /// <summary>
        /// Выделенная строка для просмотра её состава.
        /// </summary>
        public string Current => grid != null ? focused :
            list.SelectedIndex >= 0 && list.SelectedIndex < visible.Length ? visible[list.SelectedIndex] : null;

        /// <summary>
        /// Отмеченные ключи в исходном порядке.
        /// </summary>
        public string[] Values => options.Select(option => option.Key).Where(selected.Contains).ToArray();

        /// <summary>
        /// Построить поиск и список в прокручиваемом редакторе.
        /// </summary>
        /// <param name="page">Область содержимого редактора.</param>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="choices">Ключи вариантов с подписями.</param>
        /// <param name="initial">Первоначально отмеченные ключи.</param>
        /// <param name="height">Высота макета в единицах интерфейса.</param>
        /// <param name="inspect">Кнопка состава сервиса для каталога, иначе список серверов.</param>
        public CheckPicker(PageColumn page, string title, IEnumerable<KeyValuePair<string, string>> choices,
            IEnumerable<string> initial, int height = 150, AppButton inspect = null)
        {
            options = choices.ToArray();
            selected = new HashSet<string>(initial);
            factor = page.ScaleFactor;
            search = page.Search(title, inspect);
            if (inspect != null && options.Length <= 12 && options.All(option => option.Value.Length <= 25))
            {
                grid = page.Append(new TableLayoutPanel { ColumnCount = 2, BackColor = Theme.Ink }, 34, 3);
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            }
            else
            {
                list = page.Append(new TickList(factor, title), Math.Min(height, Math.Max(35, options.Length * 32)));
                list.SelectedIndexChanged += (sender, args) => Describe();
                list.ItemCheck += (sender, args) =>
                {
                    if (!filtering)
                        Select(visible[args.Index], args.NewValue == CheckState.Checked);
                };
            }
            summary = page.Note("", Theme.Hint, 13);
            search.TextChanged += (sender, args) => Filter();
            Filter();
        }

        /// <summary>
        /// Показать подпись при выборе с клавиатуры или мышью.
        /// </summary>
        void Describe()
        {
            summary.Text = "Выбрано " + selected.Count + " из " + options.Length +
                (list?.SelectedItem == null ? "" : "   ·   " + list.SelectedItem);
        }

        /// <summary>
        /// Применить одну отметку без сброса выбора по другим поисковым запросам.
        /// </summary>
        /// <param name="key">Идентификатор записи.</param>
        /// <param name="active">Новая отметка.</param>
        void Select(string key, bool active)
        {
            if (active)
                selected.Add(key);
            else
                selected.Remove(key);
            Describe();
            Changed?.Invoke();
        }

        /// <summary>
        /// Заполнить компактную сетку без скрытых элементов в порядке обхода Tab.
        /// </summary>
        /// <param name="shown">Найденные сервисы.</param>
        void RebuildGrid(KeyValuePair<string, string>[] shown)
        {
            grid.SuspendLayout();
            try
            {
                foreach (var child in grid.Controls.Cast<Control>().ToArray())
                    child.Dispose();
                grid.RowStyles.Clear();
                grid.RowCount = Math.Max(1, (shown.Length + 1) / 2);
                for (int row = 0; row < grid.RowCount; row++)
                    grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / grid.RowCount));
                grid.Height = (int)Math.Round(factor * 34 * grid.RowCount);
                focused = shown.FirstOrDefault().Key;
                foreach (var item in shown)
                {
                    var toggle = new TickBox(factor, item.Value, selected.Contains(item.Key))
                    {
                        Dock = DockStyle.Fill,
                        Margin = Padding.Empty,
                        TabIndex = grid.Controls.Count
                    };
                    toggle.GotFocus += (sender, args) => focused = item.Key;
                    toggle.CheckedChanged += (sender, args) => Select(item.Key, toggle.Checked);
                    grid.Controls.Add(toggle);
                }
            }
            finally { grid.ResumeLayout(true); }
        }

        /// <summary>
        /// Обновить список, сохраняя исходные ключи даже при совпадающих названиях.
        /// </summary>
        void Filter()
        {
            var query = search.Text.Trim();
            var shown = options.Where(option => option.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            if (grid != null)
            {
                RebuildGrid(shown);
                Describe();
                return;
            }
            filtering = true;
            list.BeginUpdate();
            try
            {
                visible = shown.Select(option => option.Key).ToArray();
                list.Items.Clear();
                foreach (var item in shown)
                    list.Items.Add(item.Value, selected.Contains(item.Key));
            }
            finally
            {
                list.EndUpdate();
                filtering = false;
            }
            Describe();
        }
    }
}
