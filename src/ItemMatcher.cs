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
            public FleaItemResult Item;
        }

        private static readonly Regex TrailingStatRegex = new Regex(@"\s*(\(\d+/\d+\)|\d+/\d+|x\d+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Guard against common Tarkov UI words accidentally matching short item names via substring
        private static readonly HashSet<string> UiStopWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "stash", "gear", "health", "skills", "tasks", "search", "sort", "back", "next", "menu",
            "trade", "flea", "market", "trader", "traders", "character", "hideout", "handbook",
            "services", "presets", "messages", "settings", "filter", "receive", "sell", "buy"
        };

        private readonly Dictionary<string, FleaItemResult> _exactByName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByConfusable = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly List<IndexedItem> _sellableItems = new List<IndexedItem>();
        private readonly Dictionary<int, List<IndexedItem>> _byLength = new Dictionary<int, List<IndexedItem>>();

        public int SellableItemCount
        {
            get { return _sellableItems.Count; }
        }

        public ItemMatcher(List<FleaItemResult> catalog)
        {
            if (catalog == null) return;

            foreach (FleaItemResult item in catalog)
            {
                // Include EVERY item that can be sold on the Flea Market OR to any Trader
                if (item == null || !item.IsSellableAnywhere) continue;

                string norm = Normalize(item.Name);
                if (norm.Length < 3 || UiStopWords.Contains(norm)) continue;

                string conf = ToConfusableKey(norm);

                if (!_exactByName.ContainsKey(norm))
                {
                    _exactByName[norm] = item;
                }
                if (conf.Length >= 5 && !_exactByConfusable.ContainsKey(conf))
                {
                    _exactByConfusable[conf] = item;
                }

                IndexedItem idx = new IndexedItem { NormName = norm, ConfusableKey = conf, Item = item };
                _sellableItems.Add(idx);

                List<IndexedItem> bucket;
                if (!_byLength.TryGetValue(conf.Length, out bucket))
                {
                    bucket = new List<IndexedItem>();
                    _byLength[conf.Length] = bucket;
                }
                bucket.Add(idx);
            }

            _sellableItems.Sort(delegate(IndexedItem a, IndexedItem b)
            {
                return b.NormName.Length.CompareTo(a.NormName.Length);
            });
        }

        // Segments are already sorted closest-to-cursor first!
        public FleaItemResult MatchFromSegments(List<OcrTextSegment> segments)
        {
            if (segments == null || segments.Count == 0 || _sellableItems.Count == 0)
            {
                return null;
            }

            List<string> candidates = BuildCandidatesFromSegments(segments);
            if (candidates.Count == 0) return null;

            // Tier 1: Exact normalized full item name match (closest-to-cursor candidate wins!)
            foreach (string cand in candidates)
            {
                if (UiStopWords.Contains(cand)) continue;
                FleaItemResult hit;
                if (_exactByName.TryGetValue(cand, out hit))
                {
                    return hit;
                }
            }

            // Tier 1b: Exact match under Tarkov Bender-font lookalike folding (0/o, 1/l/i, 5/s)
            foreach (string cand in candidates)
            {
                string conf = ToConfusableKey(cand);
                if (conf.Length < 5) continue;
                FleaItemResult hit;
                if (_exactByConfusable.TryGetValue(conf, out hit))
                {
                    return hit;
                }
            }

            // Tier 2: Whole-word substring match (handles adjacent stash items or stack numbers merged onto one line,
            // including 5-letter items like Bolts, Sugar, Wires, Relay!)
            foreach (string cand in candidates)
            {
                if (cand.Length < 4) continue;
                string paddedExact = " " + cand + " ";
                string paddedConf = " " + ToConfusableKey(cand) + " ";

                foreach (IndexedItem idx in _sellableItems)
                {
                    if (idx.NormName.Length < 4) break;
                    if (idx.NormName.Length > cand.Length) continue;

                    if (idx.NormName.Length >= 6)
                    {
                        if (paddedConf.IndexOf(" " + idx.ConfusableKey + " ", StringComparison.Ordinal) >= 0)
                        {
                            return idx.Item;
                        }
                    }
                    else
                    {
                        // For 4-5 char names (e.g. "bolts", "sugar", "wires"), require exact un-folded whole word
                        if (paddedExact.IndexOf(" " + idx.NormName + " ", StringComparison.Ordinal) >= 0)
                        {
                            return idx.Item;
                        }
                    }
                }
            }

            // Tier 3: Strict fuzzy match on confusable-folded text
            FleaItemResult bestFuzzy = null;
            double bestScore = 0.80;

            foreach (string cand in candidates)
            {
                string conf = ToConfusableKey(cand);
                if (conf.Length < 6) continue;

                double requiredScore = conf.Length >= 10 ? 0.80 : 0.86;
                double threshold = Math.Max(bestScore, requiredScore);

                int minLen = Math.Max(5, conf.Length - 3);
                int maxLen = conf.Length + 3;

                for (int len = minLen; len <= maxLen; len++)
                {
                    List<IndexedItem> bucket;
                    if (!_byLength.TryGetValue(len, out bucket)) continue;

                    foreach (IndexedItem idx in bucket)
                    {
                        int maxLenPair = Math.Max(conf.Length, idx.ConfusableKey.Length);
                        int maxEdits = (int)Math.Floor(maxLenPair * (1.0 - threshold)) + 1;
                        int dist = LevenshteinBounded(conf, idx.ConfusableKey, maxEdits);
                        if (dist > maxEdits) continue;

                        double score = 1.0 - ((double)dist / maxLenPair);
                        if (score >= threshold && score > bestScore)
                        {
                            bestScore = score;
                            bestFuzzy = idx.Item;
                        }
                    }
                }
            }

            return bestFuzzy;
        }

        private static List<string> BuildCandidatesFromSegments(List<OcrTextSegment> segments)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<string> cleaned = new List<string>();

            for (int i = 0; i < segments.Count; i++)
            {
                string raw = segments[i] != null ? segments[i].Text : null;
                if (string.IsNullOrWhiteSpace(raw)) continue;

                string n1 = Normalize(raw);
                if (n1.Length >= 3)
                {
                    cleaned.Add(n1);
                    if (seen.Add(n1)) list.Add(n1);
                }

                string stripped = TrailingStatRegex.Replace(raw, "");
                string n2 = Normalize(stripped);
                if (n2.Length >= 3 && seen.Add(n2))
                {
                    list.Add(n2);
                }
            }

            // Combine adjacent segments (e.g. wrapped 2-line Tarkov weapon/key names)
            for (int i = 0; i < cleaned.Count - 1; i++)
            {
                string combined = cleaned[i] + " " + cleaned[i + 1];
                if (combined.Length <= 90 && seen.Add(combined))
                {
                    list.Add(combined);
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
                char ch = char.ToLowerInvariant(text[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastSpace = false;
                }
                else if (ch == '.' || ch == '-' || ch == '/' || ch == '"')
                {
                    if (!lastSpace)
                    {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                }
                else if (char.IsWhiteSpace(ch))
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
