using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TarkovOverlay
{
    public class MapExtractPoint
    {
        public string Name { get; set; }
        public string Faction { get; set; } // "pmc", "scav", "shared"
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public class MapSpawnPoint
    {
        public string ZoneName { get; set; }
        public bool IsPmc { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public class TarkovMapData
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string NormalizedName { get; set; }
        public double CoordinateRotationDeg { get; set; }
        public List<MapExtractPoint> Extracts { get; set; }
        public List<MapSpawnPoint> PmcSpawns { get; set; }

        public TarkovMapData()
        {
            Extracts = new List<MapExtractPoint>();
            PmcSpawns = new List<MapSpawnPoint>();
        }

        // Convert raw Unity world (X, Z) into North-Up 2D map coordinates (eastX, northY)
        public void WorldToNorthUp(double worldX, double worldZ, out double eastX, out double northY)
        {
            double rad = CoordinateRotationDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            // Rotate world (X, Z) clockwise by CoordinateRotationDeg so map North points strictly +northY
            eastX = worldX * cos - worldZ * sin;
            northY = worldX * sin + worldZ * cos;
        }

        // Convert Unity world yaw (degrees clockwise from +Z) into true North-Up compass bearing [0, 360)
        public double WorldYawToCompassBearing(double worldYawDeg)
        {
            double bearing = (worldYawDeg + CoordinateRotationDeg) % 360.0;
            if (bearing < 0) bearing += 360.0;
            return bearing;
        }
    }

    public static class MapDataService
    {
        private const string BaseUrl = "https://json.tarkov.dev";

        private static readonly HashSet<string> MainMapNormalizedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "customs", "woods", "shoreline", "interchange", "reserve",
            "streets-of-tarkov", "lighthouse", "factory", "ground-zero", "the-lab"
        };

        private static List<TarkovMapData> _cachedMaps;
        private static readonly object _lock = new object();

        public static Task<List<TarkovMapData>> LoadMapsAsync(string gameMode)
        {
            lock (_lock)
            {
                if (_cachedMaps != null && _cachedMaps.Count > 0)
                {
                    return Task.FromResult(_cachedMaps);
                }
            }

            string mode = string.Equals(gameMode, "pve", StringComparison.OrdinalIgnoreCase) ? "pve" : "regular";
            return Task.Run(delegate
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                string mapsUrl = BaseUrl + "/" + mode + "/maps";
                string enUrl = BaseUrl + "/" + mode + "/maps_en";

                Task<string> mapsTask = Task.Run(delegate { return DownloadText(mapsUrl); });
                Task<string> enTask = Task.Run(delegate { return DownloadText(enUrl); });
                Task.WaitAll(mapsTask, enTask);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;

                Dictionary<string, string> en = new Dictionary<string, string>(StringComparer.Ordinal);
                Dictionary<string, object> enRoot = ser.Deserialize<Dictionary<string, object>>(enTask.Result);
                if (enRoot != null && enRoot.ContainsKey("data") && enRoot["data"] is Dictionary<string, object>)
                {
                    foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)enRoot["data"])
                    {
                        if (kv.Value != null) en[kv.Key] = kv.Value.ToString();
                    }
                }

                List<TarkovMapData> result = new List<TarkovMapData>();
                Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(mapsTask.Result);
                if (root == null || !root.ContainsKey("data") || !(root["data"] is Dictionary<string, object>)) return result;
                Dictionary<string, object> data = (Dictionary<string, object>)root["data"];
                if (!data.ContainsKey("maps") || !(data["maps"] is Dictionary<string, object>)) return result;

                Dictionary<string, object> mapsDict = (Dictionary<string, object>)data["maps"];
                foreach (KeyValuePair<string, object> kv in mapsDict)
                {
                    Dictionary<string, object> m = kv.Value as Dictionary<string, object>;
                    if (m == null) continue;

                    string norm = GetString(m, "normalizedName");
                    if (!MainMapNormalizedNames.Contains(norm)) continue;

                    TarkovMapData md = new TarkovMapData();
                    md.Id = GetString(m, "id");
                    md.NormalizedName = norm;
                    md.Name = ResolveEn(en, GetString(m, "name"), norm);
                    md.CoordinateRotationDeg = GetDouble(m, "coordinateToCardinalRotation");

                    if (m.ContainsKey("extracts") && m["extracts"] is ArrayList)
                    {
                        foreach (object exObj in (ArrayList)m["extracts"])
                        {
                            Dictionary<string, object> ex = exObj as Dictionary<string, object>;
                            if (ex == null || !ex.ContainsKey("position") || !(ex["position"] is Dictionary<string, object>)) continue;
                            Dictionary<string, object> pos = (Dictionary<string, object>)ex["position"];

                            string rawExName = GetString(ex, "name");
                            MapExtractPoint ep = new MapExtractPoint
                            {
                                Name = ResolveEn(en, rawExName, rawExName),
                                Faction = GetString(ex, "faction").ToLowerInvariant(),
                                X = GetDouble(pos, "x"),
                                Y = GetDouble(pos, "y"),
                                Z = GetDouble(pos, "z")
                            };
                            if (string.IsNullOrEmpty(ep.Faction)) ep.Faction = "shared";
                            md.Extracts.Add(ep);
                        }
                    }

                    if (m.ContainsKey("spawns") && m["spawns"] is ArrayList)
                    {
                        foreach (object spObj in (ArrayList)m["spawns"])
                        {
                            Dictionary<string, object> sp = spObj as Dictionary<string, object>;
                            if (sp == null || !sp.ContainsKey("position") || !(sp["position"] is Dictionary<string, object>)) continue;

                            bool isPmc = false;
                            if (sp.ContainsKey("sides") && sp["sides"] is ArrayList)
                            {
                                foreach (object s in (ArrayList)sp["sides"])
                                {
                                    if (s != null && (string.Equals(s.ToString(), "pmc", StringComparison.OrdinalIgnoreCase) || string.Equals(s.ToString(), "all", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        isPmc = true;
                                        break;
                                    }
                                }
                            }
                            if (!isPmc) continue;

                            bool isPlayer = true;
                            if (sp.ContainsKey("categories") && sp["categories"] is ArrayList)
                            {
                                isPlayer = false;
                                foreach (object c in (ArrayList)sp["categories"])
                                {
                                    if (c != null && (string.Equals(c.ToString(), "player", StringComparison.OrdinalIgnoreCase) || string.Equals(c.ToString(), "all", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        isPlayer = true;
                                        break;
                                    }
                                }
                            }
                            if (!isPlayer) continue;

                            Dictionary<string, object> pos = (Dictionary<string, object>)sp["position"];
                            md.PmcSpawns.Add(new MapSpawnPoint
                            {
                                ZoneName = CleanZoneName(GetString(sp, "zoneName")),
                                IsPmc = true,
                                X = GetDouble(pos, "x"),
                                Y = GetDouble(pos, "y"),
                                Z = GetDouble(pos, "z")
                            });
                        }
                    }

                    result.Add(md);
                }

                // Preferred display order
                string[] order = new string[]
                {
                    "customs", "woods", "ground-zero", "shoreline", "interchange",
                    "reserve", "streets-of-tarkov", "lighthouse", "factory", "the-lab"
                };
                result.Sort(delegate(TarkovMapData a, TarkovMapData b)
                {
                    int ia = Array.IndexOf(order, a.NormalizedName);
                    int ib = Array.IndexOf(order, b.NormalizedName);
                    if (ia < 0) ia = 99;
                    if (ib < 0) ib = 99;
                    return ia.CompareTo(ib);
                });

                lock (_lock)
                {
                    _cachedMaps = result;
                }
                return result;
            });
        }

        // Attempts to auto-detect which map a PrintScreen coordinate (X, Y, Z) came from
        // by finding the closest PMC spawn point across all maps (returns null if no close spawn match).
        public static TarkovMapData TryAutoDetectMap(List<TarkovMapData> maps, double x, double y, double z, out MapSpawnPoint nearestSpawn, out double nearestDistMeters)
        {
            nearestSpawn = null;
            nearestDistMeters = double.MaxValue;
            TarkovMapData bestMap = null;
            if (maps == null) return null;

            foreach (TarkovMapData m in maps)
            {
                foreach (MapSpawnPoint sp in m.PmcSpawns)
                {
                    double dx = x - sp.X;
                    double dy = (y - sp.Y) * 1.5; // Weight vertical elevation too
                    double dz = z - sp.Z;
                    double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dist < nearestDistMeters)
                    {
                        nearestDistMeters = dist;
                        nearestSpawn = sp;
                        bestMap = m;
                    }
                }
            }

            // Confident auto-match if within 45m of a known PMC spawn
            return nearestDistMeters <= 45.0 ? bestMap : null;
        }

        public static string CleanZoneName(string zone)
        {
            if (string.IsNullOrEmpty(zone)) return "";
            string s = zone.Trim();
            Guid g;
            if (Guid.TryParse(s, out g)) return "";
            if (s.StartsWith("Zone", StringComparison.OrdinalIgnoreCase) && s.Length > 4)
            {
                s = s.Substring(4);
            }
            StringBuilder sb = new StringBuilder(s.Length + 6);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1])) sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static string DownloadText(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "TarkovFleaOverlay/2.0";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static string ResolveEn(Dictionary<string, string> en, string key, string fallback)
        {
            if (!string.IsNullOrEmpty(key))
            {
                string v;
                if (en.TryGetValue(key, out v) && !string.IsNullOrEmpty(v)) return v;
            }
            return fallback ?? "";
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return dict[key].ToString();
        }

        private static double GetDouble(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return 0;
            double d;
            if (double.TryParse(dict[key].ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            return 0;
        }
    }
}
