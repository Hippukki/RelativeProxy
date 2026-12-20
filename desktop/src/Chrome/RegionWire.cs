using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RelativeProxy
{
    // One direction only: the UI publishes a small region snapshot. No browser
    // commands are interpreted by the UI, the privileged worker or the relay.
    internal static class RegionWire
    {
        public const int Limit = 49152;
        public const string Origin = "chrome-extension://nlfajapgibkhmnfaagjphhkiblkjmcld/";
        public const string HostName = "com.relativeproxy.region";
        public const string RegistryKey = @"Software\Google\Chrome\NativeMessagingHosts\" + HostName;
        public const string RelayName = "RelativeProxy.RegionHost.exe";
        public const string Waiting = "{\"state\":\"desktop_off\"}";
        public const string Direct = "{\"state\":\"direct\"}";
        public const string Offline = "{\"state\":\"offline\"}";
        public const string Pending = "{\"state\":\"pending\"}";
        public const string Failed = "{\"state\":\"unavailable\"}";
        public const string Mismatch = "{\"state\":\"mismatch\"}";

#if NET5_0_OR_GREATER
        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif
        public static string PipeName
        {
            get
            {
                using (var me = WindowsIdentity.GetCurrent())
                using (var current = Process.GetCurrentProcess())
                    return "RelativeProxy.Region.1." + me.User.Value + "." + current.SessionId;
            }
        }
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(
            SafeProcessHandle process, uint flags, StringBuilder name, ref int length);
        [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);

        public static bool Verify(SafePipeHandle handle, bool server, string expected)
        {
            uint pid;
            if (!(server ? GetNamedPipeClientProcessId(handle, out pid) : GetNamedPipeServerProcessId(handle, out pid)))
                return false;
            using (var peer = OpenProcess(0x1000, false, pid)) // QUERY_LIMITED_INFORMATION
            {
                var path = new StringBuilder(32768);
                int capacity = path.Capacity;
                return !peer.IsInvalid && QueryFullProcessImageName(peer, 0, path, ref capacity) &&
                    string.Equals(path.ToString(), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
            }
        }
        // Native Messaging uses little-endian lengths on Windows. The same
        // bounded frames go through the local pipe. No text console encoding.
        public static byte[] Frame(string json)
        {
            byte[] data = Encoding.UTF8.GetBytes(json);
            if (data.Length == 0 || data.Length > Limit)
                throw new InvalidDataException();
            byte[] packet = new byte[data.Length + 4];
            Buffer.BlockCopy(BitConverter.GetBytes(data.Length), 0, packet, 0, 4);
            Buffer.BlockCopy(data, 0, packet, 4, data.Length);
            return packet;
        }
        public static byte[] Read(Stream input)
        {
            using (var r = new BinaryReader(input, Encoding.UTF8, true))
            {
                int size = r.ReadInt32();
                if (size <= 0 || size > Limit)
                    throw new InvalidDataException();
                byte[] bytes = r.ReadBytes(size);
                if (bytes.Length != size)
                    throw new EndOfStreamException();
                return Frame(new UTF8Encoding(false, true).GetString(bytes));
            }
        }
    }
}
