using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace RelativeProxy
{
    internal sealed class RouteEntry
    {
        public readonly bool App, Proxy;
        public readonly string Name, Key;
        public readonly int Depth;

        public RouteEntry(bool app, bool proxy, string text)
        {
            App = app;
            Proxy = proxy;
            Name = app ? AppName(text) : Domain(text);
            Key = (app ? "app/" : "web/") + Name;
            Depth = app ? 0 : Name.Count(c => c == '.') + 1;
        }

        public bool MatchesDomain(string domain) =>
            !App && (Name.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                domain?.EndsWith("." + Name, StringComparison.OrdinalIgnoreCase) == true);

        public RouteEntry Move()
        {
            return new RouteEntry(App, !Proxy, Name);
        }

        public static string AppName(string value)
        {
            string s = (value ?? "").Trim().ToLowerInvariant();
            if (s.Length < 5 || s.Length > 255 || !s.EndsWith(".exe", StringComparison.Ordinal) ||
               s.StartsWith(".") || s.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0 ||
               s.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw new DisplayError("Выберите программу или введите имя файла, например chrome.exe.");
            if (s == "relativeproxy.exe" || s == "sing-box.exe" || s == "relativeproxy.regionhost.exe")
                throw new DisplayError("Сетевые процессы клиента зарезервированы для работы туннеля.");
            return s;
        }

        public static string Domain(string value)
        {
            var s = (value ?? "").Trim();
            if (s.Length > 2048 || s.Any(char.IsControl))
                throw BadDomain();
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(s, UriKind.Absolute, out var url) || url.UserInfo.Length != 0 || url.HostNameType != UriHostNameType.Dns)
                    throw BadDomain();
                s = url.Host;
            }
            if (s.StartsWith("*.", StringComparison.Ordinal))
                s = s.Substring(2);
            if (s.EndsWith(".", StringComparison.Ordinal))
                s = s.Substring(0, s.Length - 1);
            if (s.Length == 0 || s.Length > 253 || s.Any(c => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                throw BadDomain();
            try
            {
                s = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(s).ToLowerInvariant();
            }
            catch (ArgumentException) { throw BadDomain(); }
            var labels = s.Split('.');
            if (s.Length > 253 || labels.Length < 2 || labels.Last().All(char.IsDigit) || IPAddress.TryParse(s, out _) ||
                s.EndsWith(".localhost", StringComparison.Ordinal) ||
                labels.Any(part => part.Length < 1 || part.Length > 63 || part.StartsWith("-") || part.EndsWith("-") ||
                    part.Any(c => !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-')))
                throw BadDomain();
            return s;
        }

        static DisplayError BadDomain()
        {
            return new DisplayError("Введите домен или ссылку, например example.org. IP-адреса и маски внутри имени не поддерживаются.");
        }

        // Go RE2, literal basename only. No user-supplied regular expressions.
        public static string ProcessPattern(string name)
        {
            var b = new StringBuilder(@"(?i)(?:^|[\\/])");
            foreach (char c in name)
            {
                if (@"\.+*?()|[]{}^$".IndexOf(c) >= 0)
                    b.Append('\\');
                b.Append(c);
            }
            return b.Append('$').ToString();
        }
    }
}
