// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy
{
    /// <summary>
    /// Мост Native Messaging между Desktop и расширением Chrome.
    /// </summary>
    internal static class RegionHost
    {
        /// <summary>
        /// Папка исполняемого файла моста.
        /// </summary>
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>
        /// Проверить регистрацию текущего экземпляра моста.
        /// </summary>
        /// <returns>Истина, если реестр указывает на его манифест.</returns>
        static bool Registered()
        {
            string path = Registry.GetValue(@"HKEY_CURRENT_USER\" + RegionWire.RegistryKey, "", null) as string;
            return string.Equals(path, Path.Combine(Root, "host.json"), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Отправить пакет расширению.
        /// </summary>
        /// <param name="output">Стандартный вывод моста.</param>
        /// <param name="packet">Пакет с префиксом длины.</param>
        static void Send(Stream output, byte[] packet)
        {
            output.Write(packet, 0, packet.Length);
            output.Flush();
        }

        /// <summary>
        /// Запустить мост для разрешённого расширения.
        /// </summary>
        /// <param name="args">Аргументы Chrome с адресом расширения.</param>
        /// <returns>Ноль при штатном завершении, иначе код ошибки.</returns>
        static int Main(string[] args)
        {
            if (args.Length < 1 || args[0] != RegionWire.Origin)
                return 2;
            try
            {
                string app = Path.GetFullPath(Path.Combine(Root, "..", "RelativeProxy.exe"));
                string name = RegionWire.PipeName;
                using (var output = Console.OpenStandardOutput())
                using (var input = Console.OpenStandardInput())
                {
                    Task closed = Task.Run(() => input.ReadByte());
                    return Relay(output, closed, app, name);
                }
            }
            catch { return 1; }
        }

        /// <summary>
        /// Передавать снимки региона до отключения браузера.
        /// </summary>
        /// <param name="output">Поток сообщений в Chrome.</param>
        /// <param name="closed">Сигнал закрытия стандартного ввода.</param>
        /// <param name="app">Полный путь к Desktop.</param>
        /// <param name="name">Имя канала региона.</param>
        /// <returns>Ноль при отключении или 3 при неподтверждённом процессе.</returns>
        static int Relay(Stream output, Task closed, string app, string name)
        {
            while (!closed.IsCompleted && Registered())
            {
                Send(output, RegionWire.Frame(RegionWire.Waiting));
                using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.None,
                    TokenImpersonationLevel.Identification))
                {
                    try
                    {
                        pipe.Connect(1800);
                        if (!RegionWire.Verify(pipe.SafePipeHandle, false, app))
                            return 3;
                        while (!closed.IsCompleted)
                        {
                            var read = Task.Run(() => RegionWire.Read(pipe));
                            if (Task.WaitAny(new Task[] { read, closed }, 12000) != 0)
                                return 0;
                            if (read.Status != TaskStatus.RanToCompletion)
                                break;
                            Send(output, read.Result);
                        }
                    }
                    catch (TimeoutException) { }
                    catch (IOException) { }
                }
                if (closed.Wait(300))
                    break;
            }
            return 0;
        }
    }
}
