using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace TarkovOverlay
{
    public struct WorldPoint2D
    {
        public double X;
        public double Z;
        public WorldPoint2D(double x, double z) { X = x; Z = z; }
    }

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

    public class MapHazardZone
    {
        public string HazardType { get; set; } // "minefield", "sniper"
        public double X { get; set; }
        public double Z { get; set; }
        public List<WorldPoint2D> Outline { get; set; }

        public MapHazardZone()
        {
            Outline = new List<WorldPoint2D>();
        }
    }

    public class MapBossZone
    {
        public string BossName { get; set; }
        public string ZoneName { get; set; }
        public double SpawnChance { get; set; }
        public double X { get; set; }
        public double Z { get; set; }
    }

    public class MapTaskSpot
    {
        public string TaskName { get; set; }
        public string ObjectiveText { get; set; }
        public string QuestItemName { get; set; }
        public string Kind { get; set; } // "quest_item", "plant_mark", "visit"
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public List<WorldPoint2D> Outline { get; set; }

        public MapTaskSpot()
        {
            Outline = new List<WorldPoint2D>();
        }

        public string UniqueKey
        {
            get { return (TaskName ?? "") + "|" + (ObjectiveText ?? ""); }
        }
    }

    public class MapLock
    {
        public bool IsTrunk { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public class MapKey
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ShortName { get; set; }
        public string Description { get; set; } // Says which room or building it opens
        public List<MapLock> Locks { get; set; }
        public List<string> OpensForQuests { get; set; }  // Quests that need the door it opens
        public List<string> HandInQuests { get; set; }    // Quests that only want the key itself

        public MapKey()
        {
            Locks = new List<MapLock>();
            OpensForQuests = new List<string>();
            HandInQuests = new List<string>();
        }

        public bool IsQuestKey
        {
            get { return OpensForQuests.Count > 0 || HandInQuests.Count > 0; }
        }

        public string QuestText
        {
            get
            {
                List<string> parts = new List<string>();
                if (OpensForQuests.Count > 0) parts.Add("Quest: " + string.Join(", ", OpensForQuests));
                if (HandInQuests.Count > 0) parts.Add("Find or hand in for: " + string.Join(", ", HandInQuests));
                return string.Join(" · ", parts);
            }
        }
    }

    public class TarkovMapData
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string NormalizedName { get; set; }
        public double CoordinateRotationDeg { get; set; }
        public List<MapExtractPoint> Extracts { get; set; }
        public List<MapSpawnPoint> PmcSpawns { get; set; }
        public List<MapHazardZone> Hazards { get; set; }
        public List<MapBossZone> BossZones { get; set; }
        public List<MapTaskSpot> Tasks { get; set; }
        public List<MapKey> Keys { get; set; }

        public TarkovMapData()
        {
            Extracts = new List<MapExtractPoint>();
            PmcSpawns = new List<MapSpawnPoint>();
            Hazards = new List<MapHazardZone>();
            BossZones = new List<MapBossZone>();
            Tasks = new List<MapTaskSpot>();
            Keys = new List<MapKey>();
        }

        // Convert raw Unity world (X, Z) into North-Up 2D map coordinates (eastX, northY)
        public void WorldToNorthUp(double worldX, double worldZ, out double eastX, out double northY)
        {
            double rad = CoordinateRotationDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            eastX = worldX * cos - worldZ * sin;
            northY = worldX * sin + worldZ * cos;
        }

        // Convert Unity world yaw (degrees clockwise from +Z) into true North-Up compass bearing [0, 360).
        // Because WorldToNorthUp rotates (x, z) by +CoordinateRotationDeg:
        //   east  = sin(yaw)*cos(rot) - cos(yaw)*sin(rot) = sin(yaw - rot)
        //   north = sin(yaw)*sin(rot) + cos(yaw)*cos(rot) = cos(yaw - rot)
        public double WorldYawToCompassBearing(double worldYawDeg)
        {
            double bearing = (worldYawDeg - CoordinateRotationDeg) % 360.0;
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

        private static readonly Dictionary<string, string> BossFriendlyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "bossBully", "Reshala" },
            { "bossKojaniy", "Shturman" },
            { "bossSanitar", "Sanitar" },
            { "bossGluhar", "Glukhar" },
            { "bossKilla", "Killa" },
            { "bossTagilla", "Tagilla" },
            { "bossBoar", "Kaban" },
            { "bossKolontay", "Kollontay" },
            { "bossKnight", "The Goons" },
            { "bossZryachiy", "Zryachiy" },
            { "sectantPriest", "Cultists" },
            { "exUsecFree", "Rogues" },
            { "PmcBot", "Raiders" }
        };

        private static readonly Dictionary<string, List<TarkovMapData>> _cachedMaps = new Dictionary<string, List<TarkovMapData>>();
        private static readonly object _lock = new object();

        public static Task<List<TarkovMapData>> LoadMapsAsync(string gameMode)
        {
            string mode = string.Equals(gameMode, "pve", StringComparison.OrdinalIgnoreCase) ? "pve" : "regular";
            lock (_lock)
            {
                List<TarkovMapData> cached;
                if (_cachedMaps.TryGetValue(mode, out cached) && cached.Count > 0)
                {
                    return Task.FromResult(cached);
                }
            }

            return Task.Run(delegate
            {

                string mapsUrl = BaseUrl + "/" + mode + "/maps";
                string enUrl = BaseUrl + "/" + mode + "/maps_en";
                string tasksUrl = BaseUrl + "/" + mode + "/tasks";
                string tasksEnUrl = BaseUrl + "/" + mode + "/tasks_en";

                Task<string> mapsTask = Task.Run(delegate { return Http.GetText(mapsUrl); });
                Task<string> enTask = Task.Run(delegate { return Http.GetText(enUrl); });
                Task<string> tasksTask = Task.Run(delegate { try { return Http.GetText(tasksUrl); } catch { return null; } });
                Task<string> tasksEnTask = Task.Run(delegate { try { return Http.GetText(tasksEnUrl); } catch { return null; } });
                string itemsEnUrl = BaseUrl + "/" + mode + "/items_en";
                Task<string> itemsEnTask = Task.Run(delegate { try { return Http.GetText(itemsEnUrl); } catch { return null; } });
                Task.WaitAll(mapsTask, enTask, tasksTask, tasksEnTask, itemsEnTask);


                Dictionary<string, string> en = ParseStringTable(enTask.Result);
                Dictionary<string, string> itemsEn = ParseStringTable(itemsEnTask.Result);
                List<TarkovMapData> result = new List<TarkovMapData>();
                Dictionary<string, TarkovMapData> mapById = new Dictionary<string, TarkovMapData>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, TarkovMapData> mapByNorm = new Dictionary<string, TarkovMapData>(StringComparer.OrdinalIgnoreCase);

                Dictionary<string, object> root = Json.ParseObject(mapsTask.Result);
                if (root == null || !root.ContainsKey("data") || !(root["data"] is Dictionary<string, object>)) return result;
                Dictionary<string, object> data = (Dictionary<string, object>)root["data"];
                if (!data.ContainsKey("maps") || !(data["maps"] is Dictionary<string, object>)) return result;

                Dictionary<string, object> mapsDict = (Dictionary<string, object>)data["maps"];
                foreach (KeyValuePair<string, object> kv in mapsDict)
                {
                    Dictionary<string, object> m = kv.Value as Dictionary<string, object>;
                    if (m == null) continue;

                    string norm = GetString(m, "normalizedName");
                    string id = GetString(m, "id");

                    // Map Ground Zero 21+ & Night Factory IDs onto their primary visual map so tasks match too!
                    if (string.Equals(norm, "ground-zero-21", StringComparison.OrdinalIgnoreCase))
                    {
                        TarkovMapData gz;
                        if (mapByNorm.TryGetValue("ground-zero", out gz) && !string.IsNullOrEmpty(id))
                        {
                            mapById[id] = gz;
                        }
                        continue;
                    }
                    if (string.Equals(norm, "night-factory", StringComparison.OrdinalIgnoreCase))
                    {
                        TarkovMapData fac;
                        if (mapByNorm.TryGetValue("factory", out fac) && !string.IsNullOrEmpty(id))
                        {
                            mapById[id] = fac;
                        }
                        continue;
                    }

                    if (!MainMapNormalizedNames.Contains(norm)) continue;

                    TarkovMapData md = new TarkovMapData();
                    md.Id = id;
                    md.NormalizedName = norm;
                    md.Name = ResolveEn(en, GetString(m, "name"), norm);
                    md.CoordinateRotationDeg = GetDouble(m, "coordinateToCardinalRotation");

                    // 1. Extracts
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

                    // 2. PMC Spawns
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

                    // 3. Hazards (Minefields & Sniper Borders)
                    if (m.ContainsKey("hazards") && m["hazards"] is ArrayList)
                    {
                        foreach (object hzObj in (ArrayList)m["hazards"])
                        {
                            Dictionary<string, object> hz = hzObj as Dictionary<string, object>;
                            if (hz == null) continue;
                            string hType = GetString(hz, "hazardType").ToLowerInvariant();
                            if (hType != "minefield" && hType != "sniper") continue;

                            MapHazardZone zone = new MapHazardZone { HazardType = hType };
                            if (hz.ContainsKey("position") && hz["position"] is Dictionary<string, object>)
                            {
                                Dictionary<string, object> pos = (Dictionary<string, object>)hz["position"];
                                zone.X = GetDouble(pos, "x");
                                zone.Z = GetDouble(pos, "z");
                            }
                            if (hz.ContainsKey("outline") && hz["outline"] is ArrayList)
                            {
                                foreach (object ptObj in (ArrayList)hz["outline"])
                                {
                                    Dictionary<string, object> pt = ptObj as Dictionary<string, object>;
                                    if (pt != null) zone.Outline.Add(new WorldPoint2D(GetDouble(pt, "x"), GetDouble(pt, "z")));
                                }
                            }
                            if (zone.Outline.Count >= 3) md.Hazards.Add(zone);
                        }
                    }

                    // 4. Boss Spawn Zones
                    if (m.ContainsKey("bosses") && m["bosses"] is ArrayList)
                    {
                        HashSet<string> seenBossZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (object bObj in (ArrayList)m["bosses"])
                        {
                            Dictionary<string, object> boss = bObj as Dictionary<string, object>;
                            if (boss == null) continue;
                            string mob = GetString(boss, "mob");
                            string friendly;
                            if (!BossFriendlyNames.TryGetValue(mob, out friendly)) continue;
                            double chance = GetDouble(boss, "spawnChance");
                            if (chance <= 0) continue;

                            if (!boss.ContainsKey("spawnLocations") || !(boss["spawnLocations"] is ArrayList)) continue;
                            foreach (object slObj in (ArrayList)boss["spawnLocations"])
                            {
                                Dictionary<string, object> sl = slObj as Dictionary<string, object>;
                                if (sl == null || !sl.ContainsKey("positions") || !(sl["positions"] is ArrayList)) continue;
                                ArrayList pts = (ArrayList)sl["positions"];
                                if (pts.Count == 0) continue;

                                double sumX = 0, sumZ = 0;
                                int cnt = 0;
                                foreach (object ptObj in pts)
                                {
                                    Dictionary<string, object> pt = ptObj as Dictionary<string, object>;
                                    if (pt == null) continue;
                                    sumX += GetDouble(pt, "x");
                                    sumZ += GetDouble(pt, "z");
                                    cnt++;
                                }
                                if (cnt == 0) continue;

                                double cx = sumX / cnt;
                                double cz = sumZ / cnt;
                                string zName = CleanZoneName(GetString(sl, "name"));
                                string dedupKey = friendly + "|" + Math.Round(cx / 25.0) + "|" + Math.Round(cz / 25.0);
                                if (!seenBossZones.Add(dedupKey)) continue;

                                md.BossZones.Add(new MapBossZone
                                {
                                    BossName = friendly,
                                    ZoneName = zName,
                                    SpawnChance = chance,
                                    X = cx,
                                    Z = cz
                                });
                            }
                        }
                    }

                    AddKeys(md, m, itemsEn);

                    result.Add(md);
                    if (!string.IsNullOrEmpty(id)) mapById[id] = md;
                    mapByNorm[norm] = md;
                }

                // Second pass to make sure Ground Zero 21+ / Night Factory IDs bind even if ordered before base map
                foreach (KeyValuePair<string, object> kv in mapsDict)
                {
                    Dictionary<string, object> m = kv.Value as Dictionary<string, object>;
                    if (m == null) continue;
                    string norm = GetString(m, "normalizedName");
                    string id = GetString(m, "id");
                    if (string.IsNullOrEmpty(id) || mapById.ContainsKey(id)) continue;
                    if (string.Equals(norm, "ground-zero-21", StringComparison.OrdinalIgnoreCase) && mapByNorm.ContainsKey("ground-zero"))
                        mapById[id] = mapByNorm["ground-zero"];
                    else if (string.Equals(norm, "night-factory", StringComparison.OrdinalIgnoreCase) && mapByNorm.ContainsKey("factory"))
                        mapById[id] = mapByNorm["factory"];
                }

                // 5. Tasks & Quest Item Building Highlights
                if (!string.IsNullOrEmpty(tasksTask.Result))
                {
                    try
                    {
                        AttachTasksToMaps(tasksTask.Result, tasksEnTask.Result, mapById);
                    }
                    catch { }
                    try
                    {
                        AttachQuestsToKeys(tasksTask.Result, tasksEnTask.Result, result);
                    }
                    catch { }
                }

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
                    _cachedMaps[mode] = result;
                }
                return result;
            });
        }

        private static void AddKeys(TarkovMapData md, Dictionary<string, object> map, Dictionary<string, string> itemsEn)
        {
            if (!map.ContainsKey("locks") || !(map["locks"] is ArrayList)) return;
            Dictionary<string, MapKey> byId = new Dictionary<string, MapKey>();
            foreach (object raw in (ArrayList)map["locks"])
            {
                Dictionary<string, object> lk = raw as Dictionary<string, object>;
                if (lk == null || !lk.ContainsKey("position") || !(lk["position"] is Dictionary<string, object>)) continue;
                string id = GetString(lk, "key");
                string name = ResolveEn(itemsEn, id + " Name", "");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;

                MapKey key;
                if (!byId.TryGetValue(id, out key))
                {
                    key = new MapKey
                    {
                        Id = id,
                        Name = name,
                        ShortName = ResolveEn(itemsEn, id + " ShortName", name),
                        Description = ResolveEn(itemsEn, id + " Description", "")
                    };
                    byId[id] = key;
                    md.Keys.Add(key);
                }
                Dictionary<string, object> pos = (Dictionary<string, object>)lk["position"];
                key.Locks.Add(new MapLock
                {
                    IsTrunk = GetString(lk, "lockType") == "trunk",
                    X = GetDouble(pos, "x"),
                    Y = GetDouble(pos, "y"),
                    Z = GetDouble(pos, "z")
                });
            }
        }

        private static void AttachQuestsToKeys(string tasksJson, string tasksEnJson, List<TarkovMapData> maps)
        {
            Dictionary<string, List<MapKey>> keys = new Dictionary<string, List<MapKey>>();
            foreach (TarkovMapData md in maps)
            {
                foreach (MapKey k in md.Keys)
                {
                    if (!keys.ContainsKey(k.Id)) keys[k.Id] = new List<MapKey>();
                    keys[k.Id].Add(k);
                }
            }

            Dictionary<string, string> ten = ParseStringTable(tasksEnJson);
            Dictionary<string, object> root = Json.ParseObject(tasksJson);
            Dictionary<string, object> tasks = (Dictionary<string, object>)((Dictionary<string, object>)root["data"])["tasks"];
            foreach (object raw in tasks.Values)
            {
                Dictionary<string, object> task = raw as Dictionary<string, object>;
                if (task == null) continue;
                string name = ResolveEn(ten, GetString(task, "name"), "");
                if (string.IsNullOrEmpty(name)) continue;

                HashSet<string> opens = new HashSet<string>(), handIn = new HashSet<string>();
                foreach (object needed in GetList(task, "neededKeys"))
                {
                    Dictionary<string, object> group = needed as Dictionary<string, object>;
                    if (group != null) CollectIds(GetList(group, "keys"), opens);
                }
                foreach (object objRaw in GetList(task, "objectives"))
                {
                    Dictionary<string, object> obj = objRaw as Dictionary<string, object>;
                    if (obj == null) continue;
                    CollectIds(GetList(obj, "requiredKeys"), opens);
                    // Longer lists mean "any item of this kind", which does not make one key a quest key
                    ArrayList items = GetList(obj, "items");
                    if (items.Count <= 3) CollectIds(items, handIn);
                }

                foreach (string id in opens)
                {
                    if (keys.ContainsKey(id)) foreach (MapKey k in keys[id]) if (!k.OpensForQuests.Contains(name)) k.OpensForQuests.Add(name);
                }
                foreach (string id in handIn)
                {
                    if (!opens.Contains(id) && keys.ContainsKey(id)) foreach (MapKey k in keys[id]) if (!k.HandInQuests.Contains(name)) k.HandInQuests.Add(name);
                }
            }
        }

        private static ArrayList GetList(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) && v is ArrayList ? (ArrayList)v : new ArrayList();
        }

        // Alternatives are nested one level deeper: [["key1", "key2"]]
        private static void CollectIds(ArrayList list, HashSet<string> output)
        {
            foreach (object o in list)
            {
                if (o is ArrayList) CollectIds((ArrayList)o, output);
                else if (o is string) output.Add((string)o);
            }
        }

        private static void AttachTasksToMaps(string tasksJson, string tasksEnJson, Dictionary<string, TarkovMapData> mapById)
        {
            Dictionary<string, string> ten = ParseStringTable(tasksEnJson);
            Dictionary<string, object> root = Json.ParseObject(tasksJson);
            if (root == null || !root.ContainsKey("data") || !(root["data"] is Dictionary<string, object>)) return;
            Dictionary<string, object> data = (Dictionary<string, object>)root["data"];

            // Build questItem ID -> English name lookup
            Dictionary<string, string> questItemNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (data.ContainsKey("questItems") && data["questItems"] is Dictionary<string, object>)
            {
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)data["questItems"])
                {
                    Dictionary<string, object> qi = kv.Value as Dictionary<string, object>;
                    if (qi == null) continue;
                    string qNameKey = GetString(qi, "name");
                    questItemNames[kv.Key] = ResolveEn(ten, qNameKey, qNameKey);
                }
            }

            if (!data.ContainsKey("tasks") || !(data["tasks"] is Dictionary<string, object>)) return;
            Dictionary<string, object> tasksDict = (Dictionary<string, object>)data["tasks"];

            Dictionary<string, HashSet<string>> dedupPerMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, object> kv in tasksDict)
            {
                Dictionary<string, object> task = kv.Value as Dictionary<string, object>;
                if (task == null) continue;
                string taskName = ResolveEn(ten, GetString(task, "name"), "");
                if (string.IsNullOrEmpty(taskName)) continue;
                if (!task.ContainsKey("objectives") || !(task["objectives"] is ArrayList)) continue;

                foreach (object objRaw in (ArrayList)task["objectives"])
                {
                    Dictionary<string, object> obj = objRaw as Dictionary<string, object>;
                    if (obj == null) continue;

                    string objType = GetString(obj, "type");
                    string desc = ResolveEn(ten, GetString(obj, "description"), "");
                    string qItemId = GetString(obj, "questItem");
                    string qItemName = "";
                    if (!string.IsNullOrEmpty(qItemId))
                    {
                        questItemNames.TryGetValue(qItemId, out qItemName);
                    }

                    string kind = "visit";
                    if (string.Equals(objType, "findQuestItem", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(qItemName))
                        kind = "quest_item";
                    else if (string.Equals(objType, "plantItem", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(objType, "plantQuestItem", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(objType, "mark", StringComparison.OrdinalIgnoreCase))
                        kind = "plant_mark";

                    // A) Possible quest item spawn locations
                    if (obj.ContainsKey("possibleLocations") && obj["possibleLocations"] is ArrayList)
                    {
                        foreach (object locRaw in (ArrayList)obj["possibleLocations"])
                        {
                            Dictionary<string, object> loc = locRaw as Dictionary<string, object>;
                            if (loc == null) continue;
                            string mapId = GetString(loc, "map");
                            TarkovMapData targetMap;
                            if (!mapById.TryGetValue(mapId, out targetMap)) continue;
                            if (!loc.ContainsKey("positions") || !(loc["positions"] is ArrayList)) continue;
                            ArrayList positions = (ArrayList)loc["positions"];
                            if (positions.Count == 0) continue;

                            // Compute centroid + bounding polygon if multiple spawn spots in same room/building
                            double sumX = 0, sumY = 0, sumZ = 0;
                            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
                            int cnt = 0;
                            foreach (object pRaw in positions)
                            {
                                Dictionary<string, object> p = pRaw as Dictionary<string, object>;
                                if (p == null) continue;
                                double px = GetDouble(p, "x"), py = GetDouble(p, "y"), pz = GetDouble(p, "z");
                                sumX += px; sumY += py; sumZ += pz;
                                if (px < minX) minX = px; if (px > maxX) maxX = px;
                                if (pz < minZ) minZ = pz; if (pz > maxZ) maxZ = pz;
                                cnt++;
                            }
                            if (cnt == 0) continue;

                            double cx = sumX / cnt, cy = sumY / cnt, cz = sumZ / cnt;
                            if (!AddDedupKey(dedupPerMap, targetMap.NormalizedName, taskName, desc, cx, cz)) continue;

                            MapTaskSpot spot = new MapTaskSpot
                            {
                                TaskName = taskName,
                                ObjectiveText = desc,
                                QuestItemName = qItemName ?? "",
                                Kind = "quest_item",
                                X = cx,
                                Y = cy,
                                Z = cz
                            };
                            // Give quest item building spots a visible room footprint pad (>= 6m)
                            double halfW = Math.Max(4.5, (maxX - minX) * 0.5 + 3.0);
                            double halfH = Math.Max(4.5, (maxZ - minZ) * 0.5 + 3.0);
                            spot.Outline.Add(new WorldPoint2D(cx - halfW, cz - halfH));
                            spot.Outline.Add(new WorldPoint2D(cx + halfW, cz - halfH));
                            spot.Outline.Add(new WorldPoint2D(cx + halfW, cz + halfH));
                            spot.Outline.Add(new WorldPoint2D(cx - halfW, cz + halfH));

                            targetMap.Tasks.Add(spot);
                        }
                    }

                    // B) Task building / area zones with exact building outlines
                    if (obj.ContainsKey("zones") && obj["zones"] is ArrayList)
                    {
                        foreach (object zRaw in (ArrayList)obj["zones"])
                        {
                            Dictionary<string, object> z = zRaw as Dictionary<string, object>;
                            if (z == null) continue;
                            string mapId = GetString(z, "map");
                            TarkovMapData targetMap;
                            if (!mapById.TryGetValue(mapId, out targetMap)) continue;
                            if (!z.ContainsKey("position") || !(z["position"] is Dictionary<string, object>)) continue;

                            Dictionary<string, object> pos = (Dictionary<string, object>)z["position"];
                            double cx = GetDouble(pos, "x");
                            double cy = GetDouble(pos, "y");
                            double cz = GetDouble(pos, "z");

                            if (!AddDedupKey(dedupPerMap, targetMap.NormalizedName, taskName, desc, cx, cz)) continue;

                            MapTaskSpot spot = new MapTaskSpot
                            {
                                TaskName = taskName,
                                ObjectiveText = desc,
                                QuestItemName = qItemName ?? "",
                                Kind = kind,
                                X = cx,
                                Y = cy,
                                Z = cz
                            };

                            if (z.ContainsKey("outline") && z["outline"] is ArrayList)
                            {
                                foreach (object oRaw in (ArrayList)z["outline"])
                                {
                                    Dictionary<string, object> op = oRaw as Dictionary<string, object>;
                                    if (op != null) spot.Outline.Add(new WorldPoint2D(GetDouble(op, "x"), GetDouble(op, "z")));
                                }
                            }
                            if (spot.Outline.Count < 3)
                            {
                                spot.Outline.Add(new WorldPoint2D(cx - 4.5, cz - 4.5));
                                spot.Outline.Add(new WorldPoint2D(cx + 4.5, cz - 4.5));
                                spot.Outline.Add(new WorldPoint2D(cx + 4.5, cz + 4.5));
                                spot.Outline.Add(new WorldPoint2D(cx - 4.5, cz + 4.5));
                            }

                            targetMap.Tasks.Add(spot);
                        }
                    }
                }
            }
        }

        private static bool AddDedupKey(Dictionary<string, HashSet<string>> dedupPerMap, string norm, string taskName, string desc, double cx, double cz)
        {
            HashSet<string> set;
            if (!dedupPerMap.TryGetValue(norm, out set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                dedupPerMap[norm] = set;
            }
            string key = taskName + "|" + desc + "|" + Math.Round(cx / 8.0) + "|" + Math.Round(cz / 8.0);
            return set.Add(key);
        }

        // Bulletproof screenshot map resolver that prevents jumping to a different map when moving mid-raid!
        // Because Tarkov maps share overlapping (X, Z) coordinates around (-300..300, -300..250):
        //  1) If the user is already on a map (locked via EFT log, manual click, or earlier spawn pin in this raid)
        //     AND the new (X, Z) is inside that map's real bounds -> ALWAYS stay on the current map!
        //  2) Only auto-detect across all maps when starting a new raid, unlocked & out-of-bounds, or no active map.
        public static TarkovMapData ResolveMapForScreenshot(
            List<TarkovMapData> maps,
            TarkovMapData currentMap,
            bool mapLocked,
            DateTime? lastPinUtc,
            double x,
            double y,
            double z,
            out bool switchedMap,
            out string detectReason)
        {
            switchedMap = false;
            detectReason = "LOCKED";
            if (maps == null || maps.Count == 0) return currentMap;

            bool withinCurrentBounds = false;
            if (currentMap != null)
            {
                MapVisualMeta curMeta = MapImageService.GetMeta(currentMap.NormalizedName);
                withinCurrentBounds = (curMeta == null) || curMeta.ContainsWorldPoint(x, z, 30.0);
            }

            // RULE 1: If locked onto current map (from EFT log, manual click, or raid start) and inside its bounds -> NEVER switch!
            if (currentMap != null && mapLocked && withinCurrentBounds)
            {
                detectReason = "MAP LOCKED";
                return currentMap;
            }

            // RULE 2: Even if unlocked, if we already pinned on this map within the last 35 minutes (same raid!)
            // and the new position is still inside this map's bounds -> stay on the current map!
            if (currentMap != null && withinCurrentBounds && lastPinUtc.HasValue && (DateTime.UtcNow - lastPinUtc.Value).TotalMinutes <= 35.0)
            {
                detectReason = "SAME RAID";
                return currentMap;
            }

            // RULE 3: Fresh raid or moved outside current map bounds -> auto-detect across all maps
            TarkovMapData bestSpawnMap = null;
            double bestSpawnDist = double.MaxValue;
            foreach (TarkovMapData m in maps)
            {
                MapVisualMeta meta = MapImageService.GetMeta(m.NormalizedName);
                if (meta != null && !meta.ContainsWorldPoint(x, z, 25.0)) continue;

                foreach (MapSpawnPoint sp in m.PmcSpawns)
                {
                    double dx = x - sp.X;
                    double dy = (y - sp.Y) * 2.5; // Strong elevation weight separates maps with overlapping X/Z!
                    double dz = z - sp.Z;
                    double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dist < bestSpawnDist)
                    {
                        bestSpawnDist = dist;
                        bestSpawnMap = m;
                    }
                }
            }

            if (bestSpawnMap != null && bestSpawnDist <= 45.0)
            {
                switchedMap = (currentMap == null || !string.Equals(bestSpawnMap.NormalizedName, currentMap.NormalizedName, StringComparison.OrdinalIgnoreCase));
                detectReason = "AUTO-DETECTED";
                return bestSpawnMap;
            }

            // If we are inside currentMap's bounds and didn't hit an unmistakable spawn on another map, keep currentMap!
            if (currentMap != null && withinCurrentBounds)
            {
                detectReason = "CURRENT MAP";
                return currentMap;
            }

            // Fallback: check which map bounds contain (X, Z) and pick closest landmark
            List<TarkovMapData> bounded = new List<TarkovMapData>();
            foreach (TarkovMapData m in maps)
            {
                MapVisualMeta meta = MapImageService.GetMeta(m.NormalizedName);
                if (meta != null && meta.ContainsWorldPoint(x, z, 25.0)) bounded.Add(m);
            }
            if (bounded.Count == 1)
            {
                switchedMap = (currentMap == null || !string.Equals(bounded[0].NormalizedName, currentMap.NormalizedName, StringComparison.OrdinalIgnoreCase));
                detectReason = "BOUNDS MATCH";
                return bounded[0];
            }

            TarkovMapData bestLandmarkMap = null;
            double bestLandmarkDist = double.MaxValue;
            foreach (TarkovMapData m in bounded)
            {
                double minD = double.MaxValue;
                foreach (MapSpawnPoint sp in m.PmcSpawns)
                {
                    double dx = x - sp.X, dy = (y - sp.Y) * 2.5, dz = z - sp.Z;
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d < minD) minD = d;
                }
                foreach (MapExtractPoint ex in m.Extracts)
                {
                    double dx = x - ex.X, dy = (y - ex.Y) * 2.5, dz = z - ex.Z;
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d < minD) minD = d;
                }
                if (minD < bestLandmarkDist)
                {
                    bestLandmarkDist = minD;
                    bestLandmarkMap = m;
                }
            }

            if (bestLandmarkMap != null && bestLandmarkDist <= 280.0)
            {
                switchedMap = (currentMap == null || !string.Equals(bestLandmarkMap.NormalizedName, currentMap.NormalizedName, StringComparison.OrdinalIgnoreCase));
                detectReason = "AUTO-DETECTED";
                return bestLandmarkMap;
            }

            detectReason = "MANUAL MAP";
            return currentMap;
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

        private static Dictionary<string, string> ParseStringTable(string json)
        {
            Dictionary<string, string> en = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(json)) return en;
            Dictionary<string, object> root = Json.ParseObject(json);
            if (root != null && root.ContainsKey("data") && root["data"] is Dictionary<string, object>)
            {
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)root["data"])
                {
                    if (kv.Value != null) en[kv.Key] = kv.Value.ToString();
                }
            }
            return en;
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
