// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    /// <summary>
    /// Хранилище профилей в диспетчере учётных данных Windows.
    /// </summary>
    internal static class Credentials
    {
        /// <summary>
        /// Представление записи CREDENTIALW для обмена с Windows.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Native
        {
            /// <summary>
            /// Флаги учётных данных.
            /// </summary>
            public uint Flags;

            /// <summary>
            /// Тип записи Windows.
            /// </summary>
            public uint Type;

            /// <summary>
            /// Ключ профиля.
            /// </summary>
            public string TargetName;

            /// <summary>
            /// Комментарий с отображаемым именем профиля.
            /// </summary>
            public string Comment;

            /// <summary>
            /// Время последней записи.
            /// </summary>
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;

            /// <summary>
            /// Длина данных профиля в байтах.
            /// </summary>
            public uint Size;

            /// <summary>
            /// Указатель на данные профиля.
            /// </summary>
            public IntPtr Blob;

            /// <summary>
            /// Режим хранения записи.
            /// </summary>
            public uint Persist;

            /// <summary>
            /// Число дополнительных атрибутов.
            /// </summary>
            public uint AttributesCount;

            /// <summary>
            /// Адрес массива атрибутов.
            /// </summary>
            public IntPtr Attributes;

            /// <summary>
            /// Альтернативное имя назначения.
            /// </summary>
            public string Alias;

            /// <summary>
            /// Имя владельца записи Windows.
            /// </summary>
            public string Username;
        }

        /// <summary>
        /// Записать учётные данные Windows.
        /// </summary>
        /// <param name="data">Записываемая структура.</param>
        /// <param name="flags">Флаги операции.</param>
        /// <returns>Истина при успешной записи.</returns>
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref Native data, uint flags);

        /// <summary>
        /// Прочитать запись Windows.
        /// </summary>
        /// <param name="target">Ключ записи.</param>
        /// <param name="type">Тип учётных данных.</param>
        /// <param name="flags">Флаги операции.</param>
        /// <param name="data">Указатель на полученную запись.</param>
        /// <returns>Истина при успешном чтении.</returns>
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, uint type, uint flags, out IntPtr data);

        /// <summary>
        /// Удалить запись Windows.
        /// </summary>
        /// <param name="target">Ключ записи.</param>
        /// <param name="type">Тип учётных данных.</param>
        /// <param name="flags">Флаги операции.</param>
        /// <returns>Истина при успешном удалении.</returns>
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, uint type, uint flags);

        /// <summary>
        /// Освободить память диспетчера учётных данных.
        /// </summary>
        /// <param name="data">Адрес возвращённого буфера.</param>
        [DllImport("advapi32.dll")]
        static extern void CredFree(IntPtr data);

        /// <summary>
        /// Запросить записи по маске.
        /// </summary>
        /// <param name="filter">Маска ключей.</param>
        /// <param name="flags">Флаги операции.</param>
        /// <param name="count">Число записей.</param>
        /// <param name="array">Адрес массива указателей.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr array);

        /// <summary>
        /// Получить список сохранённых профилей.
        /// </summary>
        /// <returns>Названия и номера записей по возрастанию номера.</returns>
        public static ProfileSlot[] List()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return new ProfileSlot[0];
            if (!CredEnumerate(ProfileSlot.Prefix + "*", 0, out uint count, out IntPtr array))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == 1168)
                    return new ProfileSlot[0];
                throw new Win32Exception(err);
            }
            try
            {
                var items = new List<ProfileSlot>();
                for (int index = 0; index < count; index++)
                {
                    var credentialPointer = Marshal.ReadIntPtr(array, index * IntPtr.Size);
                    var entry = (Native)Marshal.PtrToStructure(credentialPointer, typeof(Native));
                    if (entry.Type != 1)
                        continue;
                    var slot = ProfileSlot.FromTarget(entry.TargetName, entry.Comment);
                    if (slot != null)
                        items.Add(slot);
                }
                return items.OrderBy(slot => slot.Id).ToArray();
            }
            finally { CredFree(array); }
        }

        /// <summary>
        /// Прочитать профиль по ключу Windows.
        /// </summary>
        /// <param name="key">Номер старой записи либо непрозрачный ключ версии профиля.</param>
        /// <returns>Профиль или <see langword="null"/> для удалённой записи.</returns>
        public static Profile Load(string key)
        {
            IntPtr ptr;
            if (!CredRead(ProfileSlot.Prefix + key, 1, 0, out ptr))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == 1168)
                    return null;
                throw new Win32Exception(err);
            }
            try
            {
                var native = (Native)Marshal.PtrToStructure(ptr, typeof(Native));
                if (native.Size == 0 || native.Size > 2560)
                    throw new DisplayError("Запись входа повреждена.");
                var data = new byte[native.Size];
                try
                {
                    Marshal.Copy(native.Blob, data, 0, data.Length);
                    return Profile.Decode(data);
                }
                finally { Array.Clear(data, 0, data.Length); }
            }
            finally { CredFree(ptr); }
        }

        /// <summary>
        /// Сохранить параметры подключения.
        /// </summary>
        /// <param name="profile">Профиль с данными входа.</param>
        /// <param name="key">Ключ новой версии реквизитов.</param>
        /// <param name="name">Пользовательское имя профиля.</param>
        public static void Save(Profile profile, string key, string name)
        {
            byte[] data = profile.Encode();
            GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                if (data.Length > 2560)
                    throw new DisplayError("Логин и пароль слишком длинные для хранения.");
                var entry = new Native
                {
                    Type = 1,
                    TargetName = ProfileSlot.Prefix + key,
                    Username = "Relative Proxy",
                    Size = (uint)data.Length,
                    Blob = pin.AddrOfPinnedObject(),
                    Persist = 2,
                    Comment = "Relative Proxy | " + name
                };
                if (!CredWrite(ref entry, 0))
                    throw new Win32Exception();
            }
            finally
            {
                Array.Clear(data, 0, data.Length);
                pin.Free();
            }
        }

        /// <summary>
        /// Удалить данные входа для профиля.
        /// </summary>
        /// <param name="key">Ключ прежней версии реквизитов.</param>
        public static void Forget(string key)
        {
            if (CredDelete(ProfileSlot.Prefix + key, 1, 0))
                return;
            var err = Marshal.GetLastWin32Error();
            if (err != 1168)
                throw new Win32Exception(err);
        }
    }
}
