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

        private readonly Dictionary<string, FleaItemResult> _exactByName = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, FleaItemResult> _exactByConfusable = new Dictionary<string, FleaItemResult>(StringComparer.Ordinal);
        private readonly List<IndexedItem> _fleaItems = new List<IndexedItem>();
        private readonly Dictionary<int, List<IndexedItem>> _byLength = new Dictionary<int, List<IndexedItem>>();

        public int FleaItemCount
        {
            get { return _fleaItems.Count; }
        }

        public ItemMatcher(List<FleaItemResult> catalog)
        {
            if (catalog == null) return;

            foreach (FleaItemResult item in catalog)
            {
                // Strictly ONLY items that can be sold on the Flea Market
                if (item == null || !item.HasFleaPrice) continue;

                string norm = Normalize(item.Name);
                if (norm.Length < 3) continue;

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
                _fleaItems.Add(idx);

                List<IndexedItem> bucket;
                if (!_byLength.TryGetValue(conf.Length, out bucket))
                {
                    bucket = new List<IndexedItem>();
                    _byLength[conf.Length] = bucket;
                }
                bucket.Add(idx);
            }

            _fleaItems.Sort(delegate(IndexedItem a, IndexedItem b)
            {
                return b.NormName.Length.CompareTo(a.NormName.Length);
            });
        }

        public FleaItemResult MatchFromOcrLines(List<string> ocrLines)
        {
            if (ocrLines == null || ocrLines.Count == 0 || _fleaItems.Count == 0)
            {
                return null;
            }

            List<string> candidates = BuildCandidates(ocrLines);
            if (candidates.Count == 0) return null;

            // Tier 1: Exact normalized full name match (prefer longest)
            FleaItemResult bestExact = null;
            int bestExactLen = 0;
            foreach (string cand in candidates)
            {
                FleaItemResult hit;
                if (_exactByName.TryGetValue(cand, out hit))
                {
                    if (cand.Length > bestExactLen)
                    {
                        bestExact = hit;
                        bestExactLen = cand.Length;
                    }
                }
            }
            if (bestExact != null) return bestExact;

            // Tier 1b: Exact match under Tarkov Bender-font lookalike folding (0/o, 1/l/i, 5/s)
            foreach (string cand in candidates)
            {
                string conf = ToConfusableKey(cand);
                if (conf.Length < 5) continue;
                FleaItemResult hit;
                if (_exactByConfusable.TryGetValue(conf, out hit))
                {
                    if (conf.Length > bestExactLen)
                    {
                        bestExact = hit;
                        bestExactLen = conf.Length;
                    }
                }
            }
            if (bestExact != null) return bestExact;

            // Tier 2: Whole-word substring match (handles inventory numbers/icons merged onto same OCR line)
            foreach (string cand in candidates)
            {
                if (cand.Length < 6) continue;
                string paddedCand = " " + ToConfusableKey(cand) + " ";

                foreach (IndexedItem idx in _fleaItems)
                {
                    if (idx.ConfusableKey.Length < 6) break;
                    if (idx.ConfusableKey.Length > cand.Length) continue;

                    if (paddedCand.IndexOf(" " + idx.ConfusableKey + " ", StringComparison.Ordinal) >= 0)
                    {
                        return idx.Item;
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

                // Require higher precision for shorter names (6-9 chars) to prevent false positives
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

        private static List<string> BuildCandidates(List<string> rawLines)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            List<string> cleanedLines = new List<string>();
            for (int i = 0; i < rawLines.Count; i++)
            {
                string raw = rawLines[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;

                string n1 = Normalize(raw);
                if (n1.Length >= 3)
                {
                    cleanedLines.Add(n1);
                    if (seen.Add(n1)) list.Add(n1);
                }

                string stripped = TrailingStatRegex.Replace(raw, "");
                string n2 = Normalize(stripped);
                if (n2.Length >= 3 && seen.Add(n2))
                {
                    list.Add(n2);
                }
            }

            for (int i = 0; i < cleanedLines.Count - 1; i++)
            {
                string combined = cleanedLines[i] + " " + cleanedLines[i + 1];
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

        // Fold common Tarkov Bender-font OCR confusions (0/o, 1/l/i, 5/s)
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
