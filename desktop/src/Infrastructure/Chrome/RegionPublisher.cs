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
        public RegionPublisher(string host)
        {
            relay = host;
            name = RegionWire.PipeName;
            acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            using (var me = WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(me.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            var token = stop.Token;
            Task.Run(() => Listen(token));
        }

        /// <summary>
        /// Принимать и проверять подключения Chrome.
        /// </summary>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Задача ожидания подключений до отмены.</returns>
        async Task Listen(CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.Out, 12, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 1024, 4096, acl);
                    Faulted = false;
                    using (cancel.Register(pipe.Dispose))
                        await pipe.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                    if (!RegionWire.Verify(pipe.SafePipeHandle, true, relay))
                        continue;
                    var connected = pipe;
                    pipe = null;
                    _ = Publish(connected, cancel);
                }
                catch (Exception)
                {
                    if (cancel.IsCancellationRequested)
                        return;
                    Faulted = true;
                    await Task.Delay(1500).ConfigureAwait(false);
                }
                finally { pipe?.Dispose(); }
            }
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
                            message = new BrowserMessage(current);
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
