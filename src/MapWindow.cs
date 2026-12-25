using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TarkovOverlay
{
    public class MapWindow : Window
    {
        private static readonly SolidColorBrush BgCapsuleBrush = BrushFromHex("#F607090C");
        private static readonly SolidColorBrush BgSurfaceBrush = BrushFromHex("#FF12151B");
        private static readonly SolidColorBrush BgPillBrush = BrushFromHex("#1AFFFFFF");
        private static readonly SolidColorBrush BgPillActiveBrush = BrushFromHex("#33FFD60A");
        private static readonly SolidColorBrush BorderGlassBrush = BrushFromHex("#2EFFFFFF");
        private static readonly SolidColorBrush BorderYellowBrush = BrushFromHex("#CCFFD60A");
        private static readonly SolidColorBrush AppleYellowBrush = BrushFromHex("#FFFFD60A");
        private static readonly SolidColorBrush AppleGreenBrush = BrushFromHex("#FF30D158");
        private static readonly SolidColorBrush AppleCyanBrush = BrushFromHex("#FF64D2FF");
        private static readonly SolidColorBrush AppleOrangeBrush = BrushFromHex("#FFFF9F0A");
        private static readonly SolidColorBrush AppleRedBrush = BrushFromHex("#FFFF453A");
        private static readonly SolidColorBrush TextPrimaryBrush = BrushFromHex("#FFF5F5F7");
        private static readonly SolidColorBrush TextSecondaryBrush = BrushFromHex("#FF98989D");
        private static readonly SolidColorBrush TextMutedBrush = BrushFromHex("#FF636366");

        private readonly OverlayState _state;
        private List<TarkovMapData> _maps = new List<TarkovMapData>();
        private TarkovMapData _activeMap;
        private ScreenshotLocation _lastLocation;
        private MapExtractPoint _selectedExtract;
        private string _extractFilter = "pmc"; // "pmc", "scav", "all"

        private WrapPanel _mapPillPanel;
        private TextBlock _spawnStatusTitle;
        private TextBlock _spawnStatusSub;
        private TextBlock _enemyWarningText;
        private Canvas _mapCanvas;
        private StackPanel _extractListPanel;
        private Button _autoDeleteBtn;
        private Dictionary<string, Button> _filterButtons = new Dictionary<string, Button>();

        public event Action<bool> AutoDeleteChanged;

        public MapWindow(OverlayState state)
        {
            _state = state;

            Title = "EFT Spawn & Extract Map";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = new FontFamily("Segoe UI");

            ApplyDarkScrollBarStyle();
            BuildUi();
            PositionOnSecondMonitor();

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // Hide instead of permanently destroying so next PrintScreen re-opens smoothly
                e.Cancel = true;
                Hide();
            };

            SizeChanged += delegate { RedrawMapCanvas(); };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            Color color = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        public void SetMaps(List<TarkovMapData> maps)
        {
            _maps = maps ?? new List<TarkovMapData>();
            if (_maps.Count == 0) return;

            TarkovMapData chosen = null;
            if (!string.IsNullOrEmpty(_state.SelectedMapName))
            {
                foreach (TarkovMapData m in _maps)
                {
                    if (string.Equals(m.Name, _state.SelectedMapName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.NormalizedName, _state.SelectedMapName, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = m;
                        break;
                    }
                }
            }
            _activeMap = chosen ?? _maps[0];
            RebuildMapPills();
            RefreshMapAndExtracts();
        }

        public void PositionOnSecondMonitor()
        {
            Forms.Screen target = null;
            foreach (Forms.Screen sc in Forms.Screen.AllScreens)
            {
                if (!sc.Primary)
                {
                    target = sc;
                    break;
                }
            }
            if (target == null) target = Forms.Screen.PrimaryScreen;

            Drawing.Rectangle wa = target.WorkingArea;
            double scaleX = 1.0, scaleY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                Matrix m = src.CompositionTarget.TransformFromDevice;
                scaleX = m.M11;
                scaleY = m.M22;
            }

            double waLeft = wa.Left * scaleX;
            double waTop = wa.Top * scaleY;
            double waW = wa.Width * scaleX;
            double waH = wa.Height * scaleY;

            // Fit generously on vertical or landscape 2nd monitor
            double w = Math.Min(920, Math.Max(640, waW - 48));
            double h = Math.Min(1180, Math.Max(740, waH - 64));
            Width = Math.Min(w, waW - 24);
            Height = Math.Min(h, waH - 24);
            Left = waLeft + (waW - Width) * 0.5;
            Top = waTop + Math.Min(36, Math.Max(12, (waH - Height) * 0.15));
        }

        public void ShowWithoutStealingFocus()
        {
            PositionOnSecondMonitor();
            ShowActivated = false;
            if (!IsVisible)
            {
                Show();
            }
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
            RedrawMapCanvas();
        }

        public void ToggleVisible()
        {
            if (IsVisible) Hide();
            else ShowWithoutStealingFocus();
        }

        // Called automatically whenever Tarkov writes a new PrintScreen file!
        public void ApplyScreenshotLocation(ScreenshotLocation loc, bool showWindowOnSecondMonitor)
        {
            if (loc == null) return;
            _lastLocation = loc;
            _selectedExtract = null;

            // Auto-detect map if the screenshot coordinates are right next to a known PMC spawn
            if (_maps != null && _maps.Count > 0)
            {
                MapSpawnPoint nearestSp;
                double nearestDist;
                TarkovMapData detected = MapDataService.TryAutoDetectMap(_maps, loc.X, loc.Y, loc.Z, out nearestSp, out nearestDist);
                if (detected != null)
                {
                    _activeMap = detected;
                    _state.SelectedMapName = detected.Name;
                    StateStore.Save(_state);
                    RebuildMapPills();
                }
            }

            if (showWindowOnSecondMonitor)
            {
                ShowWithoutStealingFocus();
            }
            RefreshMapAndExtracts();
        }

        public void TriggerDemoSpawnPin()
        {
            if (_activeMap == null || _activeMap.PmcSpawns.Count == 0) return;
            MapSpawnPoint sp = _activeMap.PmcSpawns[Math.Min(3, _activeMap.PmcSpawns.Count - 1)];
            ScreenshotLocation demo = new ScreenshotLocation
            {
                X = sp.X + 1.5,
                Y = sp.Y,
                Z = sp.Z - 2.0,
                WorldYawDeg = 55.0,
                TimestampLocal = DateTime.Now
            };
            _lastLocation = demo;
            _selectedExtract = null;
            RefreshMapAndExtracts();
        }

        // ==================== UI CONSTRUCTION ====================

        private void BuildUi()
        {
            Border outer = new Border
            {
                Background = BgCapsuleBrush,
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(16, 14, 16, 14)
            };

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Map Pills
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Status Banner
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star) }); // Map Canvas
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Extract Filter Bar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.95, GridUnitType.Star) }); // Extract List

            // 1. Header Bar (draggable)
            DockPanel header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };

            StackPanel rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightControls, Dock.Right);

            _autoDeleteBtn = CreatePillButton(_state.AutoDeleteScreenshots ? "Auto-Del: ON" : "Auto-Del: OFF", 10);
            _autoDeleteBtn.Foreground = _state.AutoDeleteScreenshots ? AppleYellowBrush : TextSecondaryBrush;
            _autoDeleteBtn.ToolTip = "Automatically delete temporary Tarkov PrintScreen PNGs after pinning your spawn";
            _autoDeleteBtn.Click += delegate
            {
                _state.AutoDeleteScreenshots = !_state.AutoDeleteScreenshots;
                StateStore.Save(_state);
                _autoDeleteBtn.Content = _state.AutoDeleteScreenshots ? "Auto-Del: ON" : "Auto-Del: OFF";
                _autoDeleteBtn.Foreground = _state.AutoDeleteScreenshots ? AppleYellowBrush : TextSecondaryBrush;
                Action<bool> handler = AutoDeleteChanged;
                if (handler != null) handler(_state.AutoDeleteScreenshots);
            };
            rightControls.Children.Add(_autoDeleteBtn);

            Button demoBtn = CreatePillButton("Test Pin", 10);
            demoBtn.Margin = new Thickness(6, 0, 0, 0);
            demoBtn.Foreground = AppleCyanBrush;
            demoBtn.ToolTip = "Drop a sample spawn pin on the selected map";
            demoBtn.Click += delegate { TriggerDemoSpawnPin(); };
            rightControls.Children.Add(demoBtn);

            Button hideBtn = CreatePillButton("Hide [F7]", 10);
            hideBtn.Margin = new Thickness(6, 0, 0, 0);
            hideBtn.Click += delegate { Hide(); };
            rightControls.Children.Add(hideBtn);

            header.Children.Add(rightControls);

            StackPanel titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = AppleYellowBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            titleStack.Children.Add(new TextBlock { Text = "Spawn & Extract Map", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush });
            titleStack.Children.Add(new TextBlock { Text = "  ·  Press PrintScreen in-raid", FontSize = 11.5, Foreground = TextSecondaryBrush, VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(titleStack);

            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // 2. Map Selector Pills
            _mapPillPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(_mapPillPanel, 1);
            root.Children.Add(_mapPillPanel);

            // 3. Status Banner
            Border statusCard = new Border
            {
                Background = BgSurfaceBrush,
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 10)
            };
            DockPanel statusDock = new DockPanel();
            _enemyWarningText = new TextBlock
            {
                Text = "Waiting for PrintScreen...",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = AppleOrangeBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            DockPanel.SetDock(_enemyWarningText, Dock.Right);
            statusDock.Children.Add(_enemyWarningText);

            StackPanel stLeft = new StackPanel();
            _spawnStatusTitle = new TextBlock { Text = "Press PrintScreen when you spawn in-raid", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush };
            _spawnStatusSub = new TextBlock { Text = "Automatically detects your map, spawn zone, facing direction, nearby PMC spawns, and extract bearings.", FontSize = 10.5, Foreground = TextSecondaryBrush, Margin = new Thickness(0, 2, 0, 0) };
            stLeft.Children.Add(_spawnStatusTitle);
            stLeft.Children.Add(_spawnStatusSub);
            statusDock.Children.Add(stLeft);
            statusCard.Child = statusDock;

            Grid.SetRow(statusCard, 2);
            root.Children.Add(statusCard);

            // 4. Interactive Map Canvas
            Border canvasBorder = new Border
            {
                Background = BrushFromHex("#FF0C0F14"),
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 10)
            };
            _mapCanvas = new Canvas { Background = Brushes.Transparent };
            canvasBorder.Child = _mapCanvas;
            Grid.SetRow(canvasBorder, 3);
            root.Children.Add(canvasBorder);

            // 5. Extract Filter Bar
            DockPanel filterBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            StackPanel filterPills = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(filterPills, Dock.Right);

            string[] filters = new string[] { "pmc", "scav", "all" };
            foreach (string f in filters)
            {
                string captured = f;
                Button fb = CreatePillButton(f.ToUpperInvariant(), 10);
                fb.Margin = new Thickness(5, 0, 0, 0);
                fb.Click += delegate
                {
                    _extractFilter = captured;
                    RefreshMapAndExtracts();
                };
                _filterButtons[f] = fb;
                filterPills.Children.Add(fb);
            }
            filterBar.Children.Add(filterPills);
            filterBar.Children.Add(new TextBlock
            {
                Text = "Extracts (click one to draw route line)",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetRow(filterBar, 4);
            root.Children.Add(filterBar);

            // 6. Extracts Scroll List
            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 4, 0)
            };
            _extractListPanel = new StackPanel();
            scroller.Content = _extractListPanel;
            Grid.SetRow(scroller, 5);
            root.Children.Add(scroller);

            outer.Child = root;
            Content = outer;
        }

        private void RebuildMapPills()
        {
            _mapPillPanel.Children.Clear();
            foreach (TarkovMapData m in _maps)
            {
                TarkovMapData captured = m;
                bool active = (_activeMap != null && m.NormalizedName == _activeMap.NormalizedName);
                Button pill = CreatePillButton(m.Name, 10.5);
                pill.Margin = new Thickness(0, 0, 5, 5);
                pill.Background = active ? BgPillActiveBrush : BgPillBrush;
                pill.Foreground = active ? AppleYellowBrush : TextSecondaryBrush;
                pill.BorderBrush = active ? BorderYellowBrush : BorderGlassBrush;
                pill.Click += delegate
                {
                    _activeMap = captured;
                    _selectedExtract = null;
                    _state.SelectedMapName = captured.Name;
                    StateStore.Save(_state);
                    RebuildMapPills();
                    RefreshMapAndExtracts();
                };
                _mapPillPanel.Children.Add(pill);
            }
        }

        public void RefreshMapAndExtracts()
        {
            foreach (KeyValuePair<string, Button> kv in _filterButtons)
            {
                bool active = kv.Key == _extractFilter;
                kv.Value.Background = active ? BgPillActiveBrush : BgPillBrush;
                kv.Value.Foreground = active ? AppleYellowBrush : TextSecondaryBrush;
                kv.Value.BorderBrush = active ? BorderYellowBrush : BorderGlassBrush;
            }

            UpdateStatusBanner();
            RedrawMapCanvas();
            RebuildExtractList();
        }

        private void UpdateStatusBanner()
        {
            if (_activeMap == null) return;

            if (_lastLocation == null)
            {
                _spawnStatusTitle.Text = _activeMap.Name + " — Ready for PrintScreen";
                _spawnStatusSub.Text = string.Format("{0} PMC spawns · {1} extracts loaded (North-Up)", _activeMap.PmcSpawns.Count, _activeMap.Extracts.Count);
                _enemyWarningText.Text = "Press PrintScreen in-raid";
                _enemyWarningText.Foreground = TextSecondaryBrush;
                return;
            }

            double bearing = _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg);
            string compass = BearingToCardinal(bearing);

            // Find closest spawn zone and closest OTHER enemy spawn (>15m away)
            MapSpawnPoint closestZone = null;
            double closestZoneDist = double.MaxValue;
            MapSpawnPoint nearestEnemy = null;
            double nearestEnemyDist = double.MaxValue;

            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                double d = Dist2D(_lastLocation.X, _lastLocation.Z, sp.X, sp.Z);
                if (d < closestZoneDist && !string.IsNullOrEmpty(sp.ZoneName))
                {
                    closestZoneDist = d;
                    closestZone = sp;
                }
                // >35m filters out your own squad's adjacent spawn points in the same cluster
                if (d > 35.0 && d < nearestEnemyDist)
                {
                    nearestEnemyDist = d;
                    nearestEnemy = sp;
                }
            }

            // Fallback landmark from nearest extract when spawn zoneName is unnamed/UUID
            string zoneLabel;
            if (closestZone != null && closestZoneDist < 90.0 && !string.IsNullOrEmpty(closestZone.ZoneName))
            {
                zoneLabel = "Near " + closestZone.ZoneName;
            }
            else
            {
                MapExtractPoint nearestEx = null;
                double nearestExDist = double.MaxValue;
                foreach (MapExtractPoint ex in _activeMap.Extracts)
                {
                    double d = Dist2D(_lastLocation.X, _lastLocation.Z, ex.X, ex.Z);
                    if (d < nearestExDist) { nearestExDist = d; nearestEx = ex; }
                }
                zoneLabel = nearestEx != null
                    ? string.Format("{0:0}m from {1}", nearestExDist, nearestEx.Name)
                    : "Pinned Spawn";
            }

            _spawnStatusTitle.Text = string.Format("{0}  ·  {1}", _activeMap.Name, zoneLabel);
            _spawnStatusSub.Text = string.Format(
                "Facing {0} ({1:0}°)  ·  Coords ({2:0}, {3:0})  ·  Pinned {4}",
                compass, bearing, _lastLocation.X, _lastLocation.Z, _lastLocation.TimestampLocal.ToString("HH:mm:ss"));

            if (nearestEnemy != null && nearestEnemyDist < 220.0)
            {
                double enemyBrg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, nearestEnemy.X, nearestEnemy.Z);
                _enemyWarningText.Text = string.Format("Nearest PMC spawn: {0:0}m {1}", nearestEnemyDist, BearingToCardinal(enemyBrg));
                _enemyWarningText.Foreground = nearestEnemyDist < 100 ? AppleRedBrush : AppleOrangeBrush;
            }
            else
            {
                _enemyWarningText.Text = "North-Up Compass";
                _enemyWarningText.Foreground = AppleGreenBrush;
            }
        }

        private void RedrawMapCanvas()
        {
            if (_mapCanvas == null || _activeMap == null) return;
            _mapCanvas.Children.Clear();

            double cw = _mapCanvas.ActualWidth;
            double ch = _mapCanvas.ActualHeight;
            if (cw < 80 || ch < 80) return;

            // Compute North-Up bounding box across all spawns, extracts, and current pin
            double minE = double.MaxValue, maxE = double.MinValue;
            double minN = double.MaxValue, maxN = double.MinValue;

            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                double ex, ny;
                _activeMap.WorldToNorthUp(sp.X, sp.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            foreach (MapExtractPoint ep in _activeMap.Extracts)
            {
                double ex, ny;
                _activeMap.WorldToNorthUp(ep.X, ep.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            if (_lastLocation != null)
            {
                double ex, ny;
                _activeMap.WorldToNorthUp(_lastLocation.X, _lastLocation.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }

            if (minE >= maxE || minN >= maxN) return;

            double pad = 42.0;
            double spanE = Math.Max(40.0, maxE - minE);
            double spanN = Math.Max(40.0, maxN - minN);
            double scale = Math.Min((cw - pad * 2) / spanE, (ch - pad * 2) / spanN);
            double offsetX = (cw - spanE * scale) * 0.5;
            double offsetY = (ch - spanN * scale) * 0.5;

            Func<double, double, Point> toCanvas = delegate(double worldX, double worldZ)
            {
                double ex, ny;
                _activeMap.WorldToNorthUp(worldX, worldZ, out ex, out ny);
                double px = offsetX + (ex - minE) * scale;
                double py = offsetY + (maxN - ny) * scale; // North (+ny) is UP (smaller Y)
                return new Point(px, py);
            };

            // Subtle radar grid
            SolidColorBrush gridBrush = BrushFromHex("#14FFFFFF");
            for (double gx = 40; gx < cw; gx += 48)
            {
                _mapCanvas.Children.Add(new Line { X1 = gx, Y1 = 0, X2 = gx, Y2 = ch, Stroke = gridBrush, StrokeThickness = 1 });
            }
            for (double gy = 40; gy < ch; gy += 48)
            {
                _mapCanvas.Children.Add(new Line { X1 = 0, Y1 = gy, X2 = cw, Y2 = gy, Stroke = gridBrush, StrokeThickness = 1 });
            }

            // Cardinal compass letters (N / S / E / W)
            AddCompassLetter("N", cw * 0.5 - 6, 6, AppleYellowBrush);
            AddCompassLetter("S", cw * 0.5 - 5, ch - 20, TextMutedBrush);
            AddCompassLetter("W", 8, ch * 0.5 - 8, TextMutedBrush);
            AddCompassLetter("E", cw - 18, ch * 0.5 - 8, TextMutedBrush);

            // 1. Plot PMC Spawns (highlight nearby enemy spawns 35m-180m in Apple Orange)
            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                Point p = toCanvas(sp.X, sp.Z);
                double spDist = _lastLocation != null ? Dist2D(_lastLocation.X, _lastLocation.Z, sp.X, sp.Z) : 9999.0;
                bool nearDanger = (_lastLocation != null && spDist > 35.0 && spDist <= 180.0);
                Ellipse dot = new Ellipse
                {
                    Width = nearDanger ? 7 : 4.5,
                    Height = nearDanger ? 7 : 4.5,
                    Fill = nearDanger ? AppleOrangeBrush : BrushFromHex("#4598989D"),
                    ToolTip = string.IsNullOrEmpty(sp.ZoneName) ? "PMC Spawn" : ("PMC Spawn: " + sp.ZoneName)
                };
                Canvas.SetLeft(dot, p.X - dot.Width * 0.5);
                Canvas.SetTop(dot, p.Y - dot.Height * 0.5);
                _mapCanvas.Children.Add(dot);
            }

            // Subtle compass legend in top-left of canvas
            TextBlock legend = new TextBlock
            {
                Text = "In-Game Compass ↑N  ·  ● PMC Extract  ● Scav  ● Nearby PMC Spawn",
                FontSize = 8.5,
                Foreground = TextMutedBrush,
                Background = BrushFromHex("#9907090C"),
                Padding = new Thickness(5, 2, 5, 2)
            };
            Canvas.SetLeft(legend, 8);
            Canvas.SetTop(legend, 6);
            _mapCanvas.Children.Add(legend);

            // 2. Plot Extracts (deduplicate close same-name labels)
            List<MapExtractPoint> visibleExtracts = GetFilteredExtracts();
            HashSet<string> labeledNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (MapExtractPoint ex in visibleExtracts)
            {
                MapExtractPoint capturedEx = ex;
                Point p = toCanvas(ex.X, ex.Z);
                bool isSel = (_selectedExtract != null && _selectedExtract == ex);
                SolidColorBrush color = ex.Faction == "pmc" ? AppleGreenBrush : (ex.Faction == "scav" ? AppleCyanBrush : AppleYellowBrush);

                Ellipse dot = new Ellipse
                {
                    Width = isSel ? 12 : 8.5,
                    Height = isSel ? 12 : 8.5,
                    Fill = color,
                    Stroke = isSel ? Brushes.White : Brushes.Black,
                    StrokeThickness = isSel ? 1.5 : 1.0,
                    Cursor = Cursors.Hand,
                    ToolTip = ex.Name + " (" + ex.Faction.ToUpperInvariant() + ")"
                };
                dot.MouseLeftButtonUp += delegate
                {
                    _selectedExtract = capturedEx;
                    RefreshMapAndExtracts();
                };
                Canvas.SetLeft(dot, p.X - dot.Width * 0.5);
                Canvas.SetTop(dot, p.Y - dot.Height * 0.5);
                _mapCanvas.Children.Add(dot);

                if (labeledNames.Add(ex.Name) || isSel)
                {
                    TextBlock lbl = new TextBlock
                    {
                        Text = ex.Name,
                        FontSize = isSel ? 10 : 8.5,
                        FontWeight = isSel ? FontWeights.Bold : FontWeights.SemiBold,
                        Foreground = isSel ? Brushes.White : color,
                        Background = BrushFromHex("#B007090C"),
                        Padding = new Thickness(3, 1, 3, 1),
                        IsHitTestVisible = false
                    };
                    double lx = Math.Max(22, Math.Min(cw - 110, p.X + 7));
                    double ly = Math.Max(20, Math.Min(ch - 24, p.Y - 8));
                    Canvas.SetLeft(lbl, lx);
                    Canvas.SetTop(lbl, ly);
                    _mapCanvas.Children.Add(lbl);
                }
            }

            // 3. Plot Route Line to Selected Extract
            if (_lastLocation != null && _selectedExtract != null)
            {
                Point pYou = toCanvas(_lastLocation.X, _lastLocation.Z);
                Point pDst = toCanvas(_selectedExtract.X, _selectedExtract.Z);
                Line route = new Line
                {
                    X1 = pYou.X,
                    Y1 = pYou.Y,
                    X2 = pDst.X,
                    Y2 = pDst.Y,
                    Stroke = AppleYellowBrush,
                    StrokeThickness = 2.0,
                    StrokeDashArray = new DoubleCollection { 4, 3 }
                };
                _mapCanvas.Children.Add(route);
            }

            // 4. Plot Glowing "YOU" Pin + Facing Direction Cone!
            if (_lastLocation != null)
            {
                Point pYou = toCanvas(_lastLocation.X, _lastLocation.Z);
                double bearingDeg = _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg);
                double radCenter = (bearingDeg - 90.0) * Math.PI / 180.0; // Canvas 0° = right, -90° = North (Up)
                double coneLen = 42.0;
                double spread = 24.0 * Math.PI / 180.0;

                Polygon cone = new Polygon
                {
                    Fill = BrushFromHex("#44FFD60A"),
                    Stroke = BrushFromHex("#90FFD60A"),
                    StrokeThickness = 1
                };
                cone.Points.Add(pYou);
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter - spread) * coneLen, pYou.Y + Math.Sin(radCenter - spread) * coneLen));
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter + spread) * coneLen, pYou.Y + Math.Sin(radCenter + spread) * coneLen));
                _mapCanvas.Children.Add(cone);

                // Outer halo
                Ellipse halo = new Ellipse
                {
                    Width = 22,
                    Height = 22,
                    Fill = BrushFromHex("#30FFD60A"),
                    Stroke = AppleYellowBrush,
                    StrokeThickness = 1.2
                };
                Canvas.SetLeft(halo, pYou.X - 11);
                Canvas.SetTop(halo, pYou.Y - 11);
                _mapCanvas.Children.Add(halo);

                // Center solid dot
                Ellipse centerDot = new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = AppleYellowBrush,
                    Stroke = Brushes.Black,
                    StrokeThickness = 1.5
                };
                Canvas.SetLeft(centerDot, pYou.X - 5);
                Canvas.SetTop(centerDot, pYou.Y - 5);
                _mapCanvas.Children.Add(centerDot);

                Border youBadge = new Border
                {
                    Background = AppleYellowBrush,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 1, 5, 1),
                    Child = new TextBlock { Text = "YOU", FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = Brushes.Black }
                };
                Canvas.SetLeft(youBadge, pYou.X - 14);
                Canvas.SetTop(youBadge, pYou.Y + 11);
                _mapCanvas.Children.Add(youBadge);
            }
        }

        private void AddCompassLetter(string text, double x, double y, SolidColorBrush color)
        {
            TextBlock tb = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = color };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            _mapCanvas.Children.Add(tb);
        }

        private List<MapExtractPoint> GetFilteredExtracts()
        {
            List<MapExtractPoint> list = new List<MapExtractPoint>();
            if (_activeMap == null) return list;

            foreach (MapExtractPoint ex in _activeMap.Extracts)
            {
                if (_extractFilter == "pmc" && ex.Faction != "pmc" && ex.Faction != "shared") continue;
                if (_extractFilter == "scav" && ex.Faction != "scav" && ex.Faction != "shared") continue;
                list.Add(ex);
            }

            if (_lastLocation != null)
            {
                list.Sort(delegate(MapExtractPoint a, MapExtractPoint b)
                {
                    double da = Dist2D(_lastLocation.X, _lastLocation.Z, a.X, a.Z);
                    double db = Dist2D(_lastLocation.X, _lastLocation.Z, b.X, b.Z);
                    return da.CompareTo(db);
                });
            }
            return list;
        }

        private void RebuildExtractList()
        {
            _extractListPanel.Children.Clear();
            if (_activeMap == null) return;

            List<MapExtractPoint> items = GetFilteredExtracts();
            double myBearing = _lastLocation != null ? _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg) : 0;

            foreach (MapExtractPoint ex in items)
            {
                MapExtractPoint captured = ex;
                bool isSel = (_selectedExtract == ex);
                SolidColorBrush sideBrush = ex.Faction == "pmc" ? AppleGreenBrush : (ex.Faction == "scav" ? AppleCyanBrush : AppleYellowBrush);

                Border row = new Border
                {
                    Background = isSel ? BrushFromHex("#24FFD60A") : BgSurfaceBrush,
                    BorderBrush = isSel ? BorderYellowBrush : BorderGlassBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5),
                    Cursor = Cursors.Hand
                };
                row.MouseLeftButtonUp += delegate
                {
                    _selectedExtract = captured;
                    RefreshMapAndExtracts();
                };

                DockPanel dock = new DockPanel();

                if (_lastLocation != null)
                {
                    double dist = Dist2D(_lastLocation.X, _lastLocation.Z, ex.X, ex.Z);
                    double brg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, ex.X, ex.Z);
                    string turn = RelativeTurnText(myBearing, brg);

                    StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(right, Dock.Right);
                    right.Children.Add(new TextBlock
                    {
                        Text = string.Format("{0:0}m  {1}  ·  {2}", dist, BearingToCardinal(brg), turn),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = isSel ? AppleYellowBrush : TextSecondaryBrush
                    });
                    dock.Children.Add(right);
                }

                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = sideBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                left.Children.Add(new TextBlock { Text = ex.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush });
                left.Children.Add(new TextBlock { Text = "  " + ex.Faction.ToUpperInvariant(), FontSize = 9.5, Foreground = sideBrush, VerticalAlignment = VerticalAlignment.Center });
                dock.Children.Add(left);

                row.Child = dock;
                _extractListPanel.Children.Add(row);
            }
        }

        private static double Dist2D(double x1, double z1, double x2, double z2)
        {
            double dx = x2 - x1;
            double dz = z2 - z1;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static double BearingBetween(TarkovMapData map, double x1, double z1, double x2, double z2)
        {
            double e1, n1, e2, n2;
            map.WorldToNorthUp(x1, z1, out e1, out n1);
            map.WorldToNorthUp(x2, z2, out e2, out n2);
            double deg = Math.Atan2(e2 - e1, n2 - n1) * 180.0 / Math.PI;
            if (deg < 0) deg += 360.0;
            return deg;
        }

        private static string BearingToCardinal(double deg)
        {
            string[] dirs = new string[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            int idx = (int)Math.Round(deg / 45.0) % 8;
            return dirs[idx];
        }

        private static string RelativeTurnText(double facingDeg, double targetDeg)
        {
            double diff = ((targetDeg - facingDeg + 540.0) % 360.0) - 180.0;
            double abs = Math.Abs(diff);
            if (abs <= 25.0) return "Straight Ahead";
            if (abs >= 155.0) return "Behind You";
            return diff > 0 ? string.Format("Right {0:0}°", abs) : string.Format("Left {0:0}°", abs);
        }

        private Button CreatePillButton(string text, double fontSize)
        {
            Button btn = new Button
            {
                Content = text,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Background = BgPillBrush,
                Foreground = TextPrimaryBrush,
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4),
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private void ApplyDarkScrollBarStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
                "       TargetType='{x:Type ScrollBar}'>" +
                "  <Setter Property='Width' Value='6'/>" +
                "  <Setter Property='MinWidth' Value='6'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "        <Grid Background='Transparent'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>" +
                "            <Track.Thumb><Thumb Margin='1,0,1,0'><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'><Border Background='#50FFFFFF' CornerRadius='3'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "            <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";

            Style sbStyle = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            Resources.Add(typeof(ScrollBar), sbStyle);
        }
    }
}
