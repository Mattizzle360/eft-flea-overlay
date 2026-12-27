using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace TarkovOverlay
{
    public class ScreenshotLocation
    {
        public string FilePath { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double WorldYawDeg { get; set; } // Degrees clockwise from Unity +Z axis
        public DateTime TimestampLocal { get; set; }
    }

    // 100% external watcher for Escape from Tarkov's native Screenshots folder.
    // Works with ANY key bound to "Take screenshot" in Tarkov Settings -> Controls (PrintScreen, F12, Insert, etc.).
    public sealed class ScreenshotWatcher : IDisposable
    {
        private static readonly Regex CoordsRegex = new Regex(
            @"_(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?)_(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?)_",
            RegexOptions.Compiled);

        // Exact name of a screenshot taken outside a raid, e.g. "2026-12-26[15-33] (0).png"
        private static readonly Regex MenuShotRegex = new Regex(@"^\d{4}-\d{2}-\d{2}\[\d{2}-\d{2}\] \(\d+\)\.png$", RegexOptions.Compiled);

        private readonly List<string> _candidateDirs = new List<string>();
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        private readonly HashSet<string> _attachedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DateTime _startedUtc;
        private Timer _dirCheckTimer;
        private bool _disposed;

        public bool AutoDeleteAfterRead { get; set; }
        public event Action<ScreenshotLocation> LocationDetected;
        public Action<string> ReadPicture { get; set; } // Gets each raid screenshot before it is deleted

        public ScreenshotWatcher()
        {
            _startedUtc = DateTime.UtcNow;

            string myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string myPics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

            AddCandidateDir(Path.Combine(myDocs, "Escape from Tarkov", "Screenshots"));
            AddCandidateDir(Path.Combine(userProfile, "Documents", "Escape from Tarkov", "Screenshots"));
            AddCandidateDir(Path.Combine(userProfile, "OneDrive", "Documents", "Escape from Tarkov", "Screenshots"));
            AddCandidateDir(Path.Combine(myPics, "Escape from Tarkov", "Screenshots"));
        }

        private void AddCandidateDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            foreach (string existing in _candidateDirs)
            {
                if (string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase)) return;
            }
            _candidateDirs.Add(dir);
        }

        public void Start()
        {
            AttachAvailableWatchers(false);
            // Poll every 1.5s so even if Tarkov creates the Screenshots folder for the very first time mid-raid,
            // we attach immediately AND catch the brand-new screenshot that created it!
            _dirCheckTimer = new Timer(delegate { AttachAvailableWatchers(true); }, null, 1500, 1500);
        }

        private void AttachAvailableWatchers(bool scanRecentOnNewDir)
        {
            if (_disposed) return;
            lock (_watchers)
            {
                foreach (string dir in _candidateDirs)
                {
                    if (_attachedDirs.Contains(dir)) continue;
                    if (!Directory.Exists(dir)) continue;

                    try
                    {
                        FileSystemWatcher fsw = new FileSystemWatcher(dir, "*.png");
                        fsw.NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite;
                        fsw.Created += OnFileEvent;
                        fsw.Renamed += OnFileEvent;
                        fsw.EnableRaisingEvents = true;
                        _watchers.Add(fsw);
                        _attachedDirs.Add(dir);

                        if (scanRecentOnNewDir)
                        {
                            ScanRecentPngs(dir);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void ScanRecentPngs(string dir)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "*.png");
                DateTime cutoff = DateTime.UtcNow.AddSeconds(-15);
                if (cutoff < _startedUtc) cutoff = _startedUtc;

                foreach (string f in files)
                {
                    DateTime wt = File.GetLastWriteTimeUtc(f);
                    if (wt >= cutoff)
                    {
                        ProcessFile(f);
                    }
                }
            }
            catch { }
        }

        private void OnFileEvent(object sender, FileSystemEventArgs e)
        {
            if (e == null || string.IsNullOrEmpty(e.FullPath)) return;
            ProcessFile(e.FullPath);
        }

        private void ProcessFile(string fullPath)
        {
            lock (_seenFiles)
            {
                if (!_seenFiles.Add(fullPath)) return;
                if (_seenFiles.Count > 500) _seenFiles.Clear();
            }

            ScreenshotLocation loc = ParseFilename(fullPath);
            if (loc == null)
            {
                if (AutoDeleteAfterRead && MenuShotRegex.IsMatch(Path.GetFileName(fullPath))) FinishSoon(fullPath, null, true);
                return;
            }

            Action<ScreenshotLocation> handler = LocationDetected;
            if (handler != null)
            {
                handler(loc);
            }

            FinishSoon(fullPath, ReadPicture, AutoDeleteAfterRead);
        }

        private void FinishSoon(string path, Action<string> read, bool delete)
        {
            if (read == null && !delete) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    Thread.Sleep(600); // Tarkov may still be writing the file
                    if (read != null)
                    {
                        try { read(path); }
                        catch { if (attempt < 2) continue; }
                        read = null;
                    }
                    if (!delete) return;
                    try
                    {
                        File.Delete(path);
                        // Tarkov can reuse the name within the same minute
                        lock (_seenFiles) _seenFiles.Remove(path);
                        return;
                    }
                    catch { }
                }
            });
        }

        public static ScreenshotLocation ParseFilename(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return null;
            string name = Path.GetFileName(filePath);
            Match m = CoordsRegex.Match(name);
            if (!m.Success) return null;

            double x, y, z, qx, qy, qz, qw;
            if (!TryParseInv(m.Groups[1].Value, out x)) return null;
            if (!TryParseInv(m.Groups[2].Value, out y)) return null;
            if (!TryParseInv(m.Groups[3].Value, out z)) return null;
            if (!TryParseInv(m.Groups[4].Value, out qx)) return null;
            if (!TryParseInv(m.Groups[5].Value, out qy)) return null;
            if (!TryParseInv(m.Groups[6].Value, out qz)) return null;
            if (!TryParseInv(m.Groups[7].Value, out qw)) return null;

            double yawRad = Math.Atan2(2.0 * (qy * qw + qx * qz), 1.0 - 2.0 * (qx * qx + qy * qy));
            double yawDeg = yawRad * 180.0 / Math.PI;
            if (yawDeg < 0) yawDeg += 360.0;

            return new ScreenshotLocation
            {
                FilePath = filePath,
                X = x,
                Y = y,
                Z = z,
                WorldYawDeg = yawDeg,
                TimestampLocal = DateTime.Now
            };
        }

        private static bool TryParseInv(string s, out double val)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        public void Dispose()
        {
            _disposed = true;
            if (_dirCheckTimer != null)
            {
                _dirCheckTimer.Dispose();
                _dirCheckTimer = null;
            }
            lock (_watchers)
            {
                foreach (FileSystemWatcher fsw in _watchers)
                {
                    try
                    {
                        fsw.EnableRaisingEvents = false;
                        fsw.Dispose();
                    }
                    catch { }
                }
                _watchers.Clear();
            }
        }
    }
}
