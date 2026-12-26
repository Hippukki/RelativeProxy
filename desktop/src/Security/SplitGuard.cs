// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

namespace RelativeProxy
{
    /// <remarks>В раздельном режиме исключения приложений устанавливаются на слое авторизации соединений.</remarks>
    internal static partial class Guard
    {
        /// <summary>
        /// Слой авторизации исходящих подключений IPv4.
        /// </summary>
        internal static readonly Guid Connect4 = new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82");

        /// <summary>
        /// Слой авторизации исходящих подключений IPv6.
        /// </summary>
        internal static readonly Guid Connect6 = new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");

        /// <summary>
        /// Ключ идентификатора программы в WFP.
        /// </summary>
        internal static readonly Guid AppId = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");

        /// <summary>
        /// Структура сеанса WFP для Windows x64.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        struct SessionInfo
        {
            /// <summary>
            /// Идентификатор сеанса.
            /// </summary>
            public Guid Key;

            /// <summary>
            /// Название и описание сеанса.
            /// </summary>
            public Display Display;

            /// <summary>
            /// Флаги времени жизни сеанса.
            /// </summary>
            public uint Flags;

            /// <summary>
            /// Время ожидания блокировки транзакции в миллисекундах.
            /// </summary>
            public uint Timeout;

            /// <summary>
            /// Идентификатор процесса.
            /// </summary>
            public uint Pid;

            /// <summary>
            /// Идентификатор безопасности пользователя.
            /// </summary>
            public IntPtr Sid;

            /// <summary>
            /// Указатель на имя пользователя.
            /// </summary>
            public IntPtr Username;

            /// <summary>
            /// Признак сеанса режима ядра.
            /// </summary>
            public int Kernel;
        }

        /// <summary>
        /// Запросить идентификатор приложения WFP.
        /// </summary>
        /// <param name="path">Полный путь к программе.</param>
        /// <param name="blob">Адрес буфера идентификатора.</param>
        /// <returns>Ноль при успехе или код ошибки WFP.</returns>
        [DllImport("fwpuclnt.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr blob);

        /// <summary>
        /// Разрешить сетевому ядру открывать исходящие соединения.
        /// </summary>
        /// <param name="engineHandle">Дескриптор динамического сеанса.</param>
        /// <param name="path">Путь к проверенному ядру.</param>
        static void EngineRules(IntPtr engineHandle, string path)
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
                        Add(engineHandle, CreateRule(index++, layer, "Split routing engine",
                            MatchField(AppId, byteBlob, (ulong)id.ToInt64()), MatchField(Protocol, U8, proto)));
            }
            finally { FwpmFreeMemory0(ref id); }
        }

        /// <summary>
        /// Перенести политику блокировки на слои авторизации приложений.
        /// </summary>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="port">Порт прокси.</param>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <returns>Набор правил для раздельной маршрутизации.</returns>
        internal static GuardRule[] SplitPolicy(IPAddress ip, int port, ulong luid)
        {
            return ConnectPolicy(Policy(ip, port), luid);
        }

        /// <summary>
        /// Перенести исходные ограничения и доступ к TUN на слой ALE.
        /// </summary>
        /// <param name="initial">Начальная политика блокировки.</param>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <returns>Набор правил ALE для IPv4 и IPv6.</returns>
        internal static GuardRule[] ConnectPolicy(GuardRule[] initial, ulong luid)
        {
            var rules = initial.Concat(TunnelRules(luid)).ToArray();
            foreach (var rule in rules)
                rule.Layer = rule.Layer == Layer4 ? Connect4 : Connect6;
            return rules;
        }

        /// <summary>
        /// Атомарно заменить начальные фильтры и выдать ядру временное разрешение.
        /// </summary>
        /// <param name="luid">Идентификатор TUN.</param>
        /// <param name="ip">Адрес прокси.</param>
        /// <param name="port">Порт прокси.</param>
        /// <param name="engine">Полный путь к ядру.</param>
        /// <returns>Сеанс, закрытие которого снимает исключение для ядра.</returns>
        public static IDisposable AllowSplit(ulong luid, IPAddress ip, int port, string engine)
        {
            return AllowEngineWithTunnel(Policy(ip, port), luid, engine);
        }

