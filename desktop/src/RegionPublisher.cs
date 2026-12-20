using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    // Per-session local publisher. Only a verified relay in this installation
    // gets snapshots. No HTTP listener, inbound messages or on-disk state.
    internal sealed class RegionPublisher : IDisposable
    {
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly string relay;
        readonly string name;
        readonly PipeSecurity acl;
        int users;
        public bool Connected
        {
            get
            {
                return Volatile.Read(ref users) > 0;
            }
        }
        public volatile string Payload = RegionWire.Offline;
        public volatile bool Faulted;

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
        async Task Listen(CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream(name, PipeDirection.Out, 12, PipeTransmissionMode.Byte,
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
        async Task Publish(NamedPipeServerStream pipe, CancellationToken cancel)
        {
            Interlocked.Increment(ref users);
            try
            {
                using (pipe)
                using (cancel.Register(pipe.Dispose))
                {
                    string last = null;
                    int ticks = 0;
                    while (!cancel.IsCancellationRequested)
                    {
                        string current = Payload;
                        if (last != current || ++ticks >= 16)
                        {
                            var packet = RegionWire.Frame(current);
                            await pipe.WriteAsync(packet, 0, packet.Length, cancel).ConfigureAwait(false);
                            last = current;
                            ticks = 0;
                        }
                        await Task.Delay(250, cancel).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception) { /* Browser closed or connection cancelled. */ }
            finally { Interlocked.Decrement(ref users); }
        }
        public void Dispose()
        {
            Payload = RegionWire.Offline;
            stop.Cancel();
        }
    }
}
