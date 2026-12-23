using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RelativeProxy
{
    internal static class JsonData
    {
        public static Dictionary<string, object> Obj(params object[] entries)
        {
            var obj = new Dictionary<string, object>();
            for (int i = 0; i < entries.Length; i += 2)
                obj.Add((string)entries[i], entries[i + 1]);
            return obj;
        }

        public static byte[] Encode(object value) => Encoding.UTF8.GetBytes(Json(value));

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
            throw new InvalidDataException("Unsupported JSON value");
        }
    }
}
