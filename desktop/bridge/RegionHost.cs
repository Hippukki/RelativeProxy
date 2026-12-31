// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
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
            lock (output)
            {
                output.Write(packet, 0, packet.Length);
                output.Flush();
            }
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
                    Task closed = Task.Run(() => Commands(input, output, app, name));
                    return Relay(output, closed, app, name);
                }
            }
            catch { return 1; }
        }

        /// <summary>
        /// Передавать команды только от разрешённого расширения, пока живёт его соединение.
        /// </summary>
        /// <param name="input">Стандартный ввод Native Messaging.</param>
        /// <param name="output">Поток подтверждений Chrome.</param>
        /// <param name="app">Локальный исполняемый файл клиента.</param>
        /// <param name="name">Имя канала текущей сессии Windows.</param>
        /// <returns>Окончание чтения при отключении браузера.</returns>
        static async Task Commands(Stream input, Stream output, string app, string name)
        {
            while (Registered())
            {
                byte[] packet;
                try { packet = RegionWire.Read(input); }
                catch (EndOfStreamException) { return; }
                bool domains = DomainQuery.Parse(packet.AsMemory(4)) != null;
                string result = domains ? "{\"domainResult\":{\"result\":\"unavailable\"}}" :
                    "{\"inspectResult\":\"unavailable\"}";
                if ((domains || RegionWire.InspectionSite(packet.AsMemory(4)) != null) && Registered())
                {
                    try { result = await Inspect(packet, app, name, domains).ConfigureAwait(false) ?? result; }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (TimeoutException) { }
                    catch (OperationCanceledException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                Send(output, RegionWire.Frame(result));
            }
        }

        /// <summary>
        /// Открыть локальный Desktop по явной команде. Адрес не попадает в командную строку.
        /// </summary>
        /// <param name="packet">Проверенный запрос с префиксом длины.</param>
        /// <param name="app">Фиксированный путь внутри той же поставки.</param>
        /// <param name="name">Имя пользовательского канала публикации.</param>
        /// <param name="domains">Запрос доменов обслуживает только уже открытый Desktop.</param>
        /// <returns>Ответ Desktop в формате JSON или null при отказе.</returns>
        static async Task<string> Inspect(byte[] packet, string app, string name, bool domains)
        {
            using var pipe = new NamedPipeClientStream(".", name + RegionWire.InspectionSuffix, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
            try { await pipe.ConnectAsync(600).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                if (domains || !Registered() || !File.Exists(app)) return null;
                using var process = Process.Start(new ProcessStartInfo(app)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Environment.SystemDirectory
                });
                await pipe.ConnectAsync(8000).ConfigureAwait(false);
            }
            if (!Registered() || !RegionWire.Verify(pipe.SafePipeHandle, false, app)) return null;
            using var timeout = new CancellationTokenSource(4000);
            await pipe.WriteAsync(packet, timeout.Token).ConfigureAwait(false);
            if (domains)
            {
                var prefix = new byte[4];
                await pipe.ReadExactlyAsync(prefix, timeout.Token).ConfigureAwait(false);
                int length = BitConverter.ToInt32(prefix);
                if (length is <= 0 or > RegionWire.Limit) return null;
                var reply = new byte[length];
                await pipe.ReadExactlyAsync(reply, timeout.Token).ConfigureAwait(false);
                return System.Text.Encoding.UTF8.GetString(reply);
            }
            var result = new byte[1];
            await pipe.ReadExactlyAsync(result, timeout.Token).ConfigureAwait(false);
            var status = result[0] switch { 1 => "opened", 2 => "busy", _ => "unavailable" };
            return "{\"inspectResult\":\"" + status + "\"}";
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
