// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RelativeProxy
{
    /// <summary>
    /// Протокол односторонней передачи региона в Chrome.
    /// </summary>
    internal static class RegionWire
    {
        /// <summary>
        /// Максимальная длина данных пакета в байтах.
        /// </summary>
        public const int Limit = 49152;

        /// <summary>
        /// Разрешённый источник запросов Native Messaging.
        /// </summary>
        public const string Origin = "chrome-extension://nlfajapgibkhmnfaagjphhkiblkjmcld/";

        /// <summary>
        /// Имя приложения Native Messaging.
        /// </summary>
        public const string HostName = "com.relativeproxy.region";

        /// <summary>
        /// Раздел реестра с путём к манифесту.
        /// </summary>
        public const string RegistryKey = @"Software\Google\Chrome\NativeMessagingHosts\" + HostName;

        /// <summary>
        /// Имя исполняемого файла моста.
        /// </summary>
        public const string RelayName = "RelativeProxy.RegionHost.exe";

        /// <summary>
        /// Сообщение об ожидании Desktop.
        /// </summary>
        public const string Waiting = "{\"state\":\"desktop_off\"}";

        /// <summary>
        /// Сообщение о прямом подключении Chrome.
        /// </summary>
        public const string Direct = "{\"state\":\"direct\"}";

        /// <summary>
        /// Сообщение об отключённом туннеле.
        /// </summary>
        public const string Offline = "{\"state\":\"offline\"}";

        /// <summary>
        /// Сообщение об ожидании региона.
        /// </summary>
        public const string Pending = "{\"state\":\"pending\"}";

        /// <summary>
        /// Сообщение о недоступности региона.
        /// </summary>
        public const string Failed = "{\"state\":\"unavailable\"}";

        /// <summary>
        /// Сообщение о расхождении сведений о выходе.
        /// </summary>
        public const string Mismatch = "{\"state\":\"mismatch\"}";

        /// <summary>
        /// Имя канала для текущего пользователя и сеанса Windows.
        /// </summary>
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

        /// <summary>
        /// Получить PID клиента канала.
        /// </summary>
        /// <param name="handle">Дескриптор сервера.</param>
        /// <param name="pid">Полученный PID клиента.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);

        /// <summary>
        /// Получить PID сервера канала.
        /// </summary>
        /// <param name="handle">Дескриптор клиента.</param>
        /// <param name="pid">Полученный PID сервера.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);

        /// <summary>
        /// Запросить путь к исполняемому файлу процесса.
        /// </summary>
        /// <param name="process">Дескриптор процесса.</param>
        /// <param name="flags">Флаги формата пути.</param>
        /// <param name="name">Буфер для пути.</param>
        /// <param name="length">Размер буфера на входе и длина пути на выходе.</param>
        /// <returns>Истина при успешном запросе.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(
            SafeProcessHandle process, uint flags, StringBuilder name, ref int length);

        /// <summary>
        /// Открыть процесс для проверки его пути.
        /// </summary>
        /// <param name="access">Маска прав доступа.</param>
        /// <param name="inherit">Признак наследования дескриптора.</param>
        /// <param name="pid">PID процесса.</param>
        /// <returns>Дескриптор процесса для последующего освобождения.</returns>
        [DllImport("kernel32.dll")]
        static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);

        /// <summary>
        /// Проверить путь процесса на другом конце канала.
        /// </summary>
        /// <param name="handle">Дескриптор канала.</param>
        /// <param name="server">Истина для проверки клиента со стороны сервера.</param>
        /// <param name="expected">Ожидаемый путь к программе.</param>
        /// <returns>Истина при совпадении путей.</returns>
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

        /// <summary>
        /// Добавить к JSON длину сообщения в байтах.
        /// </summary>
        /// <param name="json">Данные региона.</param>
        /// <returns>Пакет UTF-8 с четырёхбайтовым префиксом в порядке от младшего байта.</returns>
        /// <exception cref="System.IO.InvalidDataException">Длина сообщения вне допустимого диапазона.</exception>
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

        /// <summary>
        /// Прочитать и проверить один пакет Native Messaging.
        /// </summary>
        /// <param name="input">Входной поток канала.</param>
        /// <returns>Целый пакет с проверенной длиной и кодировкой.</returns>
        /// <exception cref="System.IO.InvalidDataException">Недопустимая длина сообщения.</exception>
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
