using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    // One static (not persistent) WFP sublayer. The BFE owns committed filters,
    // so terminating the UI, worker or tunnel cannot silently enable direct traffic.
    // An explicit disconnect, recovery or a Windows restart clears the guard.
    internal static partial class Guard
    {
        internal static readonly Guid Layer4 = new Guid("09e61aea-d214-46e2-9b21-b26b0b2f28c8");
        internal static readonly Guid Layer6 = new Guid("e1735bde-013f-4655-b351-a49e15762df0");
        internal static readonly Guid Sub = new Guid("e38a8ae7-e448-4931-b2b3-e7c270fa3127");
        internal static readonly Guid Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");
        internal static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
        internal static readonly Guid Peer = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
        internal static readonly Guid RemotePort = new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");
        internal static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b");
        internal static readonly Guid LocalInterface = new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        const uint NoFilter = 0x80320003, NoSub = 0x80320007;
        internal const uint Permit = 0x1002, Block = 0x1001;
        const uint U8 = 1, U16 = 2, U32 = 3, U64 = 4, Array16 = 11;
        const uint Equal = 0, FlagsAll = 6;
        const int MaxId = 12;
        static Guid Key(int i)
        {
            return new Guid("0817c7ed-1739-4146-8529-807e067e" + i.ToString("x4"));
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Display
        {
            public IntPtr Name, Detail;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Blob
        {
            public uint Size; public IntPtr Data;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Value
        {
            public uint Type; public ulong Bits;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct ActionValue
        {
            public uint Type; public Guid Key;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Condition
        {
            public Guid Field;
            public uint Match;
            public Value Val;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Sublayer
        {
            public Guid Key;
            public Display Display;
            public uint Flags;
            public IntPtr Provider;
            public Blob Blob;
            public ushort Weight;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Filter
        {
            public Guid Key;
            public Display Display;
            public uint Flags;
            public IntPtr Provider;
            public Blob Blob;
            public Guid Layer, Sublayer;
            public Value Weight;
            public uint Count;
            public IntPtr Conditions;
            public ActionValue Action;
            public ulong Context0, Context1;
            public IntPtr Reserved;
            public ulong Id;
            public Value EffectiveWeight;
        }

        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmEngineOpen0(IntPtr server, uint auth, IntPtr identity, IntPtr session, out IntPtr engine);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer layer, IntPtr security);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmSubLayerGetByKey0(IntPtr engine, ref Guid key, out IntPtr layer);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmFilterGetByKey0(IntPtr engine, ref Guid key, out IntPtr filter);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport("fwpuclnt.dll", ExactSpelling = true)] static extern void FwpmFreeMemory0(ref IntPtr p);
        [DllImport("iphlpapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] internal static extern uint ConvertInterfaceAliasToLuid(string name, out ulong luid);

        public static void ValidateLayout()
        {
            if (IntPtr.Size != 8 || Marshal.SizeOf(typeof(Filter)) != 200 || Marshal.SizeOf(typeof(Condition)) != 40 ||
                Marshal.SizeOf(typeof(Sublayer)) != 72 || Marshal.OffsetOf(typeof(Filter), "Action").ToInt32() != 128 ||
                Marshal.OffsetOf(typeof(Filter), "Id").ToInt32() != 176)
                throw new DisplayError("Для сетевой защиты нужна 64-разрядная Windows.");
        }

        static void Check(uint result)
        {
            if (result != 0)
                throw new DisplayError("Ошибка Windows Filtering Platform 0x" + result.ToString("X8") + ".", EventId.WfpError, result);
        }
        static IntPtr Open()
        {
            ValidateLayout();
            IntPtr h;
            Check(FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, IntPtr.Zero, out h));
            return h;
        }
        static void Transaction(Action<IntPtr> operation)
        {
            var h = Open();
            try
            {
                Check(FwpmTransactionBegin0(h, 0));
                try
                {
                    operation(h);
                    Check(FwpmTransactionCommit0(h));
                }
                catch { FwpmTransactionAbort0(h); throw; }
            }
            finally { FwpmEngineClose0(h); }
        }
        static bool HasLayer(IntPtr h)
        {
            Guid key = Sub;
            IntPtr tmp;
            var code = FwpmSubLayerGetByKey0(h, ref key, out tmp);
            if (code == NoSub)
                return false;
            Check(code);
            FwpmFreeMemory0(ref tmp);
            return true;
        }
        static bool HasFilter(IntPtr h, int index, uint expected = 0)
        {
            Guid key = Key(index);
            IntPtr tmp;
            var code = FwpmFilterGetByKey0(h, ref key, out tmp);
            if (code == NoFilter)
                return false;
            Check(code);
            try
            {
                var f = (Filter)Marshal.PtrToStructure(tmp, typeof(Filter));
                if (f.Sublayer != Sub)
                    throw new DisplayError("Конфликт идентификаторов WFP. Чужие правила не изменены.", EventId.WfpConflict);
                return expected == 0 || (f.Action.Type == expected && (f.Flags & 0x20) == 0);
            }
            finally { FwpmFreeMemory0(ref tmp); }
        }
        public static bool Installed()
        {
            var h = Open();
            try
            {
                return HasLayer(h);
            }
            finally { FwpmEngineClose0(h); }
        }
        public static bool Protected()
        {
            var h = Open();
            try
            {
                return HasFilter(h, 1, Block) && HasFilter(h, 2, Block);
            }
            finally { FwpmEngineClose0(h); }
        }

        internal sealed class Rule
        {
            public int Number;
            public Guid Layer;
            public string Name;
            public bool Allow;
            public Condition[] Conditions;
            // Pointers are allocated for each native call and never retained.
            public byte[] Indirect;
        }
        static Condition C(Guid field, uint type, ulong value, uint match = Equal)
        {
            return new Condition { Field = field, Match = match, Val = new Value { Type = type, Bits = value } };
        }
        static Rule R(int n, Guid layer, string purpose, params Condition[] conditions)
        {
            return new Rule { Number = n, Layer = layer, Name = purpose, Allow = conditions.Length > 0, Conditions = conditions };
        }
        internal static Rule[] Policy(IPAddress address, int port)
        {
            if (!Profile.Allowed(address) || port < 1 || port > 65535)
                throw new InvalidDataException();
            byte[] b = address.GetAddressBytes();
            bool v4 = address.AddressFamily == AddressFamily.InterNetwork;
            uint ip = v4 ? ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3] : 0;
            var upstream = R(5, v4 ? Layer4 : Layer6, "Proxy endpoint",
                C(Peer, v4 ? U32 : Array16, ip), C(Protocol, U8, 6), C(RemotePort, U16, (ushort)port));
            if (!v4)
                upstream.Indirect = b;
            return new[] {
                R(1, Layer4, "Block physical IPv4"),
                R(2, Layer6, "Block physical IPv6"),
                R(3, Layer4, "Local loopback", C(Flags,U32,1,FlagsAll)),
                R(4, Layer6, "Local loopback", C(Flags,U32,1,FlagsAll)),
                upstream,
                R(6,Layer4,"DHCPv4",C(Protocol,U8,17),C(LocalPort,U16,68),C(RemotePort,U16,67)),
                R(7,Layer6,"DHCPv6",C(Protocol,U8,17),C(LocalPort,U16,546),C(RemotePort,U16,547)),
                // At the transport layer ICMP type/code use the local/remote port keys.
                R(8,Layer6,"Router solicitation",C(Protocol,U8,58),C(LocalPort,U16,133),C(RemotePort,U16,0)),
                R(9,Layer6,"Neighbor solicitation",C(Protocol,U8,58),C(LocalPort,U16,135),C(RemotePort,U16,0)),
                R(10,Layer6,"Neighbor advertisement",C(Protocol,U8,58),C(LocalPort,U16,136),C(RemotePort,U16,0))
            };
        }
        internal static Rule[] TunnelRules(ulong luid)
        {
            if (luid == 0)
                throw new InvalidDataException();
            var a = R(11, Layer4, "TUN IPv4", C(LocalInterface, U64, 0));
            var b = R(12, Layer6, "TUN IPv6", C(LocalInterface, U64, 0));
            a.Indirect = b.Indirect = BitConverter.GetBytes(luid);
            return new[] { a, b };
        }
        static void Add(IntPtr h, Rule r)
        {
            IntPtr desc = IntPtr.Zero, list = IntPtr.Zero, indirect = IntPtr.Zero;
            try
            {
                desc = Marshal.StringToHGlobalUni("Relative Proxy | " + r.Name);
                int stride = Marshal.SizeOf(typeof(Condition));
                if (r.Conditions.Length > 0)
                    list = Marshal.AllocHGlobal(stride * r.Conditions.Length);
                if (r.Indirect != null)
                {
                    indirect = Marshal.AllocHGlobal(r.Indirect.Length);
                    Marshal.Copy(r.Indirect, 0, indirect, r.Indirect.Length);
                }
                for (int i = 0; i < r.Conditions.Length; i++)
                {
                    var c = r.Conditions[i];
                    if (c.Val.Type == U64 || c.Val.Type == Array16)
                        c.Val.Bits = (ulong)indirect.ToInt64();
                    Marshal.StructureToPtr(c, IntPtr.Add(list, i * stride), false);
                }
                var f = new Filter
                {
                    Key = Key(r.Number),
                    Layer = r.Layer,
                    Sublayer = Sub,
                    Display = new Display { Name = desc },
                    Weight = new Value { Type = U8, Bits = r.Allow ? 12u : 1u },
                    Action = new ActionValue { Type = r.Allow ? Permit : Block },
                    Count = (uint)r.Conditions.Length,
                    Conditions = list
                };
                ulong id;
                Check(FwpmFilterAdd0(h, ref f, IntPtr.Zero, out id));
            }
            finally
            {
                Marshal.FreeHGlobal(indirect);
                Marshal.FreeHGlobal(list);
                Marshal.FreeHGlobal(desc);
            }
        }
        static void Install(IntPtr h, Rule[] rules)
        {
            if (HasLayer(h))
                throw new DisplayError("Уже есть блокировка. Сначала восстановите сеть.", EventId.ExistingBlock);
            IntPtr name = Marshal.StringToHGlobalUni("Relative Proxy Desktop");
            try
            {
                var sl = new Sublayer { Key = Sub, Display = new Display { Name = name }, Weight = 0x8000 };
                Check(FwpmSubLayerAdd0(h, ref sl, IntPtr.Zero));
            }
            finally { Marshal.FreeHGlobal(name); }
            foreach (var r in rules)
                Add(h, r);
        }
        public static void Arm(IPAddress ip, int port)
        {
            var rules = Policy(ip, port);
            Transaction(h => Install(h, rules));
        }
        // Diagnostic only. No commit path: the rules never become active.
        public static void CheckRules(ulong testLuid)
        {
            foreach (var ip in new[] { IPAddress.Parse("192.0.2.17"), IPAddress.Parse("2001:db8::17") })
            {
                var h = Open();
                try
                {
                    Check(FwpmTransactionBegin0(h, 0));
                    try
                    {
                        Install(h, Policy(ip, 8443));
                        foreach (var r in TunnelRules(testLuid))
                            Add(h, r);
                    }
                    finally { Check(FwpmTransactionAbort0(h)); }
                }
                finally { FwpmEngineClose0(h); }
            }
        }
        public static void AllowTunnel(ulong luid)
        {
            Transaction(h =>
            {
                if (!HasFilter(h, 1, Block) || !HasFilter(h, 2, Block))
                    throw new DisplayError("Блокировка WFP недоступна.", EventId.WfpUnavailable);
                foreach (var r in TunnelRules(luid))
                    Add(h, r);
            });
        }
        public static void Remove()
        {
            Transaction(h =>
            {
                if (!HasLayer(h))
                    return;
                for (int i = MaxId; i > 0; i--)
                {
                    if (!HasFilter(h, i))
                        continue;
                    Guid key = Key(i);
                    Check(FwpmFilterDeleteByKey0(h, ref key));
                }
                Guid sub = Sub;
                Check(FwpmSubLayerDeleteByKey0(h, ref sub));
            });
        }
    }
}
