using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Serialization.Json;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    internal sealed class DisplayError : Exception
    {
        public readonly Diagnostic Diagnostic;
        public DisplayError(string text, EventId reason = EventId.OperationFailed, long code = 0) : base(text)
        {
            Diagnostic = new Diagnostic(reason, code);
        }
    }

    internal sealed class Profile
    {
        public readonly string Scheme, Host, User, Password;
        public readonly int Port;
        public string Address
        {
            get
            {
                return Scheme + "://" + (Host.Contains(":") ? "[" + Host + "]" : Host) + ":" + Port;
            }
        }

        public Profile(string scheme, string host, string port, string user, string pass)
        {
            if (scheme != "http" && scheme != "https")
                throw new DisplayError("Выберите HTTP или HTTPS.", EventId.InvalidProfile);
            host = (host ?? "").Trim();
            if (host.StartsWith("[") && host.EndsWith("]") && host.Contains(":"))
                host = host.Substring(1, host.Length - 2);
            if (host.Length == 0 || host.Length > 253 || host.IndexOfAny(new[] { '/', '@', '#', '?', '%', '\\' }) >= 0 ||
                host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
                throw BadHost();
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() != host)
                    throw BadHost();
                if (ip.IsIPv4MappedToIPv6)
                    ip = ip.MapToIPv4();
                if (!Allowed(ip))
                    throw BadHost();
                host = ip.ToString();
            }
            else
            {
                try
                {
                    host = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host).ToLowerInvariant();
                }
                catch (ArgumentException) { throw BadHost(); }
                if (host.Length > 253 || host == "localhost" || host.All(c => char.IsDigit(c) || c == '.') ||
                    host.Split('.').Any(x => x.Length == 0 || x.Length > 63 || x.StartsWith("-") || x.EndsWith("-") ||
                        x.Any(c => !(c >= 'a' && c <= 'z') && !char.IsDigit(c) && c != '-')))
                    throw BadHost();
            }
            int p;
            if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535)
                throw new DisplayError("Порт должен быть от 1 до 65535.", EventId.InvalidProfile);
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(pass) || user.Contains(":") ||
                user.Any(char.IsControl) || pass.Any(char.IsControl) || user.Length > 256 || pass.Length > 768)
                throw new DisplayError("Проверьте логин и пароль. В логине нельзя использовать двоеточие.", EventId.InvalidProfile);
            Scheme = scheme;
            Host = host;
            Port = p;
            User = user;
            Password = pass;
        }
        static DisplayError BadHost()
        {
            return new DisplayError("Введите IP или домен прокси без протокола, порта и пути. Локальный адрес не поддерживается.", EventId.InvalidProfile);
        }
        public static bool Allowed(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv4MappedToIPv6)
                return false;
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] != 0 && b[0] < 224 && !(b[0] == 169 && b[1] == 254) &&
                !(b[0] == 172 && b[1] == 30 && b[2] == 217 && b[3] < 4);
            return ip.ScopeId == 0 && !ip.ToString().StartsWith("fd8a:f279:64be:", StringComparison.OrdinalIgnoreCase);
        }
        // Only the proxy name is resolved before the guard is installed. All later dials use its pinned IP.
        public IPAddress Resolve()
        {
            IPAddress ip;
            if (IPAddress.TryParse(Host, out ip))
                return ip;
            try
            {
                var job = Dns.GetHostAddressesAsync(Host);
                if (job.Wait(9000))
                {
                    ip = job.Result.Where(Allowed).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
                    if (ip != null)
                        return ip;
                }
            }
            catch (Exception) { }
            throw new DisplayError("Не удалось определить IP прокси. Проверьте имя или укажите адрес вручную.", EventId.ProxyResolutionFailed);
        }

        // Serialized only to the private pipe or Windows Credential Manager.
        public byte[] Encode()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Scheme);
                writer.Write(Host);
                writer.Write(Port.ToString(CultureInfo.InvariantCulture));
                writer.Write(User);
                writer.Write(Password);
                return stream.ToArray();
            }
        }
        public static Profile Decode(byte[] data)
        {
            if (data.Length > 6000)
                throw new InvalidDataException();
            using (var stream = new MemoryStream(data))
            using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var p = new Profile(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString());
                if (stream.Position != stream.Length)
                    throw new InvalidDataException();
                return p;
            }
        }
    }

    internal static partial class TunnelConfig
    {
        public const string Adapter = "RelativeProxy";
        public const string V4 = "172.30.217.1", V6 = "fd8a:f279:64be::1", Dns = "172.30.217.2";
        public const string Resolver = "1.1.1.1", ResolverName = "cloudflare-dns.com";
        static Dictionary<string, object> Obj(params object[] entries)
        {
            var obj = new Dictionary<string, object>();
            for (int i = 0; i < entries.Length; i += 2)
                obj.Add((string)entries[i], entries[i + 1]);
            return obj;
        }
        public static byte[] Build(Profile p, IPAddress ip, TrafficPlan plan = null)
        {
            if (!Profile.Allowed(ip))
                throw new InvalidDataException("Proxy address");
            var inbound = Obj("type", "tun", "tag", "tun-in", "interface_name", Adapter, "mtu", 1400,
                "address", new[] { V4 + "/30", V6 + "/126" }, "stack", "gvisor", "auto_route", true,
                "strict_route", true, "dns_mode", "hijack");
            var upstream = Obj("type", "http", "tag", "upstream", "server", ip.ToString(), "server_port", p.Port,
                "username", p.User, "password", p.Password, "connect_timeout", "12s");
            if (p.Scheme == "https")
                upstream.Add("tls", Obj("enabled", true, "server_name", p.Host));
            var resolver = Obj("type", "https", "tag", "remote", "server", Resolver, "server_port", 443,
                "path", "/dns-query", "tls", Obj("enabled", true, "server_name", ResolverName), "detour", "upstream");
            var rules = new[] {
                Obj("network",new[]{"udp","tcp"},"port",53,"action","hijack-dns"),
                Obj("network",new[]{"udp","icmp"},"action","reject","method","default")
            };
            var config = Obj("log", Obj("level", "warn", "timestamp", false),
                "inbounds", new[] { inbound }, "outbounds", new[] { upstream },
                "dns", Obj("servers", new[] { resolver }, "final", "remote"),
                "route", Obj("auto_detect_interface", true, "rules", rules, "final", "upstream"));
            if (plan != null && plan.Split)
                ConfigureSplit(config, upstream, resolver, plan);
            return Encoding.UTF8.GetBytes(Json(config));
        }

        // Framework 4.8 serializes dictionaries stored in an object as arrays of pairs.
        // Write the fixed container shapes here and let the built-in serializer escape every string.
        static string Json(object value)
        {
            if (value is string)
            {
                using (var stream = new MemoryStream())
                {
                    new DataContractJsonSerializer(typeof(string)).WriteObject(stream, value);
                    return Encoding.UTF8.GetString(stream.ToArray());
                }
            }
            if (value is bool)
                return (bool)value ? "true" : "false";
            if (value is int)
                return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (value is Dictionary<string, object> dict)
                return "{" + string.Join(",", dict.Select(kv => Json(kv.Key) + ":" + Json(kv.Value))) + "}";
            if (value is object[] array)
                return "[" + string.Join(",", array.Select(Json)) + "]";
            throw new InvalidDataException("Config type");
        }
    }

    internal static class Probe
    {
        static TcpClient Open(IPAddress address, int port, out ProxyTiming timing)
        {
            var client = new TcpClient(address.AddressFamily) { ReceiveTimeout = 7000, SendTimeout = 7000 };
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                if (!client.ConnectAsync(address, port).Wait(8000))
                    throw new TimeoutException();
                watch.Stop();
                timing = new ProxyTiming((IPEndPoint)client.Client.LocalEndPoint, watch.ElapsedMilliseconds);
                return client;
            }
            catch { client.Dispose(); throw; }
        }
        static SslStream Secure(Stream plain, string host)
        {
            var tls = new SslStream(plain, false);
            tls.ReadTimeout = 7000;
            tls.WriteTimeout = 7000;
            tls.AuthenticateAsClient(host);
            return tls;
        }
        public static ProxyTiming CheckProxy(Profile p, IPAddress endpoint)
        {
            try
            {
                ProxyTiming timing;
                using (var client = Open(endpoint, p.Port, out timing))
                {
                    Stream link = client.GetStream();
                    if (p.Scheme == "https")
                        link = Secure(link, p.Host);
                    using (link)
                    {
                        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(p.User + ":" + p.Password));
                        string target = TunnelConfig.Resolver + ":443";
                        byte[] bytes = Encoding.ASCII.GetBytes("CONNECT " + target + " HTTP/1.1\r\nHost: " + target +
                            "\r\nProxy-Authorization: Basic " + basic + "\r\n\r\n");
                        try
                        {
                            link.Write(bytes, 0, bytes.Length);
                            link.Flush();
                        }
                        finally { Array.Clear(bytes, 0, bytes.Length); }
                        using (var reader = new StreamReader(link, Encoding.ASCII, false, 1024, true))
                        {
                            var s = new StringBuilder();
                            var end = DateTime.UtcNow.AddSeconds(8);
                            while (s.Length < 1024 && DateTime.UtcNow < end)
                            {
                                int c = reader.Read();
                                if (c < 0 || c == 10)
                                    break;
                                s.Append((char)c);
                            }
                            var parts = s.ToString().Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            int code;
                            if (parts.Length < 2 || !parts[0].StartsWith("HTTP/1.") || !int.TryParse(parts[1], out code))
                                throw new DisplayError("Не удалось прочитать HTTP-ответ. Проверьте протокол и порт.", EventId.BadProxyResponse);
                            if (code == 407)
                                throw new DisplayError("Прокси отклонил вход (407). Проверьте логин, пароль и поддержку Basic.", EventId.ProxyRejected, 407);
                            if (code < 200 || code >= 300)
                                throw new DisplayError("CONNECT к 1.1.1.1:443 отклонён. Код HTTP " + code + ".", EventId.ProxyRejected, code >= 100 && code <= 599 ? code : 0);
                        }
                    }
                }
                return timing;
            }
            catch (DisplayError) { throw; }
            catch (AuthenticationException) { throw new DisplayError("Проверка TLS не пройдена. Проверьте имя прокси и его сертификат.", EventId.ProxyTlsFailed); }
            catch { throw new DisplayError("Прокси не ответил. Проверьте адрес, порт и протокол.", EventId.ProxyNoReply); }
        }

        public static bool CheckDns(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                // A cloudflare-dns.com
                var id = Guid.NewGuid().ToByteArray();
                var packet = new List<byte> { id[0], id[1], 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                foreach (var label in TunnelConfig.ResolverName.Split('.'))
                {
                    packet.Add((byte)label.Length);
                    packet.AddRange(Encoding.ASCII.GetBytes(label));
                }
                packet.AddRange(new byte[] { 0, 0, 1, 0, 1 });
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                using (cancel.Register(udp.Close))
                {
                    udp.Client.ReceiveTimeout = 6000;
                    udp.Client.SendTimeout = 4000;
                    udp.Connect(IPAddress.Parse(TunnelConfig.Dns), 53);
                    udp.Send(packet.ToArray(), packet.Count);
                    var sender = new IPEndPoint(IPAddress.Any, 0);
                    var answer = udp.Receive(ref sender);
                    if (answer.Length < 12 || answer[0] != id[0] || answer[1] != id[1] ||
                        (answer[2] & 128) == 0 || (answer[3] & 15) != 0 || (answer[6] == 0 && answer[7] == 0))
                        return false;
                }
                return true;
            }
            catch { cancel.ThrowIfCancellationRequested(); return false; }
        }

        public static bool CheckTls(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            using (var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveTimeout = 7000, SendTimeout = 7000 })
            using (cancel.Register(client.Close))
            {
                try
                {
                    if (!client.ConnectAsync(IPAddress.Parse(TunnelConfig.Resolver), 443).Wait(8000, cancel))
                        throw new TimeoutException();
                }
                catch (AggregateException ex) { throw ex.GetBaseException(); }
                cancel.ThrowIfCancellationRequested();
                using (var tls = Secure(client.GetStream(), TunnelConfig.ResolverName))
                    return tls.IsAuthenticated;
            }
        }
    }
}
