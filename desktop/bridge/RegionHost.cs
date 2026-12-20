using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy
{
    internal static class RegionHost
    {
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        static bool Registered()
        {
            string path = Registry.GetValue(@"HKEY_CURRENT_USER\" + RegionWire.RegistryKey, "", null) as string;
            return string.Equals(path, Path.Combine(Root, "host.json"), StringComparison.OrdinalIgnoreCase);
        }
        static void Send(Stream output, byte[] packet)
        {
            output.Write(packet, 0, packet.Length);
            output.Flush();
        }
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
                    // There is no request body. Any input, including EOF, stops the relay.
                    Task closed = Task.Run(() => input.ReadByte());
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
                }
                return 0;
            }
            catch { return 1; }
        }
    }
}
