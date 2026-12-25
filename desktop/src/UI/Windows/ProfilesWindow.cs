// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно выбора и переименования профилей.
    /// </summary>
    internal sealed class ProfilesWindow : AppWindow
    {
        /// <summary>
        /// Число профилей на странице.
        /// </summary>
        const int PerPage = 5;

        /// <summary>
        /// Доступные записи профилей.
        /// </summary>
        readonly ProfileSlot[] entries;

        /// <summary>
        /// Кнопки текущей страницы.
        /// </summary>
        readonly AppButton[] rows = new AppButton[PerPage];

        /// <summary>
        /// Кнопка перехода назад.
        /// </summary>
        readonly AppButton previous;

        /// <summary>
        /// Кнопка перехода вперёд.
        /// </summary>
        readonly AppButton next;

        /// <summary>
        /// Кнопка подтверждения выбора.
        /// </summary>
        readonly AppButton choose;

        /// <summary>
        /// Кнопка переименования.
        /// </summary>
        readonly AppButton rename;

        /// <summary>
        /// Поле нового названия.
        /// </summary>
        readonly TextBox name;

        /// <summary>
        /// Начальные параметры нового профиля.
        /// </summary>
        readonly Profile draft;

        /// <summary>
        /// Выбранная строка списка.
        /// </summary>
        ProfileSlot current;

        /// <summary>
        /// Номер страницы с нуля.
        /// </summary>
        int page;

        /// <summary>
        /// Подтверждённая пользователем запись профиля.
        /// </summary>
        public ProfileSlot Selected { get; private set; }

        /// <summary>
        /// Открыть список с выбранным профилем.
        /// </summary>
        /// <param name="slots">Доступные записи.</param>
        /// <param name="active">Текущая запись.</param>
        /// <param name="input">Черновик нового профиля.</param>
        /// <param name="plan">Правила для передачи телефону.</param>
        public ProfilesWindow(ProfileSlot[] slots, ProfileSlot active, Profile input, TrafficPlan plan = null) : base(566, 564)
        {
            Text = "Профили прокси";
            StartPosition = FormStartPosition.CenterParent;
            entries = slots;
            draft = input;
            ButtonAt("Связать устройство", 298, 15, 201, 38, () =>
            {
                using (var w = new PairWindow(entries, current, plan))
                    w.ShowDialog(this);
            },
                Surface.Secondary, Glyph.Signal, 13).Enabled = entries.Length > 0 || plan != null;
            current = slots.FirstOrDefault(x => x.Id == active?.Id) ?? slots.FirstOrDefault();
            page = Math.Max(0, Array.IndexOf(slots, current)) / PerPage;
            CancelButton = ButtonAt("", 510, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            for (int i = 0; i < rows.Length; i++)
            {
                int row = i;
                rows[i] = ButtonAt("", 28, 103 + 45 * i, 510, 40, () => SelectRow(row), Surface.Secondary, Glyph.Server, 14);
            }
            previous = ButtonAt("Назад", 28, 333, 104, 34, () =>
            {
                page--;
                RefreshList();
            }, Surface.Bare, Glyph.Left, 13, false);
            next = ButtonAt("Далее", 434, 333, 104, 34, () =>
            {
                page++;
                RefreshList();
            }, Surface.Bare, Glyph.Right, 13, false);
            name = Place(new ServerField(scale, "Название профиля", "Название профиля", 28, Glyph.Edit, 317), 28, 402, 317, 42).Input;
            rename = ButtonAt("Переименовать", 357, 402, 181, 42, Rename, Surface.Secondary, Glyph.None, 14);
            ButtonAt("Новый профиль", 28, 482, 238, 54, New, Surface.Secondary, Glyph.Plus, 15);
            choose = ButtonAt("Выбрать", 278, 482, 260, 54, Use, Surface.Main, Glyph.Done, 16);
            RefreshList();
        }

        /// <summary>
        /// Выбрать профиль на текущей странице.
        /// </summary>
        /// <param name="index">Индекс строки.</param>
        void SelectRow(int index)
        {
            current = entries[page * PerPage + index];
            RefreshList();
        }

        /// <summary>
        /// Обновить строки и кнопки навигации.
        /// </summary>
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

        /// <summary>
        /// Изменить название с сохранением ключа профиля.
        /// </summary>
        void Rename()
        {
            try
            {
                var entry = ProfileSlot.Create(entries, name.Text, current.Id);
                var value = UserSettings.Load(current);
                if (value == null)
                    throw new DisplayError("Профиль не найден.");
                UserSettings.Save(value, entry);
                entries[Array.IndexOf(entries, current)] = entry;
                current = entry;
                RefreshList();
            }
            catch (Exception e)
            {
                Prompt.Tell(this, "Название не изменено", Session.SafeMessage(e), Notice.Caution);
            }
        }

        /// <summary>
        /// Создать профиль и вернуть его основному окну.
        /// </summary>
        void New()
        {
            using (var form = new NewProfileWindow(entries, draft))
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    Selected = form.CreatedSlot;
                    DialogResult = DialogResult.OK;
                }
        }

        /// <summary>
        /// Подтвердить выбор текущей записи.
        /// </summary>
        void Use()
        {
            Selected = current;
            DialogResult = DialogResult.OK;
        }

        /// <summary>
        /// Нарисовать заголовок, навигацию и подсказки списка.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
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
                Theme.Write(g, "Пока нет сохранённых профилей", Area(39, 194, 488, 28),
                    Theme.Text, 16 * scale, true, Theme.Row | TextFormatFlags.HorizontalCenter);
                Theme.Write(g, "Нажмите «Новый профиль», чтобы добавить сервер.", Area(39, 225, 488, 28),
                    Theme.Soft, 14 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            Theme.Write(g, entries.Length == 0 ? "0 профилей" : (page + 1) + " / " + ((entries.Length + PerPage - 1) / PerPage),
                Area(150, 333, 266, 34), Theme.Hint, 13 * scale, false, Theme.Row | TextFormatFlags.HorizontalCenter);
            Theme.Write(g, "Название выбранного профиля", Area(28, 372, 510, 26), Theme.Soft, 14 * scale);
        }
    }
}
