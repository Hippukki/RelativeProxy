using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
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

        public static readonly RegionData Failed = new RegionData(RegionWire.Failed);
        public static readonly RegionData Mismatch = new RegionData(RegionWire.Mismatch);

        public readonly string Country, Zone;
        readonly string failurePacket;
        readonly double latitude, longitude;
        readonly int accuracyMetres;

        public bool Ready => Zone != null;
        public string Packet => PacketFor(TrafficPlan.All);

        RegionData(string failurePacket)
        {
            this.failurePacket = failurePacket;
        }

        RegionData(Reply data, double latitude, double longitude, int accuracyMetres)
        {
            Country = data.Country;
            Zone = data.Zone;
            this.latitude = latitude;
            this.longitude = longitude;
            this.accuracyMetres = accuracyMetres;
        }

        public string PacketFor(TrafficPlan plan)
        {
            if (!Ready)
                return failurePacket;
            if (!plan.BrowserUsed)
                return RegionWire.Direct;

            // Emit the scope and the validated region in one pass. No IP, app or profile fields.
            string scope = "\"state\":\"ready\"";
            if (plan.Split && plan.Items.Any(rule => !rule.App))
            {
                // RouteEntry.Domain accepts only normalized ASCII DNS labels.
                var domains = plan.Items.Where(rule => !rule.App)
                    .Select(rule => "\"" + (rule.Proxy ? "+" : "-") + rule.Name + "\"");
                scope = "\"state\":\"scoped\",\"defaultProxy\":" + (plan.BrowserDefault ? "true" : "false") +
                    ",\"domains\":[" + string.Join(",", domains) + "]";
            }

            return string.Format(CultureInfo.InvariantCulture,
                "{{{0},\"country\":\"{1}\",\"zone\":\"{2}\",\"latitude\":{3:R},\"longitude\":{4:R},\"accuracy\":{5}}}",
                scope, Country, Zone, latitude, longitude, accuracyMetres);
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
                return new RegionData(data, lat, lon, metres);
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
