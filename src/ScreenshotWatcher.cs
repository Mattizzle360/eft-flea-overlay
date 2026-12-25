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

    // 100% external watcher for Escape from Tarkov's native PrintScreen Screenshots folder.
    // Tarkov itself writes (X, Y, Z) and camera quaternion into the PNG filename when you press PrintScreen.
    public sealed class ScreenshotWatcher : IDisposable
    {
        // Matches Tarkov filename: 2026-12-24[17-01]_124.5, 2.3, -84.2_0.0, 0.71, 0.0, 0.70_12.50 (0).png
        private static readonly Regex CoordsRegex = new Regex(
            @"_(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?)_(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?),\s*(-?\d+(?:\.\d+)?)_",
            RegexOptions.Compiled);

        private readonly List<string> _candidateDirs = new List<string>();
        private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        private readonly HashSet<string> _attachedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Timer _dirCheckTimer;
        private bool _disposed;

        public bool AutoDeleteAfterRead { get; set; }
        public event Action<ScreenshotLocation> LocationDetected;

        public ScreenshotWatcher()
        {
            string myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string userDocs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");

            AddCandidateDir(Path.Combine(myDocs, "Escape from Tarkov", "Screenshots"));
            AddCandidateDir(Path.Combine(userDocs, "Escape from Tarkov", "Screenshots"));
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
            AttachAvailableWatchers();
            // Periodically check in case the Screenshots folder is created later on first PrintScreen
            _dirCheckTimer = new Timer(delegate { AttachAvailableWatchers(); }, null, 4000, 4000);
        }

        private void AttachAvailableWatchers()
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
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void OnFileEvent(object sender, FileSystemEventArgs e)
        {
            if (e == null || string.IsNullOrEmpty(e.FullPath)) return;

            lock (_seenFiles)
            {
                if (!_seenFiles.Add(e.FullPath)) return;
                if (_seenFiles.Count > 500) _seenFiles.Clear();
            }

            ScreenshotLocation loc = ParseFilename(e.FullPath);
            if (loc == null) return;

            Action<ScreenshotLocation> handler = LocationDetected;
            if (handler != null)
            {
                handler(loc);
            }

            if (AutoDeleteAfterRead)
            {
                string pathToDelete = e.FullPath;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    // Brief delay so Tarkov finishes writing and releasing the PNG file handle
                    Thread.Sleep(600);
                    try { if (File.Exists(pathToDelete)) File.Delete(pathToDelete); } catch { }
                });
            }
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

            // Unity quaternion -> horizontal yaw around Y axis (degrees clockwise from +Z)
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
