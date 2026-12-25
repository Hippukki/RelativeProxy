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
        readonly CheckedListBox list;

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
        public string Current => list.SelectedIndex >= 0 && list.SelectedIndex < visible.Length ?
            visible[list.SelectedIndex] : null;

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
        public CheckPicker(PageColumn page, string title, IEnumerable<KeyValuePair<string, string>> choices,
            IEnumerable<string> initial, int height = 150)
        {
            options = choices.ToArray();
            selected = new HashSet<string>(initial);
            search = page.Input(title);
            list = page.Append(new CheckedListBox
            {
                BackColor = Theme.Box, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, IntegralHeight = false,
                CheckOnClick = true, HorizontalScrollbar = true, AccessibleName = title, Font = Theme.Font(page.Px(15))
            }, height);
            summary = page.Note("", Theme.Hint, 13);
            list.SelectedIndexChanged += (sender, args) => Describe();
            list.ItemCheck += (sender, args) =>
            {
                if (filtering)
                    return;
                if (args.NewValue == CheckState.Checked)
                    selected.Add(visible[args.Index]);
                else
                    selected.Remove(visible[args.Index]);
                Describe();
                Changed?.Invoke();
            };
            search.TextChanged += (sender, args) => Filter();
            Filter();
        }

        /// <summary>
        /// Показать подпись при выборе с клавиатуры или мышью.
        /// </summary>
        void Describe()
        {
            summary.Text = "Выбрано " + selected.Count + " из " + options.Length +
                (list.SelectedItem == null ? "" : "   ·   " + list.SelectedItem);
        }

        /// <summary>
        /// Обновить список, сохраняя исходные ключи даже при совпадающих названиях.
        /// </summary>
        void Filter()
        {
            filtering = true;
            list.BeginUpdate();
            try
            {
                var query = search.Text.Trim();
                var shown = options.Where(option => option.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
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
