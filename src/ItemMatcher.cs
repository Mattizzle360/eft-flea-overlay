using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TarkovOverlay
{
    public sealed class ItemMatcher
    {
        private class IndexedItem
        {
            public string NormName;
            public string ConfusableKey;
            public string CompactKey;
            public FleaItemResult Item;
        }

        private class CandidateEntry
        {
            public string Text;
            public double Distance;
        }

        private static readonly Regex TrailingStatRegex = new Regex(
            @"\s*(\(\d+/\d+\)|\[\d+/\d+\]|\d+/\d+|x\d+|\(default\)|default)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly HashSet<string> UiStopWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "stash", "gear", "health", "skills", "tasks", "search", "sort", "back", "next", "menu",
            "trade", "flea", "market", "trader", "traders", "character", "hideout", "handbook",
            "services", "presets", "messages", "settings", "filter", "receive", "sell", "buy",
            "weight", "ergonomics", "recoil", "vertical", "horizontal", "durability", "caliber",
            "effective", "distance", "sighting", "range", "muzzle", "velocity", "fire", "mode",
            "single", "auto", "burst", "rate", "rpm", "grid", "size", "slots", "locked", "open",
            "inspect", "modding", "edit", "preset", "linked", "required", "discard", "unload",
            "empty", "none", "all", "new", "use", "info", "close", "apply", "save", "cancel"
        };

        private readonly Dictionary<string, FleaItemResult> _exactByName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByConfusable = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByCompact = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByShortName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByShortCompact = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);

        // Dedicated mod lookups for F10 Inspect Window scanning
        private readonly Dictionary<string, FleaItemResult> _modByName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _modByShort = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _modByShortCompact = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _gunByName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _gunByShort = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);

        private readonly List<IndexedItem> _sellableItems = new List<IndexedItem>();
        private readonly Dictionary<int, List<IndexedItem>> _byLength = new Dictionary<int, List<IndexedItem>>();

        public int SellableItemCount
        {
            get { return _sellableItems.Count; }
        }

        public ItemMatcher(List<FleaItemResult> catalog)
        {
            if (catalog == null) return;

            // Track how many non-preset items share each ShortName so we NEVER misidentify ambiguous items
            // (e.g. "GEN M3" shared by 14 different mags, or "SV-98"/"MP7"/"PM" shared by a gun AND its mags!)
            Dictionary<string, int> shortNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, FleaItemResult> uniqueShortOwner = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
            Dictionary<string, int> modShortCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, FleaItemResult> uniqueModShortOwner = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);

            foreach (FleaItemResult item in catalog)
            {
                if (item == null || !item.IsSellableAnywhere) continue;

                string norm = Normalize(item.Name);
                if (norm.Length < 3 || UiStopWords.Contains(norm)) continue;

                string conf = ToConfusableKey(norm);
                string compact = StripSpaces(conf);

                if (!_exactByName.ContainsKey(norm)) _exactByName[norm] = item;
                if (conf.Length >= 5 && !_exactByConfusable.ContainsKey(conf)) _exactByConfusable[conf] = item;
                if (compact.Length >= 5 && !_exactByCompact.ContainsKey(compact)) _exactByCompact[compact] = item;

                string normShort = Normalize(item.ShortName);
                if (!item.IsPreset && normShort.Length >= 3 && !IsPureNumber(normShort) && !UiStopWords.Contains(normShort))
                {
                    int cnt;
                    shortNameCounts.TryGetValue(normShort, out cnt);
                    shortNameCounts[normShort] = cnt + 1;
                    uniqueShortOwner[normShort] = item;
                }

                // Only index base guns (!IsPreset) for gun lookups so F10 base gun price never double-counts preset parts
                if (item.IsGun && !item.IsPreset)
                {
                    if (!_gunByName.ContainsKey(norm)) _gunByName[norm] = item;
                    if (normShort.Length >= 3 && !_gunByShort.ContainsKey(normShort)) _gunByShort[normShort] = item;
                }
                if (item.IsWeaponMod && !item.IsPreset)
                {
                    if (!_modByName.ContainsKey(norm)) _modByName[norm] = item;
                    if (normShort.Length >= 3 && !IsPureNumber(normShort) && !UiStopWords.Contains(normShort))
                    {
                        int mcnt;
                        modShortCounts.TryGetValue(normShort, out mcnt);
                        modShortCounts[normShort] = mcnt + 1;
                        uniqueModShortOwner[normShort] = item;
                    }
                }

                IndexedItem idx = new IndexedItem { NormName = norm, ConfusableKey = conf, CompactKey = compact, Item = item };
                _sellableItems.Add(idx);

                List<IndexedItem> bucket;
                if (!_byLength.TryGetValue(conf.Length, out bucket))
                {
                    bucket = new List<IndexedItem>();
                    _byLength[conf.Length] = bucket;
                }
                bucket.Add(idx);
            }

            // Register ONLY strictly unique ShortNames (count == 1) to prevent gun/magazine price mix-ups
            foreach (KeyValuePair<string, int> kv in shortNameCounts)
            {
                if (kv.Value != 1) continue;
                FleaItemResult owner = uniqueShortOwner[kv.Key];
                _exactByShortName[kv.Key] = owner;
                string sc = StripSpaces(ToConfusableKey(kv.Key));
                if (sc.Length >= 4 && !_exactByShortCompact.ContainsKey(sc))
                {
                    _exactByShortCompact[sc] = owner;
                }
            }

            foreach (KeyValuePair<string, int> kv in modShortCounts)
            {
                if (kv.Value != 1) continue;
                FleaItemResult owner = uniqueModShortOwner[kv.Key];
                _modByShort[kv.Key] = owner;
                string sc = StripSpaces(ToConfusableKey(kv.Key));
                if (sc.Length >= 3 && !_modByShortCompact.ContainsKey(sc))
                {
                    _modByShortCompact[sc] = owner;
                }
            }

            _sellableItems.Sort(delegate(IndexedItem a, IndexedItem b)
            {
                return b.NormName.Length.CompareTo(a.NormName.Length);
            });
        }

        public FleaItemResult MatchFromSegments(List<OcrTextSegment> segments)
        {
            if (segments == null || segments.Count == 0 || _sellableItems.Count == 0)
            {
                return null;
            }

            List<CandidateEntry> candidates = BuildCandidatesFromSegments(segments);
            if (candidates.Count == 0) return null;

            // Tier 1: Exact normalized full item name match (closest-to-cursor wins)
            foreach (CandidateEntry c in candidates)
            {
                if (UiStopWords.Contains(c.Text)) continue;
                FleaItemResult hit;
                if (_exactByName.TryGetValue(c.Text, out hit)) return hit;
            }

            // Tier 1b: Exact match under Tarkov Bender-font folding & space-free compact key (AK-74N <-> AK74N, L EDX <-> LEDX)
            foreach (CandidateEntry c in candidates)
            {
                string conf = ToConfusableKey(c.Text);
                if (conf.Length < 5) continue;
                FleaItemResult hit;
                if (_exactByConfusable.TryGetValue(conf, out hit)) return hit;

                string compact = StripSpaces(conf);
                if (compact.Length >= 5 && _exactByCompact.TryGetValue(compact, out hit)) return hit;
            }

            // Tier 2: Whole-word substring match (handles adjacent stash items or stack numbers merged onto one line)
            foreach (CandidateEntry c in candidates)
            {
                if (c.Text.Length < 4) continue;
                string paddedExact = " " + c.Text + " ";
                string paddedConf = " " + ToConfusableKey(c.Text) + " ";

                foreach (IndexedItem idx in _sellableItems)
                {
                    if (idx.NormName.Length < 4) break;
                    if (idx.NormName.Length > c.Text.Length) continue;

                    if (idx.NormName.Length >= 6)
                    {
                        if (paddedConf.IndexOf(" " + idx.ConfusableKey + " ", StringComparison.Ordinal) >= 0)
                        {
                            return idx.Item;
                        }
                    }
                    else
                    {
                        if (paddedExact.IndexOf(" " + idx.NormName + " ", StringComparison.Ordinal) >= 0)
                        {
                            return idx.Item;
                        }
                    }
                }
            }

            // Tier 3: Strict fuzzy match on confusable-folded full item names
            // Many names differ by a single character (Dorm room 108/118 key, Compartment C-1/C-3 keycard), so a guess
            // is dropped when another item fits equally well, or nearly as well if the numbers don't match exactly.
            FleaItemResult bestFuzzy = null;
            double bestScore = 0.0;

            foreach (CandidateEntry c in candidates)
            {
                string conf = ToConfusableKey(c.Text);
                if (conf.Length < 6) continue;

                double requiredScore = conf.Length >= 10 ? 0.80 : 0.86;
                IndexedItem best = null;
                int bestDist = int.MaxValue;
                int rivalDist = int.MaxValue; // Closest item with a different name than best

                for (int len = Math.Max(5, conf.Length - 3); len <= conf.Length + 3; len++)
                {
                    List<IndexedItem> bucket;
                    if (!_byLength.TryGetValue(len, out bucket)) continue;

                    // One edit more than an acceptable match, so near rivals are seen too
                    int maxEdits = (int)Math.Floor(Math.Max(conf.Length, len) * (1.0 - requiredScore)) + 1;
                    foreach (IndexedItem idx in bucket)
                    {
                        int dist = LevenshteinBounded(conf, idx.ConfusableKey, maxEdits);
                        if (dist > maxEdits) continue;
                        if (best != null && string.Equals(best.ConfusableKey, idx.ConfusableKey, StringComparison.Ordinal)) continue;

                        if (dist < bestDist)
                        {
                            rivalDist = bestDist;
                            bestDist = dist;
                            best = idx;
                        }
                        else if (dist < rivalDist)
                        {
                            rivalDist = dist;
                        }
                    }
                }

                if (best == null) continue;
                double score = 1.0 - ((double)bestDist / Math.Max(conf.Length, best.ConfusableKey.Length));
                if (score < requiredScore || score <= bestScore) continue;

                bool numbersMatch = string.Equals(NumberSignature(c.Text), NumberSignature(best.NormName), StringComparison.Ordinal);
                if (rivalDist <= bestDist + (numbersMatch ? 0 : 1)) continue;

                bestScore = score;
                bestFuzzy = best.Item;
            }

            if (bestFuzzy != null) return bestFuzzy;

            // Tier 4: ShortName fallback ONLY on segments close to the cursor (<= 95px),
            // catching item tile labels like M4A1, Salewa, IFAK, Propital, PFilter, M855A1, E-motor, ULACH!
            foreach (CandidateEntry c in candidates)
            {
                if (c.Distance > 95.0) continue;
                if (c.Text.Length < 3 || IsPureNumber(c.Text) || UiStopWords.Contains(c.Text)) continue;

                FleaItemResult hit;
                if (_exactByShortName.TryGetValue(c.Text, out hit)) return hit;

                string sc = StripSpaces(ToConfusableKey(c.Text));
                if (sc.Length >= 4 && _exactByShortCompact.TryGetValue(sc, out hit)) return hit;
            }

            return null;
        }

        // Scans all OCR segments from an open Tarkov Weapon Inspect window (F10) to find the base gun + all visible attached mods
        // and calculate the total Mechanic trade-in price!
        public ModdedGunMechanicResult MatchModdedGunForMechanic(List<OcrTextSegment> rawSegments, List<OcrTextSegment> contrastSegments)
        {
            List<OcrTextSegment> allSegs = new List<OcrTextSegment>();
            if (rawSegments != null) allSegs.AddRange(rawSegments);
            if (contrastSegments != null) allSegs.AddRange(contrastSegments);
            if (allSegs.Count == 0) return null;

            List<CandidateEntry> cands = BuildCandidatesFromSegments(allSegs);

            // 1. Identify base gun (!IsPreset only, so receiver price never double-counts preset parts)
            FleaItemResult baseGun = null;
            foreach (CandidateEntry c in cands)
            {
                FleaItemResult g;
                if (_gunByName.TryGetValue(c.Text, out g)) { baseGun = g; break; }
                string conf = ToConfusableKey(c.Text);
                if (conf.Length >= 5 && _exactByConfusable.TryGetValue(conf, out g) && g.IsGun && !g.IsPreset) { baseGun = g; break; }
                string compact = StripSpaces(conf);
                if (compact.Length >= 5 && _exactByCompact.TryGetValue(compact, out g) && g.IsGun && !g.IsPreset) { baseGun = g; break; }
            }
            if (baseGun == null)
            {
                foreach (CandidateEntry c in cands)
                {
                    FleaItemResult g;
                    if (_gunByShort.TryGetValue(c.Text, out g)) { baseGun = g; break; }
                }
            }
            if (baseGun == null)
            {
                // Fallback: whole-word gun shortName inside title line (e.g., "Colt M4A1 5.56x45...")
                foreach (CandidateEntry c in cands)
                {
                    if (c.Text.Length < 4) continue;
                    string padded = " " + c.Text + " ";
                    foreach (KeyValuePair<string, FleaItemResult> kv in _gunByShort)
                    {
                        if (kv.Key.Length >= 4 && padded.IndexOf(" " + kv.Key + " ", StringComparison.Ordinal) >= 0)
                        {
                            baseGun = kv.Value;
                            break;
                        }
                    }
                    if (baseGun != null) break;
                }
            }

            // 2. Collect every unique visible weapon mod from the Inspect window mod strip
            ModdedGunMechanicResult res = new ModdedGunMechanicResult();
            res.BaseGun = baseGun;
            res.BaseGunMechanicRub = baseGun != null
                ? (baseGun.MechanicPriceRub > 0 ? baseGun.MechanicPriceRub : baseGun.BestTraderPriceRub)
                : 0;

            HashSet<string> seenModIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (baseGun != null && !string.IsNullOrEmpty(baseGun.Id))
            {
                seenModIds.Add(baseGun.Id);
            }

            foreach (CandidateEntry c in cands)
            {
                if (c.Text.Length < 3 || IsPureNumber(c.Text) || UiStopWords.Contains(c.Text)) continue;

                FleaItemResult mod = null;
                if (!_modByName.TryGetValue(c.Text, out mod))
                {
                    if (!_modByShort.TryGetValue(c.Text, out mod))
                    {
                        string sc = StripSpaces(ToConfusableKey(c.Text));
                        if (sc.Length >= 4)
                        {
                            _modByShortCompact.TryGetValue(sc, out mod);
                        }
                    }
                }

                if (mod != null && !string.IsNullOrEmpty(mod.Id) && seenModIds.Add(mod.Id))
                {
                    int mechPrice = mod.MechanicPriceRub > 0 ? mod.MechanicPriceRub : mod.BestTraderPriceRub;
                    if (mechPrice > 0)
                    {
                        res.DetectedMods.Add(mod);
                        res.ModsMechanicRub += mechPrice;
                    }
                }
            }

            if (res.BaseGun == null && res.DetectedMods.Count == 0)
            {
                return null;
            }

            res.DetectedMods.Sort(delegate(FleaItemResult a, FleaItemResult b)
            {
                int pa = a.MechanicPriceRub > 0 ? a.MechanicPriceRub : a.BestTraderPriceRub;
                int pb = b.MechanicPriceRub > 0 ? b.MechanicPriceRub : b.BestTraderPriceRub;
                return pb.CompareTo(pa);
            });

            return res;
        }

        private static List<CandidateEntry> BuildCandidatesFromSegments(List<OcrTextSegment> segments)
        {
            List<CandidateEntry> list = new List<CandidateEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<CandidateEntry> cleaned = new List<CandidateEntry>();

            for (int i = 0; i < segments.Count; i++)
            {
                OcrTextSegment seg = segments[i];
                if (seg == null || string.IsNullOrWhiteSpace(seg.Text)) continue;

                string n1 = Normalize(seg.Text);
                if (n1.Length >= 3)
                {
                    CandidateEntry e1 = new CandidateEntry { Text = n1, Distance = seg.DistanceToCursor };
                    cleaned.Add(e1);
                    if (seen.Add(n1)) list.Add(e1);
                }

                string stripped = TrailingStatRegex.Replace(seg.Text, "");
                string n2 = Normalize(stripped);
                if (n2.Length >= 3 && seen.Add(n2))
                {
                    list.Add(new CandidateEntry { Text = n2, Distance = seg.DistanceToCursor });
                }
            }

            for (int i = 0; i < cleaned.Count - 1; i++)
            {
                string combined = cleaned[i].Text + " " + cleaned[i + 1].Text;
                if (combined.Length <= 95 && seen.Add(combined))
                {
                    list.Add(new CandidateEntry
                    {
                        Text = combined,
                        Distance = Math.Min(cleaned[i].Distance, cleaned[i + 1].Distance) + 2.0
                    });
                }
            }

            return list;
        }

        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            StringBuilder sb = new StringBuilder(text.Length);
            bool lastSpace = true;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = FoldChar(text[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastSpace = false;
                }
                else if (ch == '\'' || ch == '\u2019')
                {
                    // Drop apostrophes (e.g. Global Armor's -> global armors)
                }
                else if (ch == '.' || ch == '-' || ch == '/' || ch == '"' || ch == '_' || char.IsWhiteSpace(ch))
                {
                    if (!lastSpace)
                    {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                }
            }

            return sb.ToString().Trim();
        }

        // Fold common Cyrillic homoglyphs (e.g. Russian TT, AK, PM, SVD) and Latin diacritics into ASCII
        private static char FoldChar(char c)
        {
            char low = char.ToLowerInvariant(c);
            if (low <= 127) return low;

            switch (low)
            {
                case '\u0430': return 'a'; // Cyrillic а
                case '\u0432': return 'b'; // Cyrillic в
                case '\u0435': return 'e'; // Cyrillic е
                case '\u0451': return 'e'; // Cyrillic ё
                case '\u043a': return 'k'; // Cyrillic к
                case '\u043c': return 'm'; // Cyrillic м
                case '\u043d': return 'h'; // Cyrillic н
                case '\u043e': return 'o'; // Cyrillic о
                case '\u0440': return 'p'; // Cyrillic р
                case '\u0441': return 'c'; // Cyrillic с
                case '\u0442': return 't'; // Cyrillic т
                case '\u0445': return 'x'; // Cyrillic х
                case '\u00e1': case '\u00e0': case '\u00e4': case '\u00e2': return 'a';
                case '\u00e9': case '\u00e8': case '\u00eb': case '\u00ea': return 'e';
                case '\u00ed': case '\u00ec': case '\u00ef': case '\u00ee': return 'i';
                case '\u00f3': case '\u00f2': case '\u00f6': case '\u00f4': return 'o';
                case '\u00fa': case '\u00f9': case '\u00fc': case '\u00fb': return 'u';
                case '\u00f1': return 'n';
                case '\u00d7': return 'x'; // multiplication sign ×
                case '\u2013': case '\u2014': return '-';
                default: return low;
            }
        }

        private static string ToConfusableKey(string normalized)
        {
            if (string.IsNullOrEmpty(normalized)) return "";
            StringBuilder sb = new StringBuilder(normalized.Length);
            for (int i = 0; i < normalized.Length; i++)
            {
                char c = normalized[i];
                if (c == '0') c = 'o';
                else if (c == '1' || c == 'l') c = 'i';
                else if (c == '5') c = 's';
                sb.Append(c);
            }
            return sb.ToString();
        }

        // All words containing a digit, in look-alike-folded form: "dorm room 108 key" -> "io8|"
        private static string NumberSignature(string normalized)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string word in normalized.Split(' '))
            {
                bool hasDigit = false;
                for (int i = 0; i < word.Length; i++)
                {
                    if (word[i] >= '0' && word[i] <= '9') { hasDigit = true; break; }
                }
                if (hasDigit) sb.Append(ToConfusableKey(word)).Append('|');
            }
            return sb.ToString();
        }

        private static string StripSpaces(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace(" ", "");
        }

        private static bool IsPureNumber(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != ' ' && (c < '0' || c > '9')) return false;
            }
            return true;
        }

        private static int LevenshteinBounded(string s, string t, int maxDist)
        {
            int n = s.Length;
            int m = t.Length;
            if (Math.Abs(n - m) > maxDist) return maxDist + 1;
            if (n == 0) return m;
            if (m == 0) return n;

            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];

            for (int j = 0; j <= m; j++) prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                int rowMin = curr[0];
                char sc = s[i - 1];

                for (int j = 1; j <= m; j++)
                {
                    int cost = (sc == t[j - 1]) ? 0 : 1;
                    int val = Math.Min(
                        Math.Min(curr[j - 1] + 1, prev[j] + 1),
                        prev[j - 1] + cost);
                    curr[j] = val;
                    if (val < rowMin) rowMin = val;
                }

                if (rowMin > maxDist) return maxDist + 1;

                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }

            return prev[m];
        }
    }
}