        /// <summary>
        /// Разрешить физические TCP и UDP только проверенному ядру до закрытия сеанса.
        /// </summary>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <param name="engine">Полный путь проверенного ядра.</param>
        /// <returns>Динамический сеанс разрешений процесса ядра.</returns>
        public static IDisposable AllowManaged(ulong luid, string engine) =>
            AllowEngineWithTunnel(BasePolicy(), luid, engine);

        /// <summary>
        /// Заменить полный исходный набор и выдать временное разрешение процессу ядра.
        /// </summary>
        /// <param name="initial">Начальная политика блокировки.</param>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <param name="engine">Полный путь проверенного ядра.</param>
        /// <returns>Дескриптор, закрытие которого снимает временные разрешения.</returns>
        static IDisposable AllowEngineWithTunnel(GuardRule[] initial, ulong luid, string engine)
        {
            var rules = ConnectPolicy(initial, luid);
            Transaction(engineHandle =>
            {
                if (!HasLayer(engineHandle) || !HasFilter(engineHandle, 1, Block) || !HasFilter(engineHandle, 2, Block))
                    throw new DisplayError("Блокировка WFP недоступна.", EventId.WfpUnavailable);
                foreach (var original in initial)
                {
                    int ruleNumber = original.Number;
                    if (!HasFilter(engineHandle, ruleNumber))
                        throw new DisplayError("Набор правил WFP изменился.", EventId.WfpUnavailable);
                    var key = Key(ruleNumber);
                    Check(FwpmFilterDeleteByKey0(engineHandle, ref key));
                }
                foreach (var rule in rules)
                    Add(engineHandle, rule);
            });
            return AllowEngine(engine);
        }

        /// <summary>
        /// Открыть динамический сеанс для временных разрешений ядра.
        /// </summary>
        /// <param name="path">Путь к проверенному исполняемому файлу.</param>
        /// <returns>Владелец сеанса на время работы ядра.</returns>
        static EngineLease AllowEngine(string path)
        {
            int size = Marshal.SizeOf(typeof(SessionInfo));
            if (size != 72 || Marshal.SizeOf(typeof(Blob)) != 16)
                throw new InvalidDataException("WFP session");

            var handle = IntPtr.Zero;
            try
            {
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(new SessionInfo { Flags = 1 }, buffer, false);
                    Check(FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, buffer, out handle));
                }
                finally { Marshal.FreeHGlobal(buffer); }

                Transaction(handle, session => EngineRules(session, path));
                return new EngineLease(handle);
            }
            catch
            {
                if (handle != IntPtr.Zero)
                    FwpmEngineClose0(handle);
                throw;
            }
        }

        /// <summary>
        /// Проверить раздельные маршруты с обязательным откатом.
        /// </summary>
        /// <param name="luid">Идентификатор интерфейса TUN.</param>
        /// <param name="path">Полный путь к сетевому ядру.</param>
        public static void CheckSplit(ulong luid, string path)
        {
            CheckPolicy(SplitPolicy(IPAddress.Parse("192.0.2.17"), 8443, luid), path);
            CheckPolicy(ConnectPolicy(BasePolicy(), luid), path);
        }

        /// <summary>
        /// Проверить фильтры без изменения активной политики Windows.
        /// </summary>
        /// <param name="rules">Проверяемые фильтры.</param>
        /// <param name="path">Путь к сетевому ядру.</param>
        static void CheckPolicy(GuardRule[] rules, string path)
        {
            var engineHandle = Open();
            try
            {
                Check(FwpmTransactionBegin0(engineHandle, 0));
                try
                {
                    Install(engineHandle, rules);
                    EngineRules(engineHandle, path);
                }
                finally { Check(FwpmTransactionAbort0(engineHandle)); }
            }
            finally { FwpmEngineClose0(engineHandle); }
        }
    }
}
