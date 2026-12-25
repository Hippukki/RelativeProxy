// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Net;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    /// <summary>
    /// Управление блокировкой прямого трафика через Windows Filtering Platform.
    /// </summary>
    /// <remarks>Подтверждённые фильтры остаются в службе BFE после сбоя процесса до отключения, восстановления сети или перезагрузки.</remarks>
    internal static partial class Guard
    {
        /// <summary>
        /// Слой исходящего транспорта IPv4.
        /// </summary>
        internal static readonly Guid Layer4 = new Guid("09e61aea-d214-46e2-9b21-b26b0b2f28c8");

        /// <summary>
        /// Слой исходящего транспорта IPv6.
        /// </summary>
        internal static readonly Guid Layer6 = new Guid("e1735bde-013f-4655-b351-a49e15762df0");

        /// <summary>
        /// Ключ подслоя Relative Proxy.
        /// </summary>
        internal static readonly Guid Sub = new Guid("e38a8ae7-e448-4931-b2b3-e7c270fa3127");

        /// <summary>
        /// Ключ флагов соединения.
        /// </summary>
        internal static readonly Guid Flags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");

        /// <summary>
        /// Ключ транспортного протокола.
        /// </summary>
        internal static readonly Guid Protocol = new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");

        /// <summary>
        /// Ключ удалённого адреса.
        /// </summary>
        internal static readonly Guid Peer = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");

        /// <summary>
        /// Ключ порта назначения.
        /// </summary>
        internal static readonly Guid RemotePort = new Guid("c35a604d-d22b-4e1a-91b4-68f674ee674b");

        /// <summary>
        /// Ключ локального порта.
        /// </summary>
        internal static readonly Guid LocalPort = new Guid("0c1ba1af-5765-453f-af22-a8f791ac775b");

        /// <summary>
        /// Ключ исходящего интерфейса.
        /// </summary>
        internal static readonly Guid LocalInterface = new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");

        /// <summary>
        /// Код отсутствующего фильтра.
        /// </summary>
        const uint NoFilter = 0x80320003;

        /// <summary>
        /// Код отсутствующего подслоя.
        /// </summary>
        const uint NoSub = 0x80320007;

        /// <summary>
        /// Разрешающее действие WFP.
        /// </summary>
        internal const uint Permit = 0x1002;

        /// <summary>
        /// Запрещающее действие WFP.
        /// </summary>
        internal const uint Block = 0x1001;

        /// <summary>
        /// Тип 8-битного значения WFP.
        /// </summary>
        const uint U8 = 1;

        /// <summary>
        /// Тип 16-битного значения WFP.
        /// </summary>
        const uint U16 = 2;

        /// <summary>
        /// Тип 32-битного значения WFP.
        /// </summary>
        const uint U32 = 3;

        /// <summary>
        /// Тип 64-битного значения WFP.
        /// </summary>
        const uint U64 = 4;

        /// <summary>
        /// Тип 16-байтового массива WFP.
        /// </summary>
        const uint Array16 = 11;

        /// <summary>
        /// Условие точного совпадения.
        /// </summary>
        const uint Equal = 0;

        /// <summary>
        /// Условие присутствия всех флагов маски.
        /// </summary>
        const uint FlagsAll = 6;

        /// <summary>
        /// Последний номер фильтра, снимаемого при восстановлении.
        /// </summary>
        const int MaxId = 12;

        /// <summary>
        /// Получить стабильный ключ фильтра.
        /// </summary>
        /// <param name="ruleNumber">Номер правила.</param>
        /// <returns>Идентификатор фильтра Relative Proxy.</returns>
        static Guid Key(int ruleNumber)
        {
            return new Guid("0817c7ed-1739-4146-8529-807e067e" + ruleNumber.ToString("x4"));
        }

        /// <summary>
        /// Отображаемые сведения об объекте WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Display
        {
            /// <summary>
            /// Указатель на имя.
            /// </summary>
            public IntPtr Name;

            /// <summary>
            /// Указатель на описание.
            /// </summary>
            public IntPtr Detail;
        }

        /// <summary>
        /// Буфер произвольных данных WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Blob
        {
            /// <summary>
            /// Размер буфера в байтах.
            /// </summary>
            public uint Size;
            /// <summary>
            /// Указатель на данные.
            /// </summary>
            public IntPtr Data;
        }

        /// <summary>
        /// Типизированное значение WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Value
        {
            /// <summary>
            /// Тип данных.
            /// </summary>
            public uint Type;
            /// <summary>
            /// Числовое значение или адрес буфера.
            /// </summary>
            public ulong Bits;
        }

        /// <summary>
        /// Действие фильтра WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ActionValue
        {
            /// <summary>
            /// Код действия.
            /// </summary>
            public uint Type;
            /// <summary>
            /// Ключ обработчика действия.
            /// </summary>
            public Guid Key;
        }

        /// <summary>
        /// Условие фильтра WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Condition
        {
            /// <summary>
            /// Ключ поля трафика.
            /// </summary>
            public Guid Field;

            /// <summary>
            /// Вид сравнения.
            /// </summary>
            public uint Match;

            /// <summary>
            /// Сравниваемое значение.
            /// </summary>
            public Value Val;
        }

        /// <summary>
        /// Структура подслоя WFP.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Sublayer
        {
            /// <summary>
            /// Ключ подслоя.
            /// </summary>
            public Guid Key;

            /// <summary>
            /// Название и описание подслоя.
            /// </summary>
            public Display Display;

            /// <summary>
            /// Флаги подслоя.
            /// </summary>
            public uint Flags;

            /// <summary>
            /// Указатель на ключ поставщика.
            /// </summary>
            public IntPtr Provider;

            /// <summary>
            /// Данные поставщика.
            /// </summary>
            public Blob Blob;

            /// <summary>
            /// Вес подслоя.
            /// </summary>
            public ushort Weight;
        }

        /// <summary>
        /// Структура фильтра WFP для Windows x64.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Filter
        {
            /// <summary>
            /// Ключ фильтра.
            /// </summary>
            public Guid Key;

            /// <summary>
            /// Название и описание фильтра.
            /// </summary>
            public Display Display;

            /// <summary>
            /// Флаги фильтра.
            /// </summary>
            public uint Flags;

            /// <summary>
            /// Указатель на ключ поставщика.
            /// </summary>
            public IntPtr Provider;

            /// <summary>
            /// Данные поставщика.
            /// </summary>
            public Blob Blob;

            /// <summary>
            /// Ключ слоя фильтрации.
            /// </summary>
            public Guid Layer;

            /// <summary>
            /// Ключ подслоя клиента.
            /// </summary>
            public Guid Sublayer;

            /// <summary>
            /// Назначенный вес фильтра.
            /// </summary>
            public Value Weight;

            /// <summary>
            /// Количество условий.
            /// </summary>
            public uint Count;

            /// <summary>
            /// Адрес массива условий.
            /// </summary>
            public IntPtr Conditions;

            /// <summary>
            /// Действие при совпадении.
            /// </summary>
            public ActionValue Action;

            /// <summary>
            /// Первая часть контекста фильтра.
            /// </summary>
            public ulong Context0;

            /// <summary>
            /// Вторая часть контекста фильтра.
            /// </summary>
            public ulong Context1;

            /// <summary>
            /// Зарезервированное поле Windows.
            /// </summary>
            public IntPtr Reserved;

            /// <summary>
            /// Числовой идентификатор фильтра.
            /// </summary>
            public ulong Id;

            /// <summary>
            /// Фактический вес фильтра.
            /// </summary>
            public Value EffectiveWeight;
        }

        /// <summary>
        /// Открыть сеанс WFP.
        /// </summary>
        /// <param name="server">Имя сервера или нулевой указатель для локальной службы.</param>
        /// <param name="auth">Метод аутентификации.</param>
        /// <param name="identity">Данные удостоверения.</param>
        /// <param name="session">Параметры сеанса.</param>
        /// <param name="engine">Дескриптор открытого сеанса.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmEngineOpen0(IntPtr server, uint auth, IntPtr identity, IntPtr session, out IntPtr engine);

        /// <summary>
        /// Закрыть сеанс WFP.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        internal static extern uint FwpmEngineClose0(IntPtr engine);

        /// <summary>
        /// Начать транзакцию WFP.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="flags">Флаги транзакции.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);

        /// <summary>
        /// Отменить изменения транзакции.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmTransactionAbort0(IntPtr engine);

        /// <summary>
        /// Подтвердить изменения транзакции.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmTransactionCommit0(IntPtr engine);

        /// <summary>
        /// Добавить подслой WFP.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="layer">Описание подслоя.</param>
        /// <param name="security">Дескриптор безопасности.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer layer, IntPtr security);

        /// <summary>
        /// Получить подслой по ключу.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="key">Ключ подслоя.</param>
        /// <param name="layer">Адрес описания подслоя.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmSubLayerGetByKey0(IntPtr engine, ref Guid key, out IntPtr layer);

        /// <summary>
        /// Удалить подслой по ключу.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="key">Ключ подслоя.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);

        /// <summary>
        /// Установить фильтр WFP.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="filter">Описание фильтра.</param>
        /// <param name="security">Дескриптор безопасности.</param>
        /// <param name="id">Назначенный номер фильтра.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);

        /// <summary>
        /// Получить фильтр по ключу.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="key">Ключ фильтра.</param>
        /// <param name="filter">Адрес описания фильтра.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmFilterGetByKey0(IntPtr engine, ref Guid key, out IntPtr filter);

        /// <summary>
        /// Удалить фильтр по ключу.
        /// </summary>
        /// <param name="engine">Дескриптор сеанса.</param>
        /// <param name="key">Ключ фильтра.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);

        /// <summary>
        /// Освободить память, выделенную WFP.
        /// </summary>
        /// <param name="memory">Указатель на буфер службы.</param>
        [DllImport("fwpuclnt.dll", ExactSpelling = true)]
        static extern void FwpmFreeMemory0(ref IntPtr memory);

        /// <summary>
        /// Получить идентификатор интерфейса по имени.
        /// </summary>
        /// <param name="name">Имя адаптера.</param>
        /// <param name="luid">Полученный идентификатор.</param>
        /// <returns>Код результата Windows.</returns>
        [DllImport("iphlpapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern uint ConvertInterfaceAliasToLuid(string name, out ulong luid);

        /// <summary>
        /// Проверить размеры и смещения структур WFP для x64.
        /// </summary>
        /// <exception cref="DisplayError">Разрядность или размеры структур не соответствуют ожидаемым.</exception>
        public static void ValidateLayout()
        {
            if (IntPtr.Size != 8 || Marshal.SizeOf(typeof(Filter)) != 200 || Marshal.SizeOf(typeof(Condition)) != 40 ||
                Marshal.SizeOf(typeof(Sublayer)) != 72 || Marshal.OffsetOf(typeof(Filter), "Action").ToInt32() != 128 ||
                Marshal.OffsetOf(typeof(Filter), "Id").ToInt32() != 176)
                throw new DisplayError("Для сетевой защиты нужна 64-разрядная Windows.");
        }

        /// <summary>
        /// Преобразовать код сбоя WFP в ошибку клиента.
        /// </summary>
        /// <param name="result">Код возврата функции WFP.</param>
        static void Check(uint result)
        {
            if (result != 0)
                throw new DisplayError("Ошибка Windows Filtering Platform 0x" + result.ToString("X8") + ".", EventId.WfpError, result);
        }

        /// <summary>
        /// Открыть локальный сеанс WFP после проверки структур.
        /// </summary>
        /// <returns>Дескриптор открытого сеанса.</returns>
        static IntPtr Open()
        {
            ValidateLayout();
            IntPtr engineHandle;
            Check(FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, IntPtr.Zero, out engineHandle));
            return engineHandle;
        }

        /// <summary>
        /// Выполнить операцию WFP с откатом при исключении.
        /// </summary>
        /// <param name="operation">Действие с дескриптором сеанса.</param>
        static void Transaction(Action<IntPtr> operation)
        {
            var engineHandle = Open();
            try
            {
                Transaction(engineHandle, operation);
            }
            finally { FwpmEngineClose0(engineHandle); }
        }

        /// <summary>
        /// Выполнить транзакцию в уже открытом сеансе WFP.
        /// </summary>
        /// <param name="session">Дескриптор сеанса, который остаётся у вызывающего кода.</param>
        /// <param name="operation">Изменения правил внутри транзакции.</param>
        static void Transaction(IntPtr session, Action<IntPtr> operation)
        {
            Check(FwpmTransactionBegin0(session, 0));
            try
            {
                operation(session);
                Check(FwpmTransactionCommit0(session));
            }
            catch
            {
                FwpmTransactionAbort0(session);
                throw;
            }
        }

        /// <summary>
        /// Проверить наличие подслоя клиента.
        /// </summary>
        /// <param name="engineHandle">Дескриптор сеанса WFP.</param>
        /// <returns>Истина при наличии подслоя.</returns>
        static bool HasLayer(IntPtr engineHandle)
        {
            Guid key = Sub;
            IntPtr tmp;
            var code = FwpmSubLayerGetByKey0(engineHandle, ref key, out tmp);
            if (code == NoSub)
                return false;
            Check(code);
            FwpmFreeMemory0(ref tmp);
            return true;
        }

        /// <summary>
        /// Проверить принадлежность и действие фильтра.
        /// </summary>
        /// <param name="engineHandle">Дескриптор сеанса WFP.</param>
        /// <param name="index">Номер правила.</param>
        /// <param name="expected">Требуемое действие или ноль для проверки наличия.</param>
        /// <returns>Истина при выполнении условий.</returns>
        static bool HasFilter(IntPtr engineHandle, int index, uint expected = 0)
        {
            Guid key = Key(index);
            IntPtr tmp;
            var code = FwpmFilterGetByKey0(engineHandle, ref key, out tmp);
            if (code == NoFilter)
                return false;
            Check(code);
            try
            {
                var filter = (Filter)Marshal.PtrToStructure(tmp, typeof(Filter));
                if (filter.Sublayer != Sub)
                    throw new DisplayError("Конфликт идентификаторов WFP. Чужие правила не изменены.", EventId.WfpConflict);
                return expected == 0 || (filter.Action.Type == expected && (filter.Flags & 0x20) == 0);
            }
            finally { FwpmFreeMemory0(ref tmp); }
        }

        /// <summary>
        /// Проверить наличие ранее установленной блокировки.
        /// </summary>
        /// <returns>Истина при наличии подслоя клиента.</returns>
        public static bool Installed()
        {
            var engineHandle = Open();
            try
            {
                return HasLayer(engineHandle);
            }
            finally { FwpmEngineClose0(engineHandle); }
        }

        /// <summary>
        /// Проверить оба запрета исходящего трафика.
        /// </summary>
        /// <returns>Истина при действующих блокировках IPv4 и IPv6.</returns>
        public static bool Protected()
        {
            var engineHandle = Open();
            try
            {
                return HasFilter(engineHandle, 1, Block) && HasFilter(engineHandle, 2, Block);
            }
            finally { FwpmEngineClose0(engineHandle); }
        }

        /// <summary>
        /// Преобразовать правило в структуру WFP и установить фильтр.
        /// </summary>
        /// <param name="engineHandle">Дескриптор сеанса WFP.</param>
        /// <param name="rule">Правило клиента.</param>
        static void Add(IntPtr engineHandle, GuardRule rule)
        {
            IntPtr desc = IntPtr.Zero, list = IntPtr.Zero, indirect = IntPtr.Zero;
            try
            {
                desc = Marshal.StringToHGlobalUni("Relative Proxy | " + rule.Name);
                int stride = Marshal.SizeOf(typeof(Condition));
                if (rule.Conditions.Length > 0)
                    list = Marshal.AllocHGlobal(stride * rule.Conditions.Length);
                if (rule.Indirect != null)
                {
                    indirect = Marshal.AllocHGlobal(rule.Indirect.Length);
                    Marshal.Copy(rule.Indirect, 0, indirect, rule.Indirect.Length);
                }
                for (int conditionIndex = 0; conditionIndex < rule.Conditions.Length; conditionIndex++)
                {
                    var condition = rule.Conditions[conditionIndex];
                    if (condition.Val.Type == U64 || condition.Val.Type == Array16)
                        condition.Val.Bits = (ulong)indirect.ToInt64();
                    Marshal.StructureToPtr(condition, IntPtr.Add(list, conditionIndex * stride), false);
                }
                var filter = new Filter
                {
                    Key = Key(rule.Number),
                    Layer = rule.Layer,
                    Sublayer = Sub,
                    Display = new Display { Name = desc },
                    Weight = new Value { Type = U8, Bits = rule.Allow ? 12u : 1u },
                    Action = new ActionValue { Type = rule.Allow ? Permit : Block },
                    Count = (uint)rule.Conditions.Length,
                    Conditions = list
                };
                ulong id;
                Check(FwpmFilterAdd0(engineHandle, ref filter, IntPtr.Zero, out id));
            }
            finally
            {
                Marshal.FreeHGlobal(indirect);
                Marshal.FreeHGlobal(list);
                Marshal.FreeHGlobal(desc);
            }
        }

        /// <summary>
        /// Создать подслой клиента и установить правила.
        /// </summary>
        /// <param name="engineHandle">Дескриптор сеанса WFP.</param>
        /// <param name="rules">Начальный набор правил.</param>
        static void Install(IntPtr engineHandle, GuardRule[] rules)
        {
            if (HasLayer(engineHandle))
                throw new DisplayError("Уже есть блокировка. Сначала восстановите сеть.", EventId.ExistingBlock);
            IntPtr name = Marshal.StringToHGlobalUni("Relative Proxy Desktop");
            try
            {
                var sl = new Sublayer { Key = Sub, Display = new Display { Name = name }, Weight = 0x8000 };
                Check(FwpmSubLayerAdd0(engineHandle, ref sl, IntPtr.Zero));
            }
            finally { Marshal.FreeHGlobal(name); }
            foreach (var rule in rules)
                Add(engineHandle, rule);
        }

        /// <summary>
        /// Установить блокировку с разрешением подключения к прокси.
        /// </summary>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="port">Порт прокси.</param>
        public static void Arm(IPAddress ip, int port)
        {
            var rules = Policy(ip, port);
            Transaction(engineHandle => Install(engineHandle, rules));
        }

        /// <summary>
        /// Установить защиту до запуска туннеля с несколькими выходами.
        /// </summary>
        public static void ArmManaged() => Transaction(engineHandle => Install(engineHandle, BasePolicy()));

        /// <summary>
        /// Проверить установку фильтров без фиксации транзакции.
        /// </summary>
        /// <param name="testLuid">Идентификатор интерфейса для проверки.</param>
        public static void CheckRules(ulong testLuid)
        {
            foreach (var ip in new[] { IPAddress.Parse("192.0.2.17"), IPAddress.Parse("2001:db8::17") })
            {
                var engineHandle = Open();
                try
                {
                    Check(FwpmTransactionBegin0(engineHandle, 0));
                    try
                    {
                        Install(engineHandle, Policy(ip, 8443));
                        foreach (var rule in TunnelRules(testLuid))
                            Add(engineHandle, rule);
                    }
                    finally { Check(FwpmTransactionAbort0(engineHandle)); }
                }
                finally { FwpmEngineClose0(engineHandle); }
            }
        }

        /// <summary>
        /// Разрешить трафик через TUN при действующей блокировке.
        /// </summary>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        public static void AllowTunnel(ulong luid)
        {
            Transaction(engineHandle =>
            {
                if (!HasFilter(engineHandle, 1, Block) || !HasFilter(engineHandle, 2, Block))
                    throw new DisplayError("Блокировка WFP недоступна.", EventId.WfpUnavailable);
                foreach (var rule in TunnelRules(luid))
                    Add(engineHandle, rule);
            });
        }

        /// <summary>
        /// Снять фильтры и удалить подслой клиента одной транзакцией.
        /// </summary>
        public static void Remove()
        {
            Transaction(engineHandle =>
            {
                if (!HasLayer(engineHandle))
                    return;
                for (int ruleNumber = MaxId; ruleNumber > 0; ruleNumber--)
                {
                    if (!HasFilter(engineHandle, ruleNumber))
                        continue;
                    Guid key = Key(ruleNumber);
                    Check(FwpmFilterDeleteByKey0(engineHandle, ref key));
                }
                Guid sub = Sub;
                Check(FwpmSubLayerDeleteByKey0(engineHandle, ref sub));
            });
        }
    }
}
