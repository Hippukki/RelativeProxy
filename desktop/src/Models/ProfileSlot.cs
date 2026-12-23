// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Запись профиля в диспетчере учётных данных Windows.
    /// </summary>
    internal sealed class ProfileSlot
    {
        /// <summary>
        /// Максимальное число сохранённых профилей.
        /// </summary>
        public const int Limit = 64;

        /// <summary>
        /// Общий префикс ключей клиента.
        /// </summary>
        public const string Prefix = "RelativeProxy/Desktop/";

        /// <summary>
        /// Номер записи, сохраняемый при переименовании.
        /// </summary>
        public readonly int Id;

        /// <summary>
        /// Отображаемое название профиля.
        /// </summary>
        public readonly string Name;

        /// <summary>
        /// Ключ записи в диспетчере учётных данных.
        /// </summary>
        public string Target
        {
            get
            {
                return Prefix + Id.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Проверить номер и название профиля.
        /// </summary>
        /// <param name="id">Номер записи от единицы.</param>
        /// <param name="name">Предложенное название.</param>
        public ProfileSlot(int id, string name)
        {
            if (id < 1 || id > Limit)
                throw new DisplayError("Нет свободного места для профиля.");
            Id = id;
            Name = (name ?? "").Trim();
            if (Name.Length == 0 || Name.Length > 28 || Name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw new DisplayError("Укажите название профиля длиной до 28 символов.");
        }

        /// <summary>
        /// Подобрать свободный номер или переименовать существующий профиль.
        /// </summary>
        /// <param name="others">Занятые записи.</param>
        /// <param name="name">Новое название.</param>
        /// <param name="id">Сохраняемый номер или ноль для новой записи.</param>
        /// <returns>Запись с уникальным названием.</returns>
        public static ProfileSlot Create(IEnumerable<ProfileSlot> others, string name, int id = 0)
        {
            var slots = others.ToArray();
            if (id == 0)
                id = Enumerable.Range(1, Limit).FirstOrDefault(n => !slots.Any(x => x.Id == n));
            var slot = new ProfileSlot(id, name);
            if (slots.Any(x => x.Id != id && slot.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase)))
                throw new DisplayError("Это название уже занято. Выберите другое.");
            return slot;
        }

        /// <summary>
        /// Распознать запись клиента по ключу и комментарию.
        /// </summary>
        /// <param name="target">Ключ Windows.</param>
        /// <param name="comment">Комментарий с названием профиля.</param>
        /// <returns>Запись профиля или <see langword="null"/> для постороннего ключа.</returns>
        public static ProfileSlot FromTarget(string target, string comment)
        {
            if (target == null || !target.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return null;
            var suffix = target.Substring(Prefix.Length);
            if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                id < 1 || id > Limit || id.ToString(CultureInfo.InvariantCulture) != suffix)
                return null;
            const string mark = "Relative Proxy | ";
            if (comment != null && comment.StartsWith(mark, StringComparison.Ordinal))
            {
                try
                {
                    return new ProfileSlot(id, comment.Substring(mark.Length));
                }
                catch (DisplayError) { }
            }
            return new ProfileSlot(id, id == 1 ? "Основной" : "Профиль " + id);
        }
    }
}
