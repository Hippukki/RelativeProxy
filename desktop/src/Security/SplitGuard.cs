using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    internal static partial class Guard
    {
        // Application identity exists at ALE_AUTH_CONNECT, not OUTBOUND_TRANSPORT.
        internal static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82");
        internal static readonly Guid Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
        internal static readonly Guid AppId = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");
        [StructLayout(LayoutKind.Sequential)]
        struct SessionInfo
        {
            public Guid Key;
            public Display Display;
            public uint Flags, Timeout, Pid;
            public IntPtr Sid, Username;
            public int Kernel;
        }

        [DllImport("fwpuclnt.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr blob);

        // Static denies survive a crash. Only the exception for the engine has
        // dynamic lifetime and disappears when Windows closes the worker session.
        sealed class EngineLease : IDisposable
        {
            IntPtr handle;
            public void Start(string path)
            {
                if (Marshal.SizeOf(typeof(SessionInfo)) != 72 || Marshal.SizeOf(typeof(Blob)) != 16)
                    throw new InvalidDataException("WFP session");
                var buf = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(SessionInfo)));
                try
                {
                    Marshal.StructureToPtr(new SessionInfo { Flags = 1 }, buf, false);
                    Check(FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, buf, out handle));
                }
                finally { Marshal.FreeHGlobal(buf); }
                Check(FwpmTransactionBegin0(handle, 0));
                try
                {
                    EngineRules(handle, path);
                    Check(FwpmTransactionCommit0(handle));
                }
                catch { FwpmTransactionAbort0(handle); throw; }
            }
            public void Dispose()
            {
                if (handle == IntPtr.Zero)
                    return;
                FwpmEngineClose0(handle);
                handle = IntPtr.Zero;
            }
        }

        static void EngineRules(IntPtr h, string path)
        {
            IntPtr id;
            Check(FwpmGetAppIdFromFileName0(path, out id));
            if (id == IntPtr.Zero)
                throw new InvalidDataException("AppId");
            try
            {
                var app = (Blob)Marshal.PtrToStructure(id, typeof(Blob));
                if (app.Data == IntPtr.Zero || app.Size < 4)
                    throw new InvalidDataException("AppId");
                const uint byteBlob = 12;
                int index = 13;
                foreach (var layer in new[] { Connect4, Connect6 })
                    foreach (byte proto in new byte[] { 6, 17 })
                        Add(h, CreateRule(index++, layer, "Split routing engine",
                            MatchField(AppId, byteBlob, (ulong)id.ToInt64()), MatchField(Protocol, U8, proto)));
            }
            finally { FwpmFreeMemory0(ref id); }
        }

        internal static Rule[] SplitPolicy(IPAddress ip, int port, ulong luid)
        {
            var rules = new Rule[12];
            Policy(ip, port).CopyTo(rules, 0);
            TunnelRules(luid).CopyTo(rules, 10);
            foreach (var r in rules)
                r.Layer = r.Layer == Layer4 ? Connect4 : Connect6;
            return rules;
        }

        public static IDisposable AllowSplit(ulong luid, IPAddress ip, int port, string engine)
        {
            var rules = SplitPolicy(ip, port, luid);
            // Exchange the full-tunnel start-up filters for the ALE block and
            // tunnel permits atomically. No physical route is opened on failure.
            Transaction(h =>
            {
                if (!HasLayer(h) || !HasFilter(h, 1, Block) || !HasFilter(h, 2, Block))
                    throw new DisplayError("Блокировка WFP недоступна.", EventId.WfpUnavailable);
                for (int i = 1; i <= 10; i++)
                {
                    if (!HasFilter(h, i))
                        throw new DisplayError("Набор правил WFP изменился.", EventId.WfpUnavailable);
                    var key = Key(i);
                    Check(FwpmFilterDeleteByKey0(h, ref key));
                }
                foreach (var r in rules)
                    Add(h, r);
            });
            var lease = new EngineLease();
            try
            {
                lease.Start(engine);
                return lease;
            }
            catch { lease.Dispose(); throw; }
        }

        public static void CheckSplit(ulong luid, string path)
        {
            var h = Open();
            try
            {
                Check(FwpmTransactionBegin0(h, 0));
                try
                {
                    Install(h, SplitPolicy(IPAddress.Parse("192.0.2.17"), 8443, luid));
                    EngineRules(h, path);
                }
                finally { Check(FwpmTransactionAbort0(h)); }
            }
            finally { FwpmEngineClose0(h); }
        }
    }
}
