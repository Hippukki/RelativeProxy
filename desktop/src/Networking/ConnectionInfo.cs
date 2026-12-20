using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    // The first sample is the actual proxy connection before TUN starts, without DNS,
    // TLS, authentication or CONNECT. Subsequent samples must not hit the local TUN stack.
    internal sealed class ProxyTiming
    {
        readonly IPAddress source;
        public readonly int Milliseconds;
        public ProxyTiming(IPEndPoint local, long ms)
        {
            source = local.Address;
            Milliseconds = (int)Math.Min(int.MaxValue, Math.Max(1L, ms));
        }
        int OutgoingInterface()
        {
            if (source.Equals(IPAddress.Parse(TunnelConfig.V4)) || source.Equals(IPAddress.Parse(TunnelConfig.V6)))
                return 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.Name == TunnelConfig.Adapter)
                    continue;
                var props = nic.GetIPProperties();
                if (!props.UnicastAddresses.Any(entry => entry.Address.Equals(source)))
                    continue;
                return source.AddressFamily == AddressFamily.InterNetwork
                    ? props.GetIPv4Properties().Index : props.GetIPv6Properties().Index;
            }
            return 0;
        }
        public int Measure(IPAddress endpoint, int port, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            int index = OutgoingInterface();
            if (index <= 0)
                return 0;
            using (var client = new TcpClient(endpoint.AddressFamily))
            using (cancel.Register(client.Close))
            {
                // Winsock IP_UNICAST_IF and IPV6_UNICAST_IF use different byte orders.
                const SocketOptionName unicastInterface = (SocketOptionName)31;
                bool v4 = endpoint.AddressFamily == AddressFamily.InterNetwork;
                client.Client.SetSocketOption(v4 ? SocketOptionLevel.IP : SocketOptionLevel.IPv6, unicastInterface,
                    v4 ? IPAddress.HostToNetworkOrder(index) : index);
                client.Client.Bind(new IPEndPoint(source, 0));
                return Connect(client, endpoint, port, cancel);
            }
        }
        internal static int Connect(TcpClient client, IPAddress ip, int port, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var timer = Stopwatch.StartNew();
            if (!client.ConnectAsync(ip, port).Wait(5000, cancel))
                return 0;
            return Math.Max(1, (int)timer.ElapsedMilliseconds);
        }
    }

    // Only a normalized address and a recognized country code can reach the UI.
    // These are never diagnostic events.
    internal sealed class ExitInfo
    {
        public readonly string Address, Country;
        ExitInfo(string address, string country)
        {
            Address = address;
            Country = country;
        }
        public string Encode()
        {
            return Address + "," + Country;
        }
        public static ExitInfo Decode(string payload)
        {
            if (string.IsNullOrEmpty(payload) || payload.Length > 48)
                return null;
            var parts = payload.Split(',');
            return parts.Length == 2 ? Create(parts[0], parts[1]) : null;
        }
        static ExitInfo Create(string raw, string location)
        {
            IPAddress ip;
            if (string.IsNullOrEmpty(raw) || raw.Length > 45 || raw.IndexOf('%') >= 0 ||
               !IPAddress.TryParse(raw, out ip) || !Profile.Allowed(ip))
                return null;
            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4)
            {
                if (ip.ToString() != raw || bytes[0] == 10 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127))
                    return null;
            }
            else if ((bytes[0] & 0xe0) != 0x20)
                return null;
            string code = location != null && location.Length == 2 ? location.ToUpperInvariant() : null;
            return new ExitInfo(ip.ToString(), Countries.Name(code) != null ? code : null);
        }
        internal static ExitInfo Parse(string body)
        {
            if (string.IsNullOrEmpty(body) || body.Length > 4096)
                return null;
            string ip = null, loc = null;
            foreach (string raw in body.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("ip=", StringComparison.Ordinal))
                {
                    if (ip != null)
                        return null;
                    ip = line.Substring(3);
                }
                else if (line.StartsWith("loc=", StringComparison.Ordinal))
                {
                    if (loc != null)
                        return null;
                    loc = line.Substring(4);
                }
            }
            return Create(ip, loc);
        }
    }

    internal static class ExitLookup
    {
        const string Host = "one.one.one.one";
        static readonly IPAddress Local = IPAddress.Parse(TunnelConfig.V4);
        static readonly Uri Url = new Uri("https://" + TunnelConfig.Resolver + "/cdn-cgi/trace");
        public static ExitInfo Run(ulong tunnel, CancellationToken cancel)
        {
            return ThroughTunnel(tunnel, RouteCheck.InterfaceFor,
                () => Fetch(Url, Host, Local, cancel), cancel);
        }
        internal static ExitInfo ThroughTunnel(ulong tunnel, Func<string, ulong> route,
            Func<ExitInfo> fetch, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (tunnel == 0 || route(TunnelConfig.Resolver) != tunnel)
                return null;
            var info = fetch();
            cancel.ThrowIfCancellationRequested();
            return route(TunnelConfig.Resolver) == tunnel ? info : null;
        }

        internal static ExitInfo Fetch(Uri url, string host, IPAddress local, CancellationToken cancel)
        {
            var bytes = Request(url, host, local, "text/plain", remote => remote.Equals(IPAddress.Parse(url.Host)), cancel);
            return bytes == null ? null : ExitInfo.Parse(Encoding.ASCII.GetString(bytes));
        }

        // Framework 4.8 uses ServicePoint for source address binding. A failed
        // bind must never fall back to ANY. Callers supply fixed HTTPS endpoints.
        internal static byte[] Request(Uri url, string host, IPAddress local, string accept,
            Func<IPAddress, bool> allowed, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (url.Scheme != Uri.UriSchemeHttps)
                throw new IOException();
#pragma warning disable SYSLIB0014
            var request = WebRequest.CreateHttp(url);
#pragma warning restore SYSLIB0014
            request.Proxy = null;
            request.Host = host;
            request.Accept = accept;
            request.AllowAutoRedirect = false;
            request.KeepAlive = false;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Timeout = request.ReadWriteTimeout = 6500;
            request.MaximumResponseHeadersLength = 16;
            request.ServicePoint.BindIPEndPointDelegate = (point, remote, retry) =>
            {
                if (retry != 0 || !allowed(remote.Address))
                    throw new IOException();
                return new IPEndPoint(local, 0);
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(8500);
                using (var response = (HttpWebResponse)request.GetResponseAsync().GetAwaiter().GetResult())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 4096)
                        return null;
                    using (var body = response.GetResponseStream())
                    {
                        byte[] buffer = new byte[4097];
                        int used = 0, n;
                        while (used < buffer.Length)
                        {
                            n = body.ReadAsync(buffer, used, buffer.Length - used, deadline.Token).GetAwaiter().GetResult();
                            if (n == 0)
                                break;
                            used += n;
                        }
                        if (used > 4096 || (response.ContentLength >= 0 && used != response.ContentLength))
                            return null;
                        Array.Resize(ref buffer, used);
                        return buffer;
                    }
                }
            }
        }
    }

    // Polled on the worker's existing supervision loop. No additional writers on
    // the pipe and no wait for an optional network service on the control path.
    internal sealed class ConnectionReadings
    {
        readonly Func<CancellationToken, ExitInfo> lookup;
        readonly Func<CancellationToken, int> ping;
        readonly CancellationToken token;
        int initial;
        Task<ExitInfo> exitJob;
        Task<int> pingJob;

        public ConnectionReadings(int first, Func<CancellationToken, ExitInfo> fetch,
            Func<CancellationToken, int> measure, CancellationToken cancel)
        {
            initial = first;
            lookup = fetch;
            ping = measure;
            token = cancel;
        }

        static T Optional<T>(Func<CancellationToken, T> measure, CancellationToken cancel)
        {
            try
            {
                return measure(cancel);
            }
            catch (Exception) { return default(T); }
        }
        public void Checked(bool online)
        {
            exitJob = null;
            pingJob = null;
            if (!online || token.IsCancellationRequested)
                return;
            exitJob = Task.Run(() => Optional(lookup, token), token);
            pingJob = initial > 0 ? Task.FromResult(initial) : Task.Run(() => Optional(ping, token), token);
            initial = 0;
        }
        public void Publish(Action<string, string> say)
        {
            if (token.IsCancellationRequested)
                return;
            if (pingJob != null && pingJob.Status == TaskStatus.RanToCompletion)
            {
                int ms = pingJob.Result;
                pingJob = null;
                say("PING", ms > 0 ? ms.ToString(CultureInfo.InvariantCulture) : "-");
            }
            if (exitJob != null && exitJob.Status == TaskStatus.RanToCompletion)
            {
                var info = exitJob.Result;
                exitJob = null;
                say("EXIT_IP", info == null ? "-" : info.Encode());
            }
        }
    }
}
