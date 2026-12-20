using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    // A separate generic credential for each profile in the interactive user's local Windows vault.
    internal static class Credentials
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Native
        {
            public uint Flags, Type;
            public string TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint Size;
            public IntPtr Blob;
            public uint Persist, AttributesCount;
            public IntPtr Attributes;
            public string Alias, Username;
        }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref Native data, uint flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, uint type, uint flags, out IntPtr data);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr data);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr array);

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
                for (int i = 0; i < count; i++)
                {
                    var p = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                    var entry = (Native)Marshal.PtrToStructure(p, typeof(Native));
                    if (entry.Type != 1)
                        continue;
                    var slot = ProfileSlot.FromTarget(entry.TargetName, entry.Comment);
                    if (slot != null)
                        items.Add(slot);
                }
                return items.OrderBy(x => x.Id).ToArray();
            }
            finally { CredFree(array); }
        }
        public static Profile Load(ProfileSlot slot)
        {
            IntPtr ptr;
            if (!CredRead(slot.Target, 1, 0, out ptr))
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
        public static void Save(Profile p, ProfileSlot slot)
        {
            byte[] data = p.Encode();
            GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                if (data.Length > 2560)
                    throw new DisplayError("Логин и пароль слишком длинные для хранения.");
                var entry = new Native
                {
                    Type = 1,
                    TargetName = slot.Target,
                    Username = "Relative Proxy",
                    Size = (uint)data.Length,
                    Blob = pin.AddrOfPinnedObject(),
                    Persist = 2,
                    Comment = "Relative Proxy | " + slot.Name
                };
                if (!CredWrite(ref entry, 0))
                    throw new Win32Exception();
            }
            finally { Array.Clear(data, 0, data.Length); pin.Free(); }
        }
        public static void Forget(ProfileSlot slot)
        {
            if (CredDelete(slot.Target, 1, 0))
                return;
            var err = Marshal.GetLastWin32Error();
            if (err != 1168)
                throw new Win32Exception(err);
        }
    }
}
