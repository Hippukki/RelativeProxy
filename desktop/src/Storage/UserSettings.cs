using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace RelativeProxy
{
    internal static class UserSettings
    {
        const string Path = @"Software\RelativeProxy\Desktop";
        public static int Last
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Path))
                    return key?.GetValue("Profile") as int? ?? 1;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Path))
                    key.SetValue("Profile", value, RegistryValueKind.DWord);
            }
        }
        public static TrafficPlan Read()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return TrafficPlan.All;
            using (var key = Registry.CurrentUser.OpenSubKey(Path))
            {
                var value = key?.GetValue("Routes");
                if (value == null)
                    return TrafficPlan.All;
                if (!(value is byte[] data) || data.Length > TrafficPlan.MaxBytes + 4096)
                    throw new InvalidDataException();
                return TrafficPlan.Decode(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
            }
        }
        public static void Save(TrafficPlan plan)
        {
            var data = ProtectedData.Protect(plan.Encode(), null, DataProtectionScope.CurrentUser);
            using (var key = Registry.CurrentUser.CreateSubKey(Path))
                key.SetValue("Routes", data, RegistryValueKind.Binary);
        }
    }
}
