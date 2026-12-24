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
    public static class TarkovApiService
    {
        private const string BaseUrl = "https://json.tarkov.dev";
        private const string UsdItemId = "5696686a4bdc2da3298b456a";
        private const string EurItemId = "569668774bdc2da3298b4568";
        private const string MechanicTraderId = "5a7c2eca46aef81a7ca2145d";

        private class CatalogCache
        {
            public DateTime LoadedUtc;
            public List<FleaItemResult> Items;
            public double UsdToRub = 168.0;
            public double EurToRub = 185.0;
        }

        private static readonly Dictionary<string, CatalogCache> _catalogs = new Dictionary<string, CatalogCache>();
        private static readonly Dictionary<string, Task<List<FleaItemResult>>> _inFlight = new Dictionary<string, Task<List<FleaItemResult>>>();
        private static readonly object _lock = new object();

        // All 9 Tarkov traders + fallback map
        private static readonly Dictionary<string, string> TraderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "54cb50c76803fa8b248b4571", "Prapor" },
            { "54cb57776803fa99248b456e", "Therapist" },
            { "579dc571d53a0658a154fbec", "Fence" },
            { "58330581ace78e27b8b10cee", "Skier" },
            { "5935c25fb3acc3127c3d8cd9", "Peacekeeper" },
            { "5a7c2eca46aef81a7ca2145d", "Mechanic" },
            { "5ac3b934156ae10c4430e83c", "Ragman" },
            { "5c0647fdd443bc2504c2d371", "Jaeger" },
            { "6617beeaa9cfa777ca915b7c", "Ref" },
            { "638f541a29ffd1183d187f57", "Lightkeeper" }
        };

        public static double GetUsdToRubRate(string gameMode)
        {
            string mode = NormalizeMode(gameMode);
            lock (_lock)
            {
                CatalogCache cached;
                if (_catalogs.TryGetValue(mode, out cached) && cached.UsdToRub > 10.0)
                {
                    return cached.UsdToRub;
                }
            }
            return 168.0;
        }

        public static double GetEurToRubRate(string gameMode)
        {
            string mode = NormalizeMode(gameMode);
            lock (_lock)
            {
                CatalogCache cached;
                if (_catalogs.TryGetValue(mode, out cached) && cached.EurToRub > 10.0)
                {
                    return cached.EurToRub;
                }
            }
            return 185.0;
        }

        public static bool IsCatalogLoaded(string gameMode)
        {
            string mode = NormalizeMode(gameMode);
            lock (_lock)
            {
                CatalogCache cached;
                if (_catalogs.TryGetValue(mode, out cached))
                {
                    return (DateTime.UtcNow - cached.LoadedUtc).TotalMinutes < 5.0;
                }
            }
            return false;
        }

        public static Task<List<FleaItemResult>> EnsureCatalogLoadedAsync(string gameMode, bool forceRefresh)
        {
            string mode = NormalizeMode(gameMode);

            lock (_lock)
            {
                if (!forceRefresh)
                {
                    CatalogCache cached;
                    if (_catalogs.TryGetValue(mode, out cached) && (DateTime.UtcNow - cached.LoadedUtc).TotalMinutes < 5.0)
                    {
                        return Task.FromResult(cached.Items);
                    }
                }

                Task<List<FleaItemResult>> existingTask;
                if (_inFlight.TryGetValue(mode, out existingTask))
                {
                    return existingTask;
                }

                Task<List<FleaItemResult>> fetchTask = Task.Run(delegate
                {
                    try
                    {
                        double usdRate;
                        double eurRate;
                        List<FleaItemResult> loaded = FetchCatalog(mode, out usdRate, out eurRate);
                        lock (_lock)
                        {
                            CatalogCache entry = new CatalogCache();
                            entry.LoadedUtc = DateTime.UtcNow;
                            entry.Items = loaded;
                            entry.UsdToRub = usdRate;
                            entry.EurToRub = eurRate;
                            _catalogs[mode] = entry;
                        }
                        return loaded;
                    }
                    finally
                    {
                        lock (_lock)
                        {
                            _inFlight.Remove(mode);
                        }
                    }
                });

                _inFlight[mode] = fetchTask;
                return fetchTask;
            }
        }

        private static List<FleaItemResult> FetchCatalog(string mode, out double usdToRub, out double eurToRub)
        {
            usdToRub = 168.0;
            eurToRub = 185.0;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            string itemsUrl = BaseUrl + "/" + mode + "/items";
            string enUrl = BaseUrl + "/" + mode + "/items_en";

            Task<string> itemsTask = Task.Run(delegate { return DownloadText(itemsUrl); });
            Task<string> enTask = Task.Run(delegate { return DownloadText(enUrl); });
            Task.WaitAll(itemsTask, enTask);

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;

            Dictionary<string, string> translations = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, object> enRoot = serializer.Deserialize<Dictionary<string, object>>(enTask.Result);
            if (enRoot != null && enRoot.ContainsKey("data") && enRoot["data"] is Dictionary<string, object>)
            {
                Dictionary<string, object> enData = (Dictionary<string, object>)enRoot["data"];
                foreach (KeyValuePair<string, object> kv in enData)
                {
                    if (kv.Value != null)
                    {
                        translations[kv.Key] = kv.Value.ToString();
                    }
                }
            }

            List<FleaItemResult> results = new List<FleaItemResult>(5000);
            Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(itemsTask.Result);
            if (root == null || !root.ContainsKey("data") || !(root["data"] is Dictionary<string, object>))
            {
                return results;
            }

            Dictionary<string, object> data = (Dictionary<string, object>)root["data"];
            if (!data.ContainsKey("items") || !(data["items"] is Dictionary<string, object>))
            {
                return results;
            }

            Dictionary<string, object> itemsMap = (Dictionary<string, object>)data["items"];

            double parsedUsd = ExtractCurrencyBuyRate(itemsMap, UsdItemId);
            if (parsedUsd > 10.0) usdToRub = parsedUsd;
            double parsedEur = ExtractCurrencyBuyRate(itemsMap, EurItemId);
            if (parsedEur > 10.0) eurToRub = parsedEur;

            // Pass 1: parse every item & build id -> FleaItemResult lookup so we can sum gun containsItems for Mechanic
            Dictionary<string, FleaItemResult> byId = new Dictionary<string, FleaItemResult>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, object> kv in itemsMap)
            {
                Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                if (item == null) continue;

                string itemId = GetString(item, "id");
                if (string.IsNullOrEmpty(itemId)) itemId = kv.Key;

                string nameKey = GetString(item, "name");
                string shortKey = GetString(item, "shortName");
                string resolvedName = ResolveTranslation(translations, nameKey, GetString(item, "normalizedName"));
                string resolvedShort = ResolveTranslation(translations, shortKey, resolvedName);
                if (string.IsNullOrEmpty(resolvedName)) continue;

                FleaItemResult r = new FleaItemResult();
                r.Id = itemId;
                r.Name = resolvedName;
                r.ShortName = resolvedShort;
                r.LastLowPrice = GetInt(item, "lastLowPrice");
                r.Low24hPrice = GetInt(item, "low24hPrice");
                r.Avg24hPrice = GetInt(item, "avg24hPrice");
                r.BasePrice = GetInt(item, "basePrice");
                r.LastOfferCount = GetInt(item, "lastOfferCount");
                r.LastScanUtc = ParseUtcDate(GetString(item, "lastScan"));
                r.Width = Math.Max(1, GetInt(item, "width"));
                r.Height = Math.Max(1, GetInt(item, "height"));

                if (item.ContainsKey("types") && item["types"] is ArrayList)
                {
                    ArrayList types = (ArrayList)item["types"];
                    foreach (object t in types)
                    {
                        if (t == null) continue;
                        string ts = t.ToString();
                        if (string.Equals(ts, "noFlea", StringComparison.OrdinalIgnoreCase)) r.IsFleaBanned = true;
                        else if (string.Equals(ts, "gun", StringComparison.OrdinalIgnoreCase)) r.IsGun = true;
                        else if (string.Equals(ts, "preset", StringComparison.OrdinalIgnoreCase)) { r.IsGun = true; r.IsPreset = true; }
                        else if (string.Equals(ts, "mods", StringComparison.OrdinalIgnoreCase) || string.Equals(ts, "pistolGrip", StringComparison.OrdinalIgnoreCase) || string.Equals(ts, "suppressor", StringComparison.OrdinalIgnoreCase)) r.IsWeaponMod = true;
                    }
                }

                int bestTraderRub = 0;
                int bestTraderNative = 0;
                string bestTraderCurrency = "RUB";
                string bestTraderName = "";
                int mechanicRub = 0;

                if (item.ContainsKey("sellToTrader") && item["sellToTrader"] is ArrayList)
                {
                    ArrayList sellList = (ArrayList)item["sellToTrader"];
                    foreach (object sObj in sellList)
                    {
                        Dictionary<string, object> offer = sObj as Dictionary<string, object>;
                        if (offer == null) continue;

                        int priceRub = GetInt(offer, "priceRUB");
                        int nativePrice = GetInt(offer, "price");
                        if (priceRub <= 0) priceRub = nativePrice;

                        string traderId = GetString(offer, "trader");
                        if (string.Equals(traderId, MechanicTraderId, StringComparison.OrdinalIgnoreCase))
                        {
                            if (priceRub > mechanicRub) mechanicRub = priceRub;
                        }

                        if (priceRub > bestTraderRub)
                        {
                            bestTraderRub = priceRub;
                            bestTraderNative = nativePrice > 0 ? nativePrice : priceRub;
                            string cur = GetString(offer, "currency");
                            bestTraderCurrency = string.IsNullOrEmpty(cur) ? "RUB" : cur.ToUpperInvariant();

                            string tName;
                            if (!TraderNames.TryGetValue(traderId, out tName))
                            {
                                tName = "Trader";
                            }
                            bestTraderName = tName;
                        }
                    }
                }

                r.BestTraderPriceRub = bestTraderRub;
                r.BestTraderNativePrice = bestTraderNative;
                r.BestTraderCurrency = bestTraderCurrency;
                r.BestTraderName = bestTraderName;
                r.MechanicPriceRub = mechanicRub;

                byId[itemId] = r;
                results.Add(r);
            }

            // Pass 2: sum default gun build Mechanic price ONLY for base guns (!IsPreset).
            // Presets already include all containsItems inside their sellToTrader price — summing again would double-count!
            foreach (KeyValuePair<string, object> kv in itemsMap)
            {
                Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                if (item == null) continue;

                string itemId = GetString(item, "id");
                if (string.IsNullOrEmpty(itemId)) itemId = kv.Key;

                FleaItemResult r;
                if (!byId.TryGetValue(itemId, out r) || !r.IsGun || r.IsPreset) continue;

                int totalMech = r.MechanicPriceRub;
                int modCount = 0;

                if (item.ContainsKey("containsItems") && item["containsItems"] is ArrayList)
                {
                    ArrayList parts = (ArrayList)item["containsItems"];
                    foreach (object pObj in parts)
                    {
                        Dictionary<string, object> partRef = pObj as Dictionary<string, object>;
                        if (partRef == null) continue;

                        string partId = GetString(partRef, "item");
                        int count = Math.Max(1, GetInt(partRef, "count"));
                        FleaItemResult partItem;
                        if (!string.IsNullOrEmpty(partId) && byId.TryGetValue(partId, out partItem))
                        {
                            int partMech = partItem.MechanicPriceRub > 0 ? partItem.MechanicPriceRub : partItem.BestTraderPriceRub;
                            totalMech += partMech * count;
                            modCount += count;
                        }
                    }
                }

                if (totalMech > 0)
                {
                    r.MechanicDefaultBuildPriceRub = totalMech;
                    r.DefaultModCount = modCount;
                }
            }

            return results;
        }

        private static double ExtractCurrencyBuyRate(Dictionary<string, object> itemsMap, string itemId)
        {
            if (itemsMap == null || !itemsMap.ContainsKey(itemId)) return 0;
            Dictionary<string, object> item = itemsMap[itemId] as Dictionary<string, object>;
            if (item == null) return 0;

            if (item.ContainsKey("buyFromTrader") && item["buyFromTrader"] is ArrayList)
            {
                ArrayList buyList = (ArrayList)item["buyFromTrader"];
                foreach (object bObj in buyList)
                {
                    Dictionary<string, object> offer = bObj as Dictionary<string, object>;
                    if (offer == null) continue;
                    int rub = GetInt(offer, "priceRUB");
                    if (rub <= 0) rub = GetInt(offer, "price");
                    if (rub > 10) return rub;
                }
            }

            int baseP = GetInt(item, "basePrice");
            return baseP > 10 ? baseP : 0;
        }

        private static string DownloadText(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "TarkovFleaOverlay/1.5";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static DateTime? ParseUtcDate(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return null;
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
            {
                return dt;
            }
            return null;
        }

        private static string ResolveTranslation(Dictionary<string, string> map, string key, string fallback)
        {
            if (!string.IsNullOrEmpty(key))
            {
                string val;
                if (map.TryGetValue(key, out val) && !string.IsNullOrEmpty(val))
                {
                    return val;
                }
            }
            return fallback ?? "";
        }

        private static string NormalizeMode(string gameMode)
        {
            return string.Equals(gameMode, "pve", StringComparison.OrdinalIgnoreCase) ? "pve" : "regular";
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return dict[key].ToString();
        }

        private static int GetInt(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return 0;
            int val;
            if (int.TryParse(dict[key].ToString(), out val)) return val;
            double dval;
            if (double.TryParse(dict[key].ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out dval))
            {
                return (int)Math.Round(dval);
            }
            return 0;
        }
    }
}
