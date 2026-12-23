using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static RelativeProxy.JsonData;

namespace RelativeProxy
{
    // RP1 omits "rules" when the phone should keep its current routes.
    internal static class TransferPacket
    {
        const int MaxBytes = 524288;

        public static byte[] Encode(IEnumerable<KeyValuePair<string, Profile>> profiles, TrafficPlan rules)
        {
            var data = Obj("version", 1, "profiles", profiles.Select(pair =>
            {
                var p = pair.Value ?? throw new InvalidDataException();
                return Obj("name", pair.Key, "scheme", p.Scheme, "host", p.Host, "port", p.Port,
                    "username", p.User, "password", p.Password);
            }).ToArray());
            if (rules != null)
            {
                var items = rules.Items.Select(r =>
                    Obj("kind", r.App ? "windows" : "domain", "name", r.Name, "proxy", r.Proxy));
                data["rules"] = Obj("defaultProxy", rules.DefaultProxy, "items", items.ToArray());
            }

            var bytes = JsonData.Encode(data);
            if (bytes.Length <= MaxBytes)
                return bytes;
            Array.Clear(bytes, 0, bytes.Length);
            throw new InvalidDataException();
        }
    }
}
