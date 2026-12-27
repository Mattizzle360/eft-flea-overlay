using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace TarkovOverlay
{
    // 100% external, read-only passive watcher for Escape from Tarkov's native plain-text Logs folder.
    // Never attaches to Tarkov, never opens its process, never reads memory, and never modifies game files.
    // Detects the exact map ID the instant you queue/load into a raid so moving mid-raid never jumps to another map.
    public sealed class TarkovLogWatcher : IDisposable
    {
        private static readonly Dictionary<string, string> InternalIdToNormalizedMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "bigmap", "customs" },
            { "woods", "woods" },
            { "shoreline", "shoreline" },
            { "interchange", "interchange" },
            { "rezervbase", "reserve" },
            { "rezerv_base", "reserve" },
            { "tarkovstreets", "streets-of-tarkov" },
            { "lighthouse", "lighthouse" },
            { "factory4_day", "factory" },
            { "factory4_night", "factory" },
            { "sandbox", "ground-zero" },
            { "sandbox_high", "ground-zero" },
            { "laboratory", "the-lab" }
        };

        // Matches Tarkov application log lines when a raid map is selected/loaded:
        // e.g. "Location: bigmap", "\"Location\":\"Woods\"", "scenePresetName:bigmap", "location: RezervBase"
        private static readonly Regex LocationRegex = new Regex(
            @"(?:Location|location|scenePresetName|sceneName|mapName)\s*[""':=\s]+\s*(bigmap|woods|shoreline|interchange|rezervbase|rezerv_base|tarkovstreets|lighthouse|factory4_day|factory4_night|sandbox_high|sandbox|laboratory)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // After a raid Tarkov reloads your profile; the other markers cover older versions and cancelled matching
        private static readonly Regex RaidEndRegex = new Regex(
            @"(?:PrepareSelectedProfileLocally|CompleteSelectedProfile|GameEnded|ExitStatus|Matching aborted|LeaveGame|DisconnectByClient)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly List<string> _candidateLogRoots = new List<string>();
        private Timer _pollTimer;
        private string _activeLogFile;
        private long _lastReadOffset;
        private string _lastDetectedMap;
        private DateTime _lastMapEventUtc = DateTime.MinValue;
        private bool _disposed;

        public event Action<string> RaidMapDetected;
        public event Action RaidStarting; // The countdown before a raid has begun
        public event Action RaidEnded;

        public TarkovLogWatcher()
        {
            DiscoverLogRoots();
        }

        private void DiscoverLogRoots()
        {
            // 1. Check standard Windows Uninstall registry for EFT InstallLocation (passive registry read)
            TryAddRegistryInstallLogs(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\EscapeFromTarkov");
            TryAddRegistryInstallLogs(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\EscapeFromTarkov");
            TryAddRegistryInstallLogs(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\EscapeFromTarkov");

            // 2. Check common default install folders across drives
            string[] drives = new string[] { "C:", "D:", "E:", "F:", "G:" };
            string[] relPaths = new string[]
            {
                @"Battlestate Games\EFT\Logs",
                @"Battlestate Games\EFT (live)\Logs",
                @"Battlestate Games\Escape from Tarkov\Logs",
                @"Games\EFT\Logs",
                @"Games\Escape from Tarkov\Logs",
                @"Program Files (x86)\Steam\steamapps\common\Escape from Tarkov\Logs",
                @"SteamLibrary\steamapps\common\Escape from Tarkov\Logs"
            };
            foreach (string d in drives)
            {
                foreach (string rel in relPaths)
                {
                    AddCandidateRoot(Path.Combine(d + @"\", rel));
                }
            }
        }

        private void TryAddRegistryInstallLogs(RegistryKey root, string subKeyPath)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKeyPath, false))
                {
                    if (key == null) return;
                    object val = key.GetValue("InstallLocation");
                    if (val != null)
                    {
                        string loc = val.ToString().Trim().Trim('"');
                        if (!string.IsNullOrEmpty(loc))
                        {
                            AddCandidateRoot(Path.Combine(loc, "Logs"));
                        }
                    }
                }
            }
            catch { }
        }

        private void AddCandidateRoot(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            foreach (string existing in _candidateLogRoots)
            {
                if (string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)) return;
            }
            _candidateLogRoots.Add(path);
        }

        public void Start()
        {
            PollLogs(true);
            _pollTimer = new Timer(delegate { PollLogs(false); }, null, 2000, 2000);
        }

        private void PollLogs(bool isInitialScan)
        {
            if (_disposed) return;
            try
            {
                string newestLog = FindNewestApplicationLog();
                if (string.IsNullOrEmpty(newestLog)) return;

                if (!string.Equals(newestLog, _activeLogFile, StringComparison.OrdinalIgnoreCase))
                {
                    _activeLogFile = newestLog;
                    FileInfo fi = new FileInfo(newestLog);
                    // On initial attach, scan the tail (up to 64 KB) ONLY if the log was written recently (active session)
                    if (isInitialScan && (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalMinutes <= 45.0)
                    {
                        _lastReadOffset = Math.Max(0, fi.Length - 65536);
                    }
                    else if (isInitialScan)
                    {
                        _lastReadOffset = fi.Length;
                        return;
                    }
                    else
                    {
                        // Brand-new log folder created while overlay is already running -> read from start!
                        _lastReadOffset = 0;
                    }
                }

                string chunk = ReadAppendedText(_activeLogFile, ref _lastReadOffset);
                if (string.IsNullOrEmpty(chunk)) return;

                ParseLogChunk(chunk, isInitialScan);
            }
            catch
            {
            }
        }

        private string FindNewestApplicationLog()
        {
            string bestFile = null;
            DateTime bestTime = DateTime.MinValue;

            foreach (string root in _candidateLogRoots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    string[] subDirs = Directory.GetDirectories(root, "log_*");
                    // Pick the most recent 2 log_* directories
                    string newestDir = null;
                    DateTime newestDirTime = DateTime.MinValue;
                    foreach (string sd in subDirs)
                    {
                        DateTime t = Directory.GetLastWriteTimeUtc(sd);
                        if (t > newestDirTime)
                        {
                            newestDirTime = t;
                            newestDir = sd;
                        }
                    }

                    if (!string.IsNullOrEmpty(newestDir))
                    {
                        string[] appLogs = Directory.GetFiles(newestDir, "*application*.log");
                        foreach (string f in appLogs)
                        {
                            DateTime ft = File.GetLastWriteTimeUtc(f);
                            if (ft > bestTime)
                            {
                                bestTime = ft;
                                bestFile = f;
                            }
                        }
                    }
                }
                catch { }
            }

            return bestFile;
        }

        private static string ReadAppendedText(string path, ref long offset)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length < offset) offset = 0;
                if (fs.Length == offset) return null;

                long toRead = Math.Min(fs.Length - offset, 131072);
                fs.Seek(offset, SeekOrigin.Begin);
                byte[] buf = new byte[toRead];
                int read = fs.Read(buf, 0, buf.Length);
                // Stop at the last complete line; the rest is read next time, once Tarkov has finished writing it
                int end = Array.LastIndexOf(buf, (byte)'\n', Math.Max(0, read - 1)) + 1;
                if (end == 0 && read == 131072) end = read;
                offset += end;
                return end > 0 ? Encoding.UTF8.GetString(buf, 0, end) : null;
            }
        }

        private void ParseLogChunk(string chunk, bool isInitialScan)
        {
            string[] lines = chunk.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string detectedMapInChunk = null;
            bool endedAfterMap = false;
            bool starting = false;

            foreach (string line in lines)
            {
                Match m = LocationRegex.Match(line);
                if (m.Success)
                {
                    string rawId = m.Groups[1].Value;
                    string norm;
                    if (InternalIdToNormalizedMap.TryGetValue(rawId, out norm))
                    {
                        detectedMapInChunk = norm;
                        endedAfterMap = false;
                    }
                }
                else if (RaidEndRegex.IsMatch(line))
                {
                    endedAfterMap = true;
                    starting = false;
                }
                else if (line.Contains("|GameStarting:"))
                {
                    starting = true;
                }
            }

            if (!string.IsNullOrEmpty(detectedMapInChunk) && !endedAfterMap)
            {
                bool isNewOrRepeat = !string.Equals(detectedMapInChunk, _lastDetectedMap, StringComparison.OrdinalIgnoreCase)
                                     || (DateTime.UtcNow - _lastMapEventUtc).TotalSeconds > 20.0;
                if (isNewOrRepeat)
                {
                    _lastDetectedMap = detectedMapInChunk;
                    _lastMapEventUtc = DateTime.UtcNow;
                    Action<string> handler = RaidMapDetected;
                    if (handler != null) handler(detectedMapInChunk);
                }
            }
            else if (endedAfterMap && !string.IsNullOrEmpty(_lastDetectedMap))
            {
                _lastDetectedMap = null;
                Action endHandler = RaidEnded;
                if (endHandler != null) endHandler();
            }

            // Lines from before the overlay was opened are too old: the extract list is gone by then
            if (starting && !isInitialScan)
            {
                Action startHandler = RaidStarting;
                if (startHandler != null) startHandler();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_pollTimer != null)
            {
                _pollTimer.Dispose();
                _pollTimer = null;
            }
        }
    }
}
