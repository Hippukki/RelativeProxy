using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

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
}
