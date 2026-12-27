using System.Collections;
using System.Collections.Generic;
using System.Text.Json;

namespace TarkovOverlay
{
    // Parses JSON into plain dictionaries, lists and values
    internal static class Json
    {
        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                return Convert(doc.RootElement) as Dictionary<string, object>;
            }
        }

        private static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> dict = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject()) dict[p.Name] = Convert(p.Value);
                    return dict;
                case JsonValueKind.Array:
                    ArrayList list = new ArrayList(e.GetArrayLength());
                    foreach (JsonElement item in e.EnumerateArray()) list.Add(Convert(item));
                    return list;
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.Number:
                    int i;
                    return e.TryGetInt32(out i) ? (object)i : e.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }
}
