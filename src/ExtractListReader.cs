using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;

namespace TarkovOverlay
{
    public class ExtractListMatch
    {
        public List<MapExtractPoint> Extracts = new List<MapExtractPoint>();
        public int Listed; // EXFIL rows seen, including any whose name was not recognised
    }

    // Reads the extract list Tarkov shows at the start of a raid (or after pressing O) from the picture on screen.
    // Uses only screen pixels and the player's own screenshots: no key presses, no key listening, no game memory.
    public sealed class ExtractListReader : IDisposable
    {
        private const int WatchSeconds = 50; // Countdown is about 12 s; the list can appear before or after it

        private readonly HoverOcrScanner _scanner = new HoverOcrScanner();
        private readonly Func<List<string>, bool> _apply; // Gets the lines read; true once every listed extract is known
        private int _watchId;

        public ExtractListReader(Func<List<string>, bool> apply)
        {
            _apply = apply;
        }

        public void WatchRaidStart()
        {
            if (!_scanner.IsAvailable) return;
            int id = Interlocked.Increment(ref _watchId);
            Thread t = new Thread(delegate() { Watch(id); });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        public void StopWatching()
        {
            Interlocked.Increment(ref _watchId);
        }

        private void Watch(int id)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(WatchSeconds);
            int complete = 0;
            while (DateTime.UtcNow < until && Volatile.Read(ref _watchId) == id)
            {
                try
                {
                    if (NativeMethods.IsTarkovForeground())
                    {
                        List<string> lines;
                        Rectangle screen = System.Windows.Forms.Screen.FromHandle(NativeMethods.GetForegroundWindow()).Bounds;
                        Rectangle area = ListArea(screen.Width, screen.Height);
                        using (Bitmap shot = new Bitmap(area.Width, area.Height))
                        {
                            using (Graphics g = Graphics.FromImage(shot))
                            {
                                g.CopyFromScreen(screen.X + area.X, screen.Y + area.Y, 0, 0, area.Size);
                            }
                            lines = ReadLines(shot, screen.Height);
                        }
                        // The list fades in, so one more look makes sure no row was still missing
                        if (Volatile.Read(ref _watchId) == id && _apply(lines) && ++complete == 2) return;
                    }
                }
                catch { }
                Thread.Sleep(1000);
            }
        }

