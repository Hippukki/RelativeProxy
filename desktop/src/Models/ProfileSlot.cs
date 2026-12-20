using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RelativeProxy
{
    internal sealed class ProfileSlot
    {
        public const int Limit = 64;
        public const string Prefix = "RelativeProxy/Desktop/";
        public readonly int Id;
        public readonly string Name;
        public string Target
        {
            get
            {
                return Prefix + Id.ToString(CultureInfo.InvariantCulture);
            }
        }
        public ProfileSlot(int id, string name)
        {
            if (id < 1 || id > Limit)
                throw new DisplayError("Нет свободного места для профиля.");
            Id = id;
            Name = (name ?? "").Trim();
            if (Name.Length == 0 || Name.Length > 28 || Name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw new DisplayError("Укажите название профиля длиной до 28 символов.");
        }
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
