// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Служба публикации региона через именованные каналы Windows.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal sealed class RegionPublisher : IDisposable
    {
        /// <summary>
        /// Источник сигнала завершения публикации.
        /// </summary>
        readonly CancellationTokenSource stop = new CancellationTokenSource();

        /// <summary>
        /// Ожидаемый путь к процессу моста.
        /// </summary>
        readonly string relay;

        /// <summary>
        /// Передача запроса диспетчеру интерфейса. Выполняется после проверки процесса моста.
        /// </summary>
        readonly Func<string, CancellationToken, Task<bool>> inspect;

        /// <summary>
        /// Сопоставление доменов или открытие редактора по явному запросу из Chrome.
        /// </summary>
        readonly Func<DomainQuery, CancellationToken, Task<string>> domains;

        /// <summary>
        /// Имя канала пользователя.
        /// </summary>
        readonly string name;

        /// <summary>
        /// Права доступа к каналу.
        /// </summary>
        readonly PipeSecurity acl;

        /// <summary>
        /// Число подключённых процессов моста.
        /// </summary>
        int users;

        /// <summary>
        /// Признак открытого соединения с мостом.
        /// </summary>
        public bool Connected
        {
            get
            {
                return Volatile.Read(ref users) > 0;
            }
        }

        /// <summary>
        /// Текущее сообщение региона в JSON.
        /// </summary>
        public volatile string Payload = RegionWire.Offline;

        /// <summary>
        /// Признак сбоя при ожидании подключения.
        /// </summary>
        public volatile bool Faulted;

        /// <summary>
        /// Начать приём подключений моста.
        /// </summary>
        /// <param name="host">Путь к исполняемому файлу моста.</param>
        /// <param name="inspect">Обработчик явного перехода из Chrome.</param>
        /// <param name="domains">Проверка доменов вкладки в Desktop.</param>
        public RegionPublisher(string host, Func<string, CancellationToken, Task<bool>> inspect,
            Func<DomainQuery, CancellationToken, Task<string>> domains = null)
        {
            relay = host;
            this.inspect = inspect;
            this.domains = domains;
            name = RegionWire.PipeName;
            acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            using (var me = WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(me.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            var token = stop.Token;
            Task.Run(() => Listen(token, false));
            Task.Run(() => Listen(token, true));
        }

        /// <summary>
        /// Принимать и проверять подключения Chrome.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Задача ожидания подключений до отмены.</returns>
        /// <param name="commands">Короткие запросы к окну Desktop или передача состояний.</param>
        async Task Listen(CancellationToken cancel, bool commands)
        {
            while (!cancel.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = NamedPipeServerStreamAcl.Create(commands ? name + RegionWire.InspectionSuffix : name,
                        commands ? PipeDirection.InOut : PipeDirection.Out, 12, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 1024, 4096, acl);
                    if (!commands) Faulted = false;
                    using (cancel.Register(pipe.Dispose))
                        await pipe.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                    if (!RegionWire.Verify(pipe.SafePipeHandle, true, relay))
                        continue;
                    if (commands)
                    {
                        await Respond(pipe, inspect, cancel, domains).ConfigureAwait(false);
                        continue;
                    }
                    var connected = pipe;
                    pipe = null;
                    _ = Publish(connected, cancel);
                }
                catch (Exception)
                {
                    if (cancel.IsCancellationRequested)
                        return;
                    if (!commands) Faulted = true;
                    await Task.Delay(1500).ConfigureAwait(false);
                }
                finally { pipe?.Dispose(); }
            }
        }

        /// <summary>
        /// Обработать ровно один ограниченный запрос, без команд управления сетью.
        /// </summary>
        /// <param name="pipe">Проверенный канал отдельного запроса.</param>
        /// <param name="inspect">Переход на проверку сайта или возврат занятого окна.</param>
        /// <param name="cancel">Сигнал выключения интеграции.</param>
        /// <param name="domains">Проверка доменов по локальному каталогу.</param>
        /// <returns>Завершение ответа мосту.</returns>
        internal static async Task Respond(System.IO.Stream pipe, Func<string, CancellationToken, Task<bool>> inspect,
            CancellationToken cancel, Func<DomainQuery, CancellationToken, Task<string>> domains = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(3000);
            var length = new byte[4];
            await pipe.ReadExactlyAsync(length, timeout.Token).ConfigureAwait(false);
            int size = BitConverter.ToInt32(length);
            if (size is <= 0 or > RegionWire.Limit) return;
            var bytes = new byte[size];
            await pipe.ReadExactlyAsync(bytes, timeout.Token).ConfigureAwait(false);
            var site = RegionWire.InspectionSite(bytes);
            if (site == null)
            {
                if (domains == null || DomainQuery.Parse(bytes) is not DomainQuery request) return;
                var reply = await domains(request, timeout.Token).ConfigureAwait(false);
                await pipe.WriteAsync(RegionWire.Frame(reply), timeout.Token).ConfigureAwait(false);
                return;
            }
            bool opened = await inspect(site, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(new byte[] { opened ? (byte)1 : (byte)2 }, timeout.Token).ConfigureAwait(false);
        }

        /// <summary>
        /// Передавать изменения и периодически подтверждать связь.
        /// </summary>
        /// <param name="pipe">Канал проверенного моста.</param>
        /// <param name="cancel">Сигнал отмены.</param>
        /// <returns>Задача публикации для одного подключения.</returns>
        async Task Publish(NamedPipeServerStream pipe, CancellationToken cancel)
        {
            Interlocked.Increment(ref users);
            try
            {
                using (pipe)
                using (cancel.Register(pipe.Dispose))
                {
                    string last = null;
                    BrowserMessage message = null;
                    int ticks = 0;
                    while (!cancel.IsCancellationRequested)
                    {
                        string current = Payload;
                        if (last != current)
                        {
                            message = new BrowserMessage(current, message);
                            foreach (var frame in message.Frames)
                            {
                                if (current != Payload)
                                    break;
                                await pipe.WriteAsync(frame, 0, frame.Length, cancel).ConfigureAwait(false);
                            }
                            last = current;
                            ticks = 0;
                        }
                        else if (++ticks >= 16)
                        {
                            var packet = message.Heartbeat;
                            await pipe.WriteAsync(packet, 0, packet.Length, cancel).ConfigureAwait(false);
                            ticks = 0;
                        }
                        await Task.Delay(250, cancel).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception) { /* Браузер закрыл соединение или публикация отменена. */ }
            finally { Interlocked.Decrement(ref users); }
        }

        /// <summary>
        /// Остановить приём и передачу сообщений.
        /// </summary>
        public void Dispose()
        {
            Payload = RegionWire.Offline;
            stop.Cancel();
        }
    }
}