        // Throws if the file cannot be opened yet
        public void ReadScreenshot(string path)
        {
            if (!_scanner.IsAvailable) return;
            List<string> lines;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (Bitmap full = new Bitmap(fs))
            using (Bitmap part = full.Clone(ListArea(full.Width, full.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                lines = ReadLines(part, full.Height);
            }
            _apply(lines);
        }

        private static Rectangle ListArea(int width, int height)
        {
            return new Rectangle(width / 2, 0, width - width / 2, height * 3 / 4);
        }

        private List<string> ReadLines(Bitmap bmp, int screenHeight)
        {
            List<string> lines = new List<string>();
            foreach (OcrTextSegment s in _scanner.RecognizeSegmentsFromBitmap(bmp, false, screenHeight >= 1300 ? 1 : 2, 0, 0)) lines.Add(s.Text);
            return lines;
        }

        // Null when the lines are not an extract list for this map
        public static ExtractListMatch Match(IEnumerable<string> lines, TarkovMapData map)
        {
            HashSet<string> rows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines)
            {
                if (line.TrimStart().StartsWith("EXF", StringComparison.OrdinalIgnoreCase)) rows.Add(line.Trim());
            }
            if (rows.Count < 2) return null;

            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> labels = new HashSet<string>();
            foreach (string row in rows)
            {
                // "EXFIL01", "EXFILO1" and "EXFIL 01" are one row, also when its name was returned separately
                string label = Fold(row);
                if (label.Length >= 7) labels.Add(label.Substring(0, 7));
            }
            foreach (string line in lines)
            {
                if (line.TrimStart().StartsWith("TRANS", StringComparison.OrdinalIgnoreCase)) continue;
                string name = BestName(line, map.Extracts);
                if (name != null) names.Add(name);
            }
            if (names.Count < 2) return null;

            // Some names exist once for PMCs and once for Scavs: keep the side that the other names point to
            Dictionary<string, List<MapExtractPoint>> byName = new Dictionary<string, List<MapExtractPoint>>(StringComparer.OrdinalIgnoreCase);
            foreach (MapExtractPoint ex in map.Extracts)
            {
                if (!names.Contains(ex.Name)) continue;
                if (!byName.ContainsKey(ex.Name)) byName[ex.Name] = new List<MapExtractPoint>();
                byName[ex.Name].Add(ex);
            }
            int pmc = 0, scav = 0;
            foreach (List<MapExtractPoint> same in byName.Values)
            {
                if (same.Count != 1) continue;
                if (same[0].Faction == "pmc") pmc++;
                else if (same[0].Faction == "scav") scav++;
            }
            string side = scav > pmc ? "scav" : "pmc";

            ExtractListMatch result = new ExtractListMatch { Listed = Math.Max(labels.Count, names.Count) };
            foreach (List<MapExtractPoint> same in byName.Values)
            {
                result.Extracts.Add(same.Find(delegate(MapExtractPoint e) { return e.Faction == side; }) ?? same[0]);
            }
            return result;
        }

        private static string BestName(string line, List<MapExtractPoint> extracts)
        {
            List<string> words = new List<string>(line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            // A countdown can follow the name
            while (words.Count > 0 && (words[words.Count - 1].Contains(":") || words[words.Count - 1].Contains("?"))) words.RemoveAt(words.Count - 1);
            // Drop the label, read as "EXFIL01" or "EXFIL 01"
            if (words.Count > 0 && words[0].StartsWith("EXF", StringComparison.OrdinalIgnoreCase))
            {
                bool numberApart = Fold(words[0]).Length < 7;
                words.RemoveAt(0);
                if (numberApart && words.Count > 1 && words[0].Length <= 2) words.RemoveAt(0);
            }

            string best = null;
            double bestScore = 0;
            bool tie = false;
            // The game may put a short tag before the name, such as "UN" in "UN Dorms V-Ex"
            for (int skip = 0; skip <= 1 && skip < words.Count; skip++)
            {
                if (skip == 1 && words[0].Length > 3) break;
                string text = Fold(string.Join("", words.GetRange(skip, words.Count - skip)));
                foreach (MapExtractPoint ex in extracts)
                {
                    string name = Fold(ex.Name);
                    int longest = Math.Max(name.Length, text.Length);
                    if (longest == 0) continue;
                    double score = 1.0 - (double)Distance(text, name) / longest;
                    if (score < (name.Length < 5 ? 1.0 : 0.8)) continue;
                    bool sameName = string.Equals(best, ex.Name, StringComparison.OrdinalIgnoreCase);
                    if (score > bestScore) { best = ex.Name; bestScore = score; tie = false; }
                    else if (score == bestScore && !sameName) tie = true;
                }
            }
            return tie ? null : best;
        }

        // Letters and digits that text recognition mixes up become the same character
        private static string Fold(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char raw in s.ToUpperInvariant())
            {
                char c = raw;
                if (c == 'O' || c == 'Q') c = '0';
                else if (c == 'I' || c == 'L' || c == '|' || c == '!') c = '1';
                else if (c == 'Z') c = '2';
                else if (c == 'S') c = '5';
                else if (c == 'B') c = '8';
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            }
            return sb.ToString();
        }

        private static int Distance(string a, string b)
        {
            int[] prev = new int[b.Length + 1], cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                }
                int[] swap = prev; prev = cur; cur = swap;
            }
            return prev[b.Length];
        }

        public void Dispose()
        {
            StopWatching();
            _scanner.Dispose();
        }
    }
}
