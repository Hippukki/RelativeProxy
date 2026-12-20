using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RelativeProxy
{
    internal sealed class RegionData
    {
        [DataContract]
        sealed class Reply
        {
            [DataMember(Name = "ip")]
            public string Ip
            {
                get; set;
            }
            [DataMember(Name = "country_code")]
            public string Country
            {
                get; set;
            }
            [DataMember(Name = "timezone")]
            public string Zone
            {
                get; set;
            }
            [DataMember(Name = "latitude")]
            public string Latitude
            {
                get; set;
            }
            [DataMember(Name = "longitude")]
            public string Longitude
            {
                get; set;
            }
            [DataMember(Name = "accuracy")]
            public double? Accuracy
            {
                get; set;
            }
        }

        public readonly string Packet, Country, Zone;
        public bool Ready
        {
            get
            {
                return Zone != null;
            }
        }
        public static readonly RegionData Failed = new RegionData(RegionWire.Failed);
        public static readonly RegionData Mismatch = new RegionData(RegionWire.Mismatch);
        RegionData(string packet, string country = null, string zone = null)
        {
            Packet = packet;
            Country = country;
            Zone = zone;
        }

        static bool Coordinate(string raw, double max, out double value)
        {
            return double.TryParse(raw, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= max;
        }

        public static RegionData Parse(byte[] body, ExitInfo expected)
        {
            if (body == null || expected == null || body.Length < 2 || body.Length > 4096)
                return Failed;
            try
            {
                Reply data;
                using (var stream = new MemoryStream(body, false))
                    data = (Reply)new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream);
                if (data == null || string.IsNullOrEmpty(data.Ip) || Countries.Name(data.Country) == null)
                    return Failed;
                if (!IPAddress.TryParse(data.Ip, out var ip) || ip.ToString() != expected.Address ||
                    (expected.Country != null && data.Country != expected.Country))
                    return Mismatch;
                if (string.IsNullOrEmpty(data.Zone) || data.Zone.Length > 80 ||
                    !Regex.IsMatch(data.Zone, @"\A(?:UTC|[A-Za-z_]+(?:/[A-Za-z0-9_+-]+)+)\z"))
                    return Failed;
                if (!Coordinate(data.Latitude, 90, out double lat) || !Coordinate(data.Longitude, 180, out double lon))
                    return Failed;
                double accuracy = data.Accuracy.GetValueOrDefault();
                int metres = accuracy > 0 && accuracy <= 20038 ? Math.Max(1, (int)Math.Round(accuracy * 1000)) : 50000;
                // The only strings in this payload are an allowlisted country and an IANA token.
                string packet = string.Format(CultureInfo.InvariantCulture,
                    "{{\"state\":\"ready\",\"country\":\"{0}\",\"zone\":\"{1}\",\"latitude\":{2:R},\"longitude\":{3:R},\"accuracy\":{4}}}",
                    data.Country, data.Zone, lat, lon, metres);
                return new RegionData(packet, data.Country, data.Zone);
            }
            catch (Exception) { return Failed; }
        }
        public static RegionData Fetch(ExitInfo expected, ulong tunnel, CancellationToken cancel)
        {
            var url = new Uri("https://get.geojs.io/v1/ip/geo.json");
            cancel.ThrowIfCancellationRequested();
            if (tunnel == 0 || RouteCheck.InterfaceFor(TunnelConfig.Dns) != tunnel ||
                RouteCheck.InterfaceFor(TunnelConfig.Resolver) != tunnel)
                return Failed;
            var bytes = ExitLookup.Request(url, url.Host, IPAddress.Parse(TunnelConfig.V4), "application/json",
                address => address.AddressFamily == AddressFamily.InterNetwork &&
                    Profile.Allowed(address) && RouteCheck.InterfaceFor(address.ToString()) == tunnel, cancel);
            cancel.ThrowIfCancellationRequested();
            if (RouteCheck.InterfaceFor(TunnelConfig.Resolver) != tunnel)
                return Failed;
            return Parse(bytes, expected);
        }
    }
}
