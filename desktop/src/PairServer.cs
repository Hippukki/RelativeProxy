using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    internal static partial class TunnelConfig
    {
        public static byte[] Portable(IEnumerable<KeyValuePair<string, Profile>> profiles, TrafficPlan rules)
        {
            var data = Obj("version", 1, "profiles", profiles.Select(pair =>
            {
                var p = pair.Value;
                if (p == null)
                    throw new InvalidDataException();
                return Obj("name", pair.Key, "scheme", p.Scheme, "host", p.Host, "port", p.Port, "username", p.User, "password", p.Password);
            }).ToArray());
            if (rules != null)
                data["rules"] = Obj("defaultProxy", rules.DefaultProxy, "items",
                rules.Items.Select(r => Obj("kind", r.App ? "windows" : "domain", "name", r.Name, "proxy", r.Proxy)).ToArray());
            var bytes = Encoding.UTF8.GetBytes(Json(data));
            if (bytes.Length > 524288)
                throw new InvalidDataException();
            return bytes;
        }
    }

    internal sealed class PairNetwork
    {
        public readonly IPAddress IP, Mask;
        public readonly string Name;
        public PairNetwork(string name, IPAddress ip, IPAddress mask)
        {
            IP = ip;
            Mask = mask;
            Name = name;
        }
        public override string ToString()
        {
            return Name + "   ·   " + IP;
        }
        public static bool Private(IPAddress ip)
        {
            var a = ip.GetAddressBytes();
            return a.Length == 4 && (a[0] == 10 || a[0] == 192 && a[1] == 168 || a[0] == 172 && a[1] >= 16 && a[1] < 32);
        }
        public bool Contains(IPAddress ip)
        {
            if (IPAddress.IsLoopback(IP))
                return IPAddress.IsLoopback(ip); // local, in-process interoperability tests only
            if (!Private(ip) || IP.Equals(ip))
                return false;
            var a = IP.GetAddressBytes();
            var b = ip.GetAddressBytes();
            var m = Mask.GetAddressBytes();
            return Enumerable.Range(0, 4).All(i => (a[i] & m[i]) == (b[i] & m[i]));
        }
        public static PairNetwork[] List()
        {
            return (from nic in NetworkInterface.GetAllNetworkInterfaces()
                    where nic.OperationalStatus == OperationalStatus.Up && (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet || nic.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)
                    let props = nic.GetIPProperties()
                    from ip in props.UnicastAddresses
                    where Private(ip.Address) && ip.IPv4Mask != null && !ip.IPv4Mask.Equals(IPAddress.Any)
                    orderby props.GatewayAddresses.Count > 0 descending, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 descending
                    select new PairNetwork(nic.Name, ip.Address, ip.IPv4Mask)).ToArray();
        }
    }

    // One session per visible dialog. No HTTP, persistent pairing, DNS lookup or firewall changes.
    internal sealed class PairServer : IDisposable
    {
        readonly PairNetwork network;
        readonly TcpListener listener;
        readonly X509Certificate2 certificate;
        readonly byte[] ticket = RandomBytes(32);
        readonly Stopwatch clock = new Stopwatch();
        readonly TaskCompletionSource<bool> consent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly object gate = new object();
        TcpClient pending;
        Timer timer;
        volatile bool cancelled;
        public string Qr
        {
            get; private set;
        }
        public int Remaining => Math.Max(0, 120 - (int)clock.Elapsed.TotalSeconds);
        static byte[] RandomBytes(int count)
        {
            var data = new byte[count];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(data);
            return data;
        }
        static X509Certificate2 Identity()
        {
            // Reimport the temporary PFX so Schannel can reopen the key on .NET Framework.
#if NETFRAMEWORK
            using(var rsa=new RSACng(2048))
#else
            using (var rsa = RSA.Create())
#endif
            {
                if (rsa.KeySize != 2048)
                    rsa.KeySize = 2048;
                var request = new CertificateRequest("CN=Relative Proxy", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var now = DateTimeOffset.UtcNow;
                using (var temp = request.CreateSelfSigned(now.AddMinutes(-5), now.AddMinutes(6)))
                {
                    var pass = Convert.ToBase64String(RandomBytes(24));
                    var bytes = temp.Export(X509ContentType.Pfx, pass);
                    try
                    {
#if NET9_0_OR_GREATER
                        return X509CertificateLoader.LoadPkcs12(bytes,pass,X509KeyStorageFlags.UserKeySet);
#else
                        return new X509Certificate2(bytes, pass, X509KeyStorageFlags.UserKeySet);
#endif
                    }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
            }
        }
        public PairServer(PairNetwork lan)
        {
            network = lan;
            certificate = Identity();
            listener = new TcpListener(lan.IP, 0);
            try
            {
                listener.ExclusiveAddressUse = true;
                listener.Start(3);
                using (var hash = SHA256.Create())
                    Qr = "RP1|" + lan.IP + "|" + ((IPEndPoint)listener.LocalEndpoint).Port + "|" +
                        Convert.ToBase64String(hash.ComputeHash(certificate.RawData)) + "|" + Convert.ToBase64String(ticket);
                clock.Start();
                timer = new Timer(_ => Dispose(), null, 120000, Timeout.Infinite);
            }
            catch { Dispose(); certificate.Dispose(); throw; }
        }
        public void Allow()
        {
            if (Remaining > 0 && !cancelled)
                consent.TrySetResult(true);
        }
        static void ReadAll(Stream stream, byte[] buffer)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                int n = stream.Read(buffer, read, buffer.Length - read);
                if (n <= 0)
                    throw new EndOfStreamException();
                read += n;
            }
        }
        static void Frame(Stream stream, byte[] bytes)
        {
            var prefix = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(bytes.Length));
            stream.Write(prefix, 0, 4);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
        public bool Serve(Action<string> showCode, Func<byte[]> build)
        {
            try
            {
                while (!cancelled && Remaining > 0)
                {
                    using (var client = listener.AcceptTcpClient())
                    {
                        lock (gate)
                        {
                            if (cancelled)
                                return false;
                            pending = client;
                        }
                        if (!network.Contains(((IPEndPoint)client.Client.RemoteEndPoint).Address))
                            continue;
                        client.ReceiveTimeout = 6000;
                        client.SendTimeout = 6000;
                        using (var tls = new SslStream(client.GetStream(), false))
                        {
                            try
                            {
                                tls.AuthenticateAsServer(certificate, false, SslProtocols.Tls12, false);
                                var sent = new byte[ticket.Length];
                                ReadAll(tls, sent);
                                int diff = 0;
                                for (int i = 0; i < ticket.Length; i++)
                                    diff |= sent[i] ^ ticket[i];
                                if (diff != 0)
                                    continue;
                            }
                            catch (IOException) { continue; }
                            catch (AuthenticationException) { continue; }
                            // Consume ticket before prompting. No second client can share this confirmation.
                            listener.Stop();
                            var code = (BitConverter.ToUInt32(RandomBytes(4), 0) % 1000000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
                            Frame(tls, Encoding.ASCII.GetBytes(code));
                            showCode(code);
                            if (!consent.Task.GetAwaiter().GetResult() || cancelled || Remaining == 0)
                                return false;
                            var bytes = build();
                            try
                            {
                                if (cancelled || Remaining == 0)
                                    return false;
                                Frame(tls, bytes);
                            }
                            finally { Array.Clear(bytes, 0, bytes.Length); }
                            return tls.ReadByte() == 1;
                        }
                    }
                }
            }
            catch (Exception) { return false; }
            finally { Dispose(); certificate.Dispose(); Array.Clear(ticket, 0, ticket.Length); }
            return false;
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (cancelled)
                    return;
                cancelled = true;
                timer?.Dispose();
                consent.TrySetResult(false);
                try
                {
                    listener.Stop();
                }
                catch { }
                try
                {
                    pending?.Close();
                }
                catch { }
            }
        }
    }
}
