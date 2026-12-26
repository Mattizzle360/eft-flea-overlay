using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TarkovOverlay
{
    public class MapWindow : Window
    {
        // Dynamic Island Design Tokens (matched 1:1 with OverlayWindow.cs)
        private static readonly SolidColorBrush BgOuterFrameBrush = BrushFromHex("#FF06080C");
        private static readonly SolidColorBrush BgIslandBrush = BrushFromHex("#F8000000");
        private static readonly SolidColorBrush BgChipBrush = BrushFromHex("#E6000000");
        private static readonly SolidColorBrush BgPopoverItemBrush = BrushFromHex("#0DFFFFFF");
        private static readonly SolidColorBrush BgPopoverHoverBrush = BrushFromHex("#1FFFFFFF");
        private static readonly SolidColorBrush BgRowHoverBrush = BrushFromHex("#0EFFFFFF");
        private static readonly SolidColorBrush BgRowSelectedYellowBrush = BrushFromHex("#1EFFD60A");
        private static readonly SolidColorBrush BgRowSelectedPurpleBrush = BrushFromHex("#1EBF5AF2");
        private static readonly SolidColorBrush BgPillLiveBrush = BrushFromHex("#2A30D158");
        private static readonly SolidColorBrush BgPillStandbyBrush = BrushFromHex("#16FFFFFF");
        private static readonly SolidColorBrush BgSearchBrush = BrushFromHex("#10FFFFFF");

        private static readonly SolidColorBrush DividerHairlineBrush = BrushFromHex("#24FFFFFF");
        private static readonly SolidColorBrush RowHairlineBrush = BrushFromHex("#18FFFFFF");
        private static readonly SolidColorBrush GrabberPillBrush = BrushFromHex("#44FFFFFF");

        private static readonly SolidColorBrush BorderStandbyBrush = BrushFromHex("#30FFFFFF");
        private static readonly SolidColorBrush BorderChipBrush = BrushFromHex("#24FFFFFF");
        private static readonly SolidColorBrush BorderYellowBrush = BrushFromHex("#CCFFD60A");
        private static readonly SolidColorBrush BorderGreenLiveBrush = BrushFromHex("#AA30D158");
        private static readonly SolidColorBrush BorderGreenNotchBrush = BrushFromHex("#CC30D158");
        private static readonly SolidColorBrush BorderGreenFlashBrush = BrushFromHex("#FF30D158");
        private static readonly SolidColorBrush BorderPurpleBrush = BrushFromHex("#CCBF5AF2");

        private static readonly SolidColorBrush AppleYellowBrush = BrushFromHex("#FFFFD60A");
        private static readonly SolidColorBrush AppleYellowSoftBrush = BrushFromHex("#FFC9B458");
        private static readonly SolidColorBrush AppleGreenBrush = BrushFromHex("#FF30D158");
        private static readonly SolidColorBrush AppleCyanBrush = BrushFromHex("#FF64D2FF");
        private static readonly SolidColorBrush AppleOrangeBrush = BrushFromHex("#FFFF9F0A");
        private static readonly SolidColorBrush AppleRedBrush = BrushFromHex("#FFFF453A");
        private static readonly SolidColorBrush ApplePurpleBrush = BrushFromHex("#FFBF5AF2");
        private static readonly SolidColorBrush AppleBlueBrush = BrushFromHex("#FF5AC8FA");

        private static readonly SolidColorBrush TextPrimaryBrush = BrushFromHex("#FFFFFFFF");
        private static readonly SolidColorBrush TextSecondaryBrush = BrushFromHex("#FFAEAEB2");
        private static readonly SolidColorBrush TextMutedBrush = BrushFromHex("#FF8E8E93");
        private static readonly SolidColorBrush TextOffBrush = BrushFromHex("#FF636366");

        private const double ShellShadowMargin = 16.0;
        private const double CanvasTopSafePad = 66.0;
        private const double CanvasBottomSafePad = 92.0;
        private const double CanvasSideSafePad = 10.0;

        private readonly OverlayState _state;
        private List<TarkovMapData> _maps = new List<TarkovMapData>();
        private TarkovMapData _activeMap;
        private string _liveRaidMapNormalizedName;
        private string _detectReason = "";
        private bool _mapLocked;
        private DateTime? _lastPinUtc;
        private ScreenshotLocation _lastLocation;
        private List<ScreenshotLocation> _raidTrail = new List<ScreenshotLocation>();

        private MapExtractPoint _selectedExtract;
        private MapKey _selectedKey;
        private string _keyFilter = "all"; // "all" or "quest"
        private string _keySearchQuery = "";
        private bool _showKeysLayer;
        private Button _layerKeysBtn;
        private StackPanel _keyFilterPanel;
        private Dictionary<string, Button> _keyFilterButtons = new Dictionary<string, Button>();
        private Button _tabKeysBtn;
        private TextBlock _tabKeysText;
        private Border _tabKeysUnderline;
        private MapTaskSpot _selectedTask;

        private string _activeBottomTab = "extracts"; // "extracts", "tasks" or "keys"
        private string _extractFilter = "pmc";        // "raid", "pmc", "scav", "all"
        private ExtractListMatch _raidExtracts;       // Read from the in-game list; null until then
        private TarkovMapData _raidExtractsMap;
        private string _taskFilter = "all";           // "all", "quest_item", "pinned"
        private string _taskSearchQuery = "";

        private bool _showTasksLayer; // Tasks and bosses start hidden to keep the map clear
        private bool _showBossesLayer;
        private bool _showHazardsLayer = true;

        // Map view: _viewU/_viewV is the map point (0..1) shown in the middle, _zoom 1 = whole map
        private const double MaxZoom = 8.0;
        private double _zoom = 1.0;
        private double _viewU = 0.5;
        private double _viewV = 0.5;
        private double _drawW, _drawH, _drawLeft, _drawTop;
        private string _viewMapName;
        private bool _panArmed;
        private bool _isPanning;
        private Point _panLast;
        private bool _redrawQueued;
        private bool _isLoadingActiveMapImage;
        private bool _pendingShowOnMapsLoaded;
        private bool _isSheetExpanded;
        private bool _isMapPopoverOpen;
        private bool _isFlashing;
        private bool _hasPositionedOnce;
        private bool _isAdaptingSize;
        private HashSet<string> _pinnedTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private DispatcherTimer _flashResetTimer;

        // Outer shell & clipped map layer
        private Border _outerShadowBorder;
        private DropShadowEffect _outerShadow;
        private Grid _clippedContentHost;
        private Border _outerFrameBorder;
        private Canvas _mapCanvas;
        private Border _topDragStrip;
        private Grid _rootShell;
        private Grid _resizeGrips;
        private const double MinMapWidth = 480.0;
        private const double MinMapHeight = 340.0;

        // Layer 1: Top-Center Dynamic Island Notch + Popover
        private Border _topNotchBorder;
        private DropShadowEffect _topNotchShadow;
        private Ellipse _notchStatusDot;
        private DropShadowEffect _notchDotGlow;
        private Button _mapDropdownBtn;
        private TextBlock _mapDropdownLabel;
        private Button _lockChipBtn;
        private TextBlock _notchThreatText;
        private TextBlock _notchSubLeftText;
        private TextBlock _notchSubRightText;

        private Border _popoverBackdrop;
        private Border _mapPopoverBorder;
        private UniformGrid _mapPopoverGrid;

        // Layer 2: Slim Floating Corner Chips
        private Button _autoDeleteBtn;
        private Button _layerTasksBtn;
        private Button _layerBossesBtn;
        private Button _layerHazardsBtn;
        private Button _zoomResetBtn;
        private Button _pricesBtn;

        // Layer 3: Slim Bottom Dynamic Island Dock + Expandable Drawer Sheet
        private Border _bottomDockBorder;
        private DropShadowEffect _bottomDockShadow;
        private Grid _compactDockGrid;

        // Compact Dock Left Half (Extract)
        private Ellipse _compactExtractDot;
        private TextBlock _compactExtractTitle;
        private TextBlock _compactExtractDist;
        private TextBlock _compactExtractSub;

        // Compact Dock Right Half (Task / Quest)
        private TextBlock _compactTaskIcon;
        private TextBlock _compactTaskTitle;
        private TextBlock _compactTaskDist;
        private TextBlock _compactTaskSub;

        // Expanded Sheet Controls
        private Grid _expandedSheetGrid;
        private Button _tabExtractsBtn;
        private TextBlock _tabExtractsText;
        private Border _tabExtractsUnderline;
        private Button _tabTasksBtn;
        private TextBlock _tabTasksText;
        private Border _tabTasksUnderline;
        private StackPanel _extractFilterPanel;
        private StackPanel _taskFilterPanel;
        private Grid _taskSearchContainer;
        private TextBox _taskSearchBox;
        private TextBlock _taskSearchPlaceholder;
        private Button _taskSearchClearBtn;
        private StackPanel _bottomListPanel;

        private Dictionary<string, Button> _extractFilterButtons = new Dictionary<string, Button>();
        private Dictionary<string, Button> _taskFilterButtons = new Dictionary<string, Button>();

        public event Action<bool> AutoDeleteChanged;
        public event Action PriceToggleRequested;

        public MapWindow(OverlayState state)
        {
            _state = state;
            if (_state.PinnedTasks != null)
            {
                foreach (string k in _state.PinnedTasks)
                {
                    if (!string.IsNullOrEmpty(k)) _pinnedTasks.Add(k);
                }
            }

            Title = "EFT Spawn, Task & Extract Map";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true; // So a minimized map can be brought back from the taskbar
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");

            ApplyDarkScrollBarStyle();
            BuildUi();
            PositionOnSecondMonitor();

            _flashResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            _flashResetTimer.Tick += delegate
            {
                _flashResetTimer.Stop();
                _isFlashing = false;
                UpdateLiveIndicatorsAndBanner();
            };

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel = true;
                Hide();
            };

            SizeChanged += delegate
            {
                UpdateUiScale();
                UpdateClipGeometry();
                RedrawMapCanvas();
            };
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            Color color = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        private static Color ColorFromHex(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private bool IsViewingLiveRaidMap()
        {
            return _activeMap != null &&
                   !string.IsNullOrEmpty(_liveRaidMapNormalizedName) &&
                   string.Equals(_activeMap.NormalizedName, _liveRaidMapNormalizedName, StringComparison.OrdinalIgnoreCase);
        }

        private bool HasLivePositionOnActiveMap()
        {
            return _lastLocation != null && IsViewingLiveRaidMap();
        }

        public void SetMaps(List<TarkovMapData> maps)
        {
            _maps = maps ?? new List<TarkovMapData>();
            if (_maps.Count == 0) return;

            TarkovMapData chosen = null;
            if (!string.IsNullOrEmpty(_liveRaidMapNormalizedName))
            {
                chosen = FindMapByNorm(_liveRaidMapNormalizedName);
            }
            if (chosen == null && !string.IsNullOrEmpty(_state.SelectedMapName))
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
            EnsureActiveMapImageLoaded();
            AdaptWindowSizeForActiveMap(!_hasPositionedOnce);
            RebuildMapPopover();
            RefreshMapAndLists();
            if (_pendingShowOnMapsLoaded)
            {
                _pendingShowOnMapsLoaded = false;
                ShowWithoutStealingFocus();
            }
        }

        private TarkovMapData FindMapByNorm(string norm)
        {
            if (_maps == null || string.IsNullOrEmpty(norm)) return null;
            foreach (TarkovMapData m in _maps)
            {
                if (string.Equals(m.NormalizedName, norm, StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        public void EnsureActiveMapImageLoaded()
        {
            if (_activeMap == null) return;
            string norm = _activeMap.NormalizedName;
            if (MapImageService.TryGetCachedInMemory(norm) != null)
            {
                _isLoadingActiveMapImage = false;
                return;
            }

            _isLoadingActiveMapImage = true;
            MapImageService.GetOrLoadMapImageAsync(norm).ContinueWith(delegate(System.Threading.Tasks.Task<BitmapImage> t)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_activeMap != null && string.Equals(_activeMap.NormalizedName, norm, StringComparison.OrdinalIgnoreCase))
                    {
                        _isLoadingActiveMapImage = false;
                        AdaptWindowSizeForActiveMap(false);
                        RedrawMapCanvas();
                    }
                }));
            });
        }

        private void GetTargetScreenWorkArea(out double waLeft, out double waTop, out double waW, out double waH, bool preferCurrentScreen)
        {
            Forms.Screen target = null;
            if (preferCurrentScreen && _hasPositionedOnce && Width > 100 && Height > 100)
            {
                double scaleXInv = 1.0, scaleYInv = 1.0;
                PresentationSource srcInv = PresentationSource.FromVisual(this);
                if (srcInv != null && srcInv.CompositionTarget != null)
                {
                    Matrix mInv = srcInv.CompositionTarget.TransformToDevice;
                    scaleXInv = mInv.M11;
                    scaleYInv = mInv.M22;
                }
                int cx = (int)Math.Round((Left + Width * 0.5) * scaleXInv);
                int cy = (int)Math.Round((Top + Height * 0.5) * scaleYInv);
                target = Forms.Screen.FromPoint(new Drawing.Point(cx, cy));
            }

            if (target == null)
            {
                foreach (Forms.Screen sc in Forms.Screen.AllScreens)
                {
                    if (!sc.Primary)
                    {
                        target = sc;
                        break;
                    }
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

            waLeft = wa.Left * scaleX;
            waTop = wa.Top * scaleY;
            waW = wa.Width * scaleX;
            waH = wa.Height * scaleY;
        }

        private double ComputeActiveMapAspectRatio()
        {
            if (_activeMap == null) return 0.62;
            BitmapImage bmp = MapImageService.TryGetCachedInMemory(_activeMap.NormalizedName);
            if (bmp != null && bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
            {
                return (double)bmp.PixelHeight / (double)bmp.PixelWidth;
            }
            MapVisualMeta meta = MapImageService.GetMeta(_activeMap.NormalizedName);
            if (meta != null && meta.CropWidth > 1.0 && meta.CropHeight > 1.0)
            {
                return meta.CropHeight / meta.CropWidth;
            }
            return 0.65;
        }

        private void AdaptWindowSizeForActiveMap(bool recenterOnTargetMonitor)
        {
            if (_isAdaptingSize || WindowState == WindowState.Minimized) return;
            _isAdaptingSize = true;
            try
            {
                double waLeft, waTop, waW, waH;
                GetTargetScreenWorkArea(out waLeft, out waTop, out waW, out waH, !recenterOnTargetMonitor);

                double desiredW = Math.Min(920.0, Math.Max(700.0, waW - 40.0));
                desiredW = Math.Min(desiredW, waW - 16.0);

                double innerW = Math.Max(400.0, desiredW - ShellShadowMargin * 2.0);
                double usableMapW = Math.Max(320.0, innerW - CanvasSideSafePad * 2.0);
                double aspect = ComputeActiveMapAspectRatio();

                // Match height cleanly to map aspect ratio + safe padding for top notch & bottom dock
                double idealInnerH = usableMapW * aspect + CanvasTopSafePad + CanvasBottomSafePad;
                double idealTotalH = idealInnerH + ShellShadowMargin * 2.0;

                double maxAllowedH = Math.Min(1220.0, waH - 24.0);
                double minAllowedH = Math.Min(680.0, maxAllowedH);
                double desiredH = Math.Max(minAllowedH, Math.Min(maxAllowedH, Math.Round(idealTotalH)));

                if (_state.MapWidth > 0 && _state.MapHeight > 0)
                {
                    desiredW = Math.Min(waW, Math.Max(MinMapWidth, _state.MapWidth));
                    desiredH = Math.Min(waH, Math.Max(MinMapHeight, _state.MapHeight));
                }

                // A new window's size is NaN, which would make Left/Top NaN and open it on the main monitor
                if (double.IsNaN(Width) || Math.Abs(Width - desiredW) > 1.5) Width = desiredW;
                if (double.IsNaN(Height) || Math.Abs(Height - desiredH) > 1.5) Height = desiredH;

                if (recenterOnTargetMonitor || !_hasPositionedOnce)
                {
                    Left = waLeft + (waW - Width) * 0.5;
                    Top = waTop + Math.Min(36.0, Math.Max(10.0, (waH - Height) * 0.12));
                    _hasPositionedOnce = true;
                }
                else
                {
                    // Keep user's dragged position while clamping safely within the working area
                    if (Left < waLeft) Left = waLeft;
                    if (Left + Width > waLeft + waW) Left = Math.Max(waLeft, waLeft + waW - Width);
                    if (Top < waTop) Top = waTop;
                    if (Top + Height > waTop + waH) Top = Math.Max(waTop, waTop + waH - Height);
                }
            }
            finally
            {
                _isAdaptingSize = false;
            }
        }

        public void PositionOnSecondMonitor()
        {
            AdaptWindowSizeForActiveMap(true);
        }

        public void ShowWithoutStealingFocus()
        {
            if (!_hasPositionedOnce)
            {
                PositionOnSecondMonitor();
            }
            else
            {
                AdaptWindowSizeForActiveMap(false);
            }

            ShowActivated = false;
            if (!IsVisible) Show();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (WindowState == WindowState.Minimized && hwnd != IntPtr.Zero)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            }
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
            EnsureActiveMapImageLoaded();
            UpdateClipGeometry();
            RedrawMapCanvas();
        }

        public void ShowWhenReady()
        {
            if (_activeMap != null) ShowWithoutStealingFocus();
            else _pendingShowOnMapsLoaded = true;
        }

        public void ToggleVisible()
        {
            if (IsVisible && WindowState != WindowState.Minimized) Hide();
            else ShowWithoutStealingFocus();
        }

        // Called automatically by TarkovLogWatcher the instant Tarkov loads a map!
        public void ApplyQueuedMapFromLog(string normalizedMapName, bool showOnSecondMonitor)
        {
            if (string.IsNullOrEmpty(normalizedMapName)) return;
            _liveRaidMapNormalizedName = normalizedMapName;
            _mapLocked = true;
            _detectReason = "EFT RAID LOG";

            bool changedMap = false;
            TarkovMapData target = FindMapByNorm(normalizedMapName);
            if (target != null)
            {
                changedMap = (_activeMap == null || !string.Equals(_activeMap.NormalizedName, target.NormalizedName, StringComparison.OrdinalIgnoreCase));
                _activeMap = target;
                _state.SelectedMapName = target.Name;
                StateStore.Save(_state);

                if (changedMap)
                {
                    _selectedKey = null;
                    _selectedExtract = null;
                    _selectedTask = null;
                }
            }

            // Every call is a new raid, so pins from the last one go even if the map is the same
            ClearRaidExtracts();
            _lastLocation = null;
            _lastPinUtc = null;
            _raidTrail.Clear();

            EnsureActiveMapImageLoaded();
            if (changedMap) AdaptWindowSizeForActiveMap(false);
            RebuildMapPopover();
            if (showOnSecondMonitor)
            {
                // Loading into a raid does not undo a minimize; taking a screenshot does
                if (WindowState == WindowState.Minimized) { }
                else if (_activeMap != null) ShowWithoutStealingFocus();
                else _pendingShowOnMapsLoaded = true;
            }
            RefreshMapAndLists();
            TriggerLiveFlash();
        }

        // Lines read from the screen or a screenshot. Returns true once every extract in the list is known.
        public bool ApplyExtractList(List<string> lines)
        {
            if (_activeMap == null) return false;
            ExtractListMatch match = ExtractListReader.Match(lines, _activeMap);
            if (match == null) return false;

            bool complete = match.Extracts.Count == match.Listed;
            // A list that was partly covered or still fading in does not replace a better one
            if (HasRaidExtracts() && match.Extracts.Count <= _raidExtracts.Extracts.Count) return complete;

            _raidExtracts = match;
            _raidExtractsMap = _activeMap;
            _extractFilter = "raid";
            if (_selectedExtract != null && !match.Extracts.Contains(_selectedExtract)) _selectedExtract = null;
            RefreshMapAndLists();
            return complete;
        }

        private bool HasRaidExtracts()
        {
            return _raidExtracts != null && _raidExtractsMap == _activeMap;
        }

        private void ClearRaidExtracts()
        {
            _raidExtracts = null;
            _raidExtractsMap = null;
            if (_extractFilter == "raid") _extractFilter = "pmc";
        }

        public void OnRaidEndedFromLog()
        {
            ClearRaidExtracts();
            _mapLocked = false;
            _liveRaidMapNormalizedName = null;
            _lastLocation = null;
            _lastPinUtc = null;
            _raidTrail.Clear();
            _detectReason = "";
            RebuildMapPopover();
            RefreshMapAndLists();
        }

        public void ApplyScreenshotLocation(ScreenshotLocation loc, bool showWindowOnSecondMonitor)
        {
            if (loc == null) return;

            bool switchedMap = false;
            string reason = "";

            if (_maps != null && _maps.Count > 0)
            {
                TarkovMapData resolved = MapDataService.ResolveMapForScreenshot(
                    _maps, _activeMap, _mapLocked, _lastPinUtc,
                    loc.X, loc.Y, loc.Z, out switchedMap, out reason);

                if (resolved != null)
                {
                    _activeMap = resolved;
                    _liveRaidMapNormalizedName = resolved.NormalizedName;
                    _detectReason = reason;
                    _mapLocked = true; // Lock onto this raid map so moving mid-raid NEVER jumps maps!
                    _state.SelectedMapName = resolved.Name;
                    StateStore.Save(_state);
                }
            }

            if (switchedMap)
            {
                _raidTrail.Clear();
                _selectedKey = null;
                _selectedExtract = null;
                _selectedTask = null;
                AdaptWindowSizeForActiveMap(false);
            }

            _lastLocation = loc;
            _lastPinUtc = DateTime.UtcNow;
            _raidTrail.Add(loc);
            if (_raidTrail.Count > 40) _raidTrail.RemoveAt(0);
            ZoomToPlayer();

            EnsureActiveMapImageLoaded();
            RebuildMapPopover();

            if (showWindowOnSecondMonitor)
            {
                ShowWithoutStealingFocus();
            }
            RefreshMapAndLists();
            TriggerLiveFlash();
        }

        public void TriggerDemoSpawnPin()
        {
            if (_activeMap == null || _activeMap.PmcSpawns.Count == 0) return;
            MapSpawnPoint sp = _activeMap.PmcSpawns[Math.Min(4, _activeMap.PmcSpawns.Count - 1)];
            ScreenshotLocation loc = new ScreenshotLocation
            {
                X = sp.X + 1.2,
                Y = sp.Y,
                Z = sp.Z - 0.8,
                WorldYawDeg = 135.0,
                TimestampLocal = DateTime.Now
            };
            _raidTrail.Clear();
            _raidTrail.Add(loc);
            _lastLocation = loc;
            _lastPinUtc = DateTime.UtcNow;
            _liveRaidMapNormalizedName = _activeMap.NormalizedName;
            _mapLocked = true;
            _detectReason = "TEST PIN";
            _selectedKey = null;
            _selectedExtract = null;
            _selectedTask = null;
            EnsureActiveMapImageLoaded();
            RebuildMapPopover();
            RefreshMapAndLists();
            TriggerLiveFlash();
        }

        private void TriggerLiveFlash()
        {
            _isFlashing = true;
            if (_outerFrameBorder != null)
            {
                _outerFrameBorder.BorderBrush = BorderGreenFlashBrush;
                _outerFrameBorder.BorderThickness = new Thickness(1.75);
            }
            if (_outerShadow != null)
            {
                _outerShadow.Color = ColorFromHex("#FF30D158");
                _outerShadow.Opacity = 0.34;
            }
            if (_topNotchBorder != null)
            {
                _topNotchBorder.BorderBrush = BorderYellowBrush;
                _topNotchBorder.BorderThickness = new Thickness(1.25);
            }
            if (_topNotchShadow != null)
            {
                _topNotchShadow.Color = ColorFromHex("#FFFFD60A");
                _topNotchShadow.Opacity = 0.28;
            }
            if (_notchStatusDot != null)
            {
                _notchStatusDot.Fill = AppleYellowBrush;
            }
            _flashResetTimer.Stop();
            _flashResetTimer.Start();
        }

        private void SavePinnedTasks()
        {
            _state.PinnedTasks = new List<string>(_pinnedTasks);
            StateStore.Save(_state);
        }

        private void UpdateClipGeometry()
        {
            if (_clippedContentHost == null) return;
            double w = _clippedContentHost.ActualWidth;
            double h = _clippedContentHost.ActualHeight;
            if (w > 2 && h > 2)
            {
                RectangleGeometry clip = new RectangleGeometry(new Rect(0, 0, w, h), 23, 23);
                clip.Freeze();
                _clippedContentHost.Clip = clip;
            }
        }

        private void AnimateFadeIn(UIElement el)
        {
            if (el == null) return;
            DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, new Duration(TimeSpan.FromMilliseconds(110)));
            fade.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        // ==================== UI CONSTRUCTION (CONCEPT D) ====================

        private void BuildUi()
        {
            Grid rootShell = new Grid
            {
                Margin = new Thickness(ShellShadowMargin),
                SnapsToDevicePixels = true,
                UseLayoutRounding = true
            };

            // Sibling Shadow Border behind the clipped map content (NEVER wraps _mapCanvas!)
            _outerShadow = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 4,
                Direction = 270,
                Color = Colors.Black,
                Opacity = 0.72
            };
            _outerShadowBorder = new Border
            {
                Background = BgOuterFrameBrush,
                CornerRadius = new CornerRadius(24),
                Effect = _outerShadow,
                IsHitTestVisible = false
            };
            rootShell.Children.Add(_outerShadowBorder);

            // Clipped Content Host (Layers 0, 1, 2, 3)
            _clippedContentHost = new Grid
            {
                Background = BgOuterFrameBrush,
                ClipToBounds = true
            };
            _clippedContentHost.SizeChanged += delegate { UpdateClipGeometry(); };

            // Layer 0: Full-Bleed Photo-Realistic Map Canvas
            _mapCanvas = new Canvas
            {
                Background = Brushes.Transparent,
                ClipToBounds = true
            };
            _mapCanvas.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_isMapPopoverOpen) CloseMapPopover();
                if (_isSheetExpanded && e.OriginalSource == _mapCanvas) SetSheetExpanded(false);
                _panArmed = true;
                _panLast = e.GetPosition(_mapCanvas);
            };
            _mapCanvas.SizeChanged += delegate { QueueRedraw(); };
            _mapCanvas.MouseMove += OnMapMouseMove;
            _mapCanvas.MouseLeftButtonUp += delegate { EndPan(); };
            _mapCanvas.LostMouseCapture += delegate { EndPan(); };
            _mapCanvas.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                ZoomAt(e.GetPosition(_mapCanvas), Math.Pow(1.25, e.Delta / 120.0));
                e.Handled = true;
            };
            _clippedContentHost.Children.Add(_mapCanvas);

            // Subtle Top (82px) and Bottom (104px) Gradient Scrims so floating islands pop over bright terrain
            LinearGradientBrush topScrimBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            topScrimBrush.GradientStops.Add(new GradientStop(ColorFromHex("#B8000000"), 0.0));
            topScrimBrush.GradientStops.Add(new GradientStop(ColorFromHex("#44000000"), 0.55));
            topScrimBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
            topScrimBrush.Freeze();

            Rectangle topScrim = new Rectangle
            {
                Height = 82,
                VerticalAlignment = VerticalAlignment.Top,
                Fill = topScrimBrush,
                IsHitTestVisible = false
            };
            _clippedContentHost.Children.Add(topScrim);

            LinearGradientBrush bottomScrimBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 1),
                EndPoint = new Point(0, 0)
            };
            bottomScrimBrush.GradientStops.Add(new GradientStop(ColorFromHex("#B8000000"), 0.0));
            bottomScrimBrush.GradientStops.Add(new GradientStop(ColorFromHex("#48000000"), 0.52));
            bottomScrimBrush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
            bottomScrimBrush.Freeze();

            Rectangle bottomScrim = new Rectangle
            {
                Height = 104,
                VerticalAlignment = VerticalAlignment.Bottom,
                Fill = bottomScrimBrush,
                IsHitTestVisible = false
            };
            _clippedContentHost.Children.Add(bottomScrim);

            // The whole top strip moves the window; the chips and notch above it keep their buttons
            _topDragStrip = new Border
            {
                Background = Brushes.Transparent,
                Height = CanvasTopSafePad,
                VerticalAlignment = VerticalAlignment.Top
            };
            _topDragStrip.MouseLeftButtonDown += DragWindow;
            _clippedContentHost.Children.Add(_topDragStrip);

            // Layer 2: Slim Floating Corner Chips (Top-Left + Top-Right)
            _clippedContentHost.Children.Add(BuildTopLeftChip());
            _clippedContentHost.Children.Add(BuildTopRightLayerRail());
            _clippedContentHost.Children.Add(BuildZoomChip());

            // Layer 3: Slim Bottom Dynamic Island Dock + Expandable Drawer Sheet
            _clippedContentHost.Children.Add(BuildBottomDock());

            // Click-away backdrop for Map Selector Popover (below popover, above map/dock)
            _popoverBackdrop = new Border
            {
                Background = Brushes.Transparent,
                Visibility = Visibility.Collapsed
            };
            _popoverBackdrop.MouseLeftButtonDown += delegate { CloseMapPopover(); };
            _clippedContentHost.Children.Add(_popoverBackdrop);

            // Layer 1: Top-Center Floating Dynamic Island Notch + Map Selector Popover
            _clippedContentHost.Children.Add(BuildTopCenterNotch());
            _clippedContentHost.Children.Add(BuildMapSelectorPopover());

            rootShell.Children.Add(_clippedContentHost);

            // Crisp Outer Frame Border Overlay (draws cleanly over clipped corners)
            _outerFrameBorder = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = BorderStandbyBrush,
                BorderThickness = new Thickness(1.25),
                CornerRadius = new CornerRadius(24),
                IsHitTestVisible = false
            };
            rootShell.Children.Add(_outerFrameBorder);

            _resizeGrips = BuildResizeGrips();
            rootShell.Children.Add(_resizeGrips);

            _rootShell = rootShell;
            Content = rootShell;
        }

        private UIElement BuildTopCenterNotch()
        {
            _topNotchShadow = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 4,
                Direction = 270,
                Color = Colors.Black,
                Opacity = 0.65
            };

            _topNotchBorder = new Border
            {
                Background = BgIslandBrush,
                BorderBrush = BorderStandbyBrush,
                BorderThickness = new Thickness(1.25),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(16, 8, 16, 8),
                MinWidth = 360,
                MaxWidth = 460,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0),
                Effect = _topNotchShadow,
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag to move map window"
            };

            _topNotchBorder.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!e.Handled && e.LeftButton == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            StackPanel notchStack = new StackPanel();

            // Row 1: 8x8 glowing status dot + Clickable Map Name ("Customs ▾") + inline LOCKED/AUTO chip | Right: PMC threat / status
            DockPanel row1 = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };

            _notchThreatText = new TextBlock
            {
                Text = "STANDBY",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            DockPanel.SetDock(_notchThreatText, Dock.Right);
            row1.Children.Add(_notchThreatText);

            StackPanel leftRow1 = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _notchDotGlow = new DropShadowEffect
            {
                BlurRadius = 8,
                ShadowDepth = 0,
                Color = ColorFromHex("#FF30D158"),
                Opacity = 0.0
            };
            _notchStatusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0),
                Effect = _notchDotGlow
            };
            leftRow1.Children.Add(_notchStatusDot);

            _mapDropdownLabel = new TextBlock
            {
                Text = "Customs ▾",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            _mapDropdownBtn = CreateFlatButton(_mapDropdownLabel, new Thickness(2, 0, 4, 0), 8);
            _mapDropdownBtn.ToolTip = "Click to switch Tarkov map";
            _mapDropdownBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                ToggleMapPopover();
            };
            leftRow1.Children.Add(_mapDropdownBtn);

            _lockChipBtn = CreateChipPillButton("AUTO", 9.0);
            _lockChipBtn.Margin = new Thickness(6, 0, 0, 0);
            _lockChipBtn.VerticalAlignment = VerticalAlignment.Center;
            _lockChipBtn.ToolTip = "Locks the current map during your raid so moving mid-raid never switches maps. Click to toggle AUTO.";
            _lockChipBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                _mapLocked = !_mapLocked;
                if (!_mapLocked) _lastPinUtc = null;
                UpdateControlsAppearance();
                UpdateLiveIndicatorsAndBanner();
            };
            leftRow1.Children.Add(_lockChipBtn);

            row1.Children.Add(leftRow1);
            notchStack.Children.Add(row1);

            // Row 2: Facing / Coords (left) | Nearest Landmark & Pings (right)
            DockPanel row2 = new DockPanel();

            _notchSubRightText = new TextBlock
            {
                Text = "Loading maps...",
                FontSize = 9.5,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(10, 0, 0, 0),
                MaxWidth = 240
            };
            DockPanel.SetDock(_notchSubRightText, Dock.Right);
            row2.Children.Add(_notchSubRightText);

            _notchSubLeftText = new TextBlock
            {
                Text = "Press screenshot key to pin",
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row2.Children.Add(_notchSubLeftText);

            notchStack.Children.Add(row2);

            _topNotchBorder.Child = notchStack;
            return _topNotchBorder;
        }

        private UIElement BuildMapSelectorPopover()
        {
            _mapPopoverBorder = new Border
            {
                Background = BgIslandBrush,
                BorderBrush = BorderStandbyBrush,
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(10, 10, 10, 10),
                Width = 356,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 72, 0, 0),
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 22,
                    ShadowDepth = 6,
                    Direction = 270,
                    Color = Colors.Black,
                    Opacity = 0.78
                }
            };

            StackPanel popStack = new StackPanel();

            DockPanel popHeader = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
            TextBlock popHint = new TextBlock
            {
                Text = "● = Active Raid",
                FontSize = 9.5,
                Foreground = AppleGreenBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(popHint, Dock.Right);
            popHeader.Children.Add(popHint);

            popHeader.Children.Add(new TextBlock
            {
                Text = "SELECT MAP",
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            popStack.Children.Add(popHeader);

            popStack.Children.Add(new Rectangle
            {
                Height = 1,
                Fill = DividerHairlineBrush,
                Margin = new Thickness(2, 0, 2, 8)
            });

            _mapPopoverGrid = new UniformGrid { Columns = 2 };
            popStack.Children.Add(_mapPopoverGrid);

            _mapPopoverBorder.Child = popStack;
            return _mapPopoverBorder;
        }

        private UIElement BuildTopLeftChip()
        {
            Border chip = new Border
            {
                Background = BgChipBrush,
                BorderBrush = BorderChipBrush,
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(14),
                Height = 28,
                Padding = new Thickness(9, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(12, 12, 0, 0),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 2,
                    Direction = 270,
                    Color = Colors.Black,
                    Opacity = 0.55
                }
            };

            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            sp.Children.Add(new TextBlock
            {
                Text = "↑N",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "North-Up map orientation"
            });

            sp.Children.Add(CreateVerticalHairline(7));

            _autoDeleteBtn = CreateInlineTextButton(_state.AutoDeleteScreenshots ? "Del:ON" : "Del:OFF", 10, FontWeights.SemiBold);
            _autoDeleteBtn.Foreground = _state.AutoDeleteScreenshots ? AppleYellowBrush : TextSecondaryBrush;
            _autoDeleteBtn.ToolTip = "Delete new Tarkov screenshots after reading them, including ones taken in the menus";
            _autoDeleteBtn.Click += delegate
            {
                _state.AutoDeleteScreenshots = !_state.AutoDeleteScreenshots;
                StateStore.Save(_state);
                _autoDeleteBtn.Content = _state.AutoDeleteScreenshots ? "Del:ON" : "Del:OFF";
                _autoDeleteBtn.Foreground = _state.AutoDeleteScreenshots ? AppleYellowBrush : TextSecondaryBrush;
                Action<bool> handler = AutoDeleteChanged;
                if (handler != null) handler(_state.AutoDeleteScreenshots);
            };
            sp.Children.Add(_autoDeleteBtn);

            sp.Children.Add(CreateVerticalHairline(7));

            _pricesBtn = CreateInlineTextButton("", 10, FontWeights.SemiBold);
            _pricesBtn.ToolTip = "Turn item price popups on or off [F8]";
            _pricesBtn.Click += delegate
            {
                Action handler = PriceToggleRequested;
                if (handler != null) handler();
            };
            sp.Children.Add(_pricesBtn);
            RefreshPriceButton();

            chip.MouseLeftButtonDown += DragWindow;
            chip.Child = sp;
            return chip;
        }

        private UIElement BuildTopRightLayerRail()
        {
            Border chip = new Border
            {
                Background = BgChipBrush,
                BorderBrush = BorderChipBrush,
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(14),
                Height = 28,
                Padding = new Thickness(9, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 12, 0),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 2,
                    Direction = 270,
                    Color = Colors.Black,
                    Opacity = 0.55
                }
            };

            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _layerTasksBtn = CreateInlineTextButton("★ Tasks", 10, FontWeights.SemiBold);
            _layerTasksBtn.ToolTip = "Toggle Quest Item & Task building highlights";
            _layerTasksBtn.Click += delegate
            {
                _showTasksLayer = !_showTasksLayer;
                UpdateControlsAppearance();
                RedrawMapCanvas();
            };
            sp.Children.Add(_layerTasksBtn);

            sp.Children.Add(CreateVerticalHairline(6));

            _layerBossesBtn = CreateInlineTextButton("Boss", 10, FontWeights.SemiBold);
            _layerBossesBtn.ToolTip = "Toggle Boss spawn zones";
            _layerBossesBtn.Click += delegate
            {
                _showBossesLayer = !_showBossesLayer;
                UpdateControlsAppearance();
                RedrawMapCanvas();
            };
            sp.Children.Add(_layerBossesBtn);

            sp.Children.Add(CreateVerticalHairline(6));

            _layerHazardsBtn = CreateInlineTextButton("Mines", 10, FontWeights.SemiBold);
            _layerHazardsBtn.ToolTip = "Toggle Minefield & Sniper border hazards";
            _layerHazardsBtn.Click += delegate
            {
                _showHazardsLayer = !_showHazardsLayer;
                UpdateControlsAppearance();
                RedrawMapCanvas();
            };
            sp.Children.Add(_layerHazardsBtn);

            FrameworkElement keysDivider = CreateVerticalHairline(6);
            sp.Children.Add(keysDivider);

            _layerKeysBtn = CreateInlineTextButton("Keys", 10, FontWeights.SemiBold);
            _layerKeysBtn.ToolTip = "Show every locked door and car (purple = quest key). The Keys list is in the bottom drawer";
            _layerKeysBtn.Click += delegate
            {
                _showKeysLayer = !_showKeysLayer;
                UpdateControlsAppearance();
                RedrawMapCanvas();
            };
            sp.Children.Add(_layerKeysBtn);
            SizeChanged += delegate
            {
                // In the narrowest windows this button would push "Tasks" under the title; the Keys list stays in the drawer
                _layerKeysBtn.Visibility = keysDivider.Visibility = ActualWidth < 600 ? Visibility.Collapsed : Visibility.Visible;
            };

            sp.Children.Add(CreateVerticalHairline(6));

            Button minimizeBtn = CreateInlineTextButton("–", 12, FontWeights.Bold);
            minimizeBtn.Foreground = TextSecondaryBrush;
            minimizeBtn.Padding = new Thickness(3, 0, 3, 1);
            minimizeBtn.ToolTip = "Minimize to the taskbar";
            minimizeBtn.Click += delegate { WindowState = WindowState.Minimized; };
            sp.Children.Add(minimizeBtn);

            sp.Children.Add(CreateVerticalHairline(6));

            Button hideBtn = CreateInlineTextButton("×", 12, FontWeights.Bold);
            hideBtn.Foreground = TextSecondaryBrush;
            hideBtn.Padding = new Thickness(3, 0, 2, 1);
            hideBtn.ToolTip = "Hide Map [F7]";
            hideBtn.Click += delegate { Hide(); };
            sp.Children.Add(hideBtn);

            chip.MouseLeftButtonDown += DragWindow;
            chip.Child = sp;
            return chip;
        }

        // Below this size the buttons would overlap, so everything shrinks together instead
        private void UpdateUiScale()
        {
            if (_rootShell == null) return;
            double k = Math.Min(1.0, Math.Min(ActualWidth / 820.0, ActualHeight / 480.0));
            ScaleTransform current = _rootShell.LayoutTransform as ScaleTransform;
            if (k <= 0 || Math.Abs((current != null ? current.ScaleX : 1.0) - k) < 0.001) return;
            _rootShell.LayoutTransform = new ScaleTransform(k, k);
        }

        private Grid BuildResizeGrips()
        {
            Grid grips = new Grid { Margin = new Thickness(-3) };
            FrameworkElementFactory face = new FrameworkElementFactory(typeof(Border));
            face.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            ControlTemplate template = new ControlTemplate(typeof(Thumb)) { VisualTree = face };

            // Edges first, then corners on top of them. dx/dy: -1 = left/top edge, 1 = right/bottom edge
            int[][] sides = new int[][]
            {
                new int[] { -1, 0 }, new int[] { 1, 0 }, new int[] { 0, -1 }, new int[] { 0, 1 },
                new int[] { -1, -1 }, new int[] { 1, 1 }, new int[] { 1, -1 }, new int[] { -1, 1 }
            };
            foreach (int[] side in sides)
            {
                int dx = side[0], dy = side[1];
                bool corner = dx != 0 && dy != 0;
                Thumb grip = new Thumb
                {
                    Template = template,
                    Focusable = false,
                    HorizontalAlignment = dx < 0 ? HorizontalAlignment.Left : (dx > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Stretch),
                    VerticalAlignment = dy < 0 ? VerticalAlignment.Top : (dy > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Stretch),
                    Cursor = corner ? (dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW) : (dx != 0 ? Cursors.SizeWE : Cursors.SizeNS),
                    ToolTip = "Drag to resize, double-click for automatic size"
                };
                ToolTipService.SetInitialShowDelay(grip, 1200);
                if (dx != 0) grip.Width = corner ? 18 : 10;
                if (dy != 0) grip.Height = corner ? 18 : 10;

                grip.DragDelta += delegate(object s, DragDeltaEventArgs e)
                {
                    // Grip distances are in the scaled-down layout; the window is not scaled
                    ScaleTransform scale = _rootShell.LayoutTransform as ScaleTransform;
                    double k = scale != null ? scale.ScaleX : 1.0;
                    ResizeBy(dx, dy, e.HorizontalChange * k, e.VerticalChange * k);
                };
                grip.DragCompleted += delegate
                {
                    _state.MapWidth = Width;
                    _state.MapHeight = Height;
                    StateStore.Save(_state);
                };
                grip.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    grip.CancelDrag();
                    // After the click has finished, so its DragCompleted cannot save the old size again
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        _state.MapWidth = 0;
                        _state.MapHeight = 0;
                        StateStore.Save(_state);
                        AdaptWindowSizeForActiveMap(false);
                    }));
                };
                grips.Children.Add(grip);
            }
            return grips;
        }

        private void ResizeBy(int dx, int dy, double moveX, double moveY)
        {
            if (dx != 0)
            {
                double w = Math.Max(MinMapWidth, Width + dx * moveX);
                if (dx < 0) Left += Width - w;
                Width = w;
            }
            if (dy != 0)
            {
                double h = Math.Max(MinMapHeight, Height + dy * moveY);
                if (dy < 0) Top += Height - h;
                Height = h;
            }
        }

        private void DragWindow(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            e.Handled = true;
            try { DragMove(); } catch (InvalidOperationException) { }
        }

        private UIElement BuildZoomChip()
        {
            Border chip = new Border
            {
                Background = BgChipBrush,
                BorderBrush = BorderChipBrush,
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(14),
                Width = 40,
                Padding = new Thickness(0, 5, 0, 5),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 12, 0)
            };
            StackPanel sp = new StackPanel();

            Button zoomIn = CreateInlineTextButton("+", 15, FontWeights.Bold);
            zoomIn.ToolTip = "Zoom in (mouse wheel)";
            zoomIn.Click += delegate { ZoomAt(ViewCenter(), 1.5); };

            _zoomResetBtn = CreateInlineTextButton("1×", 10, FontWeights.Bold);
            _zoomResetBtn.ToolTip = "Show the whole map";
            _zoomResetBtn.Click += delegate
            {
                ResetView();
                RedrawMapCanvas();
            };

            Button zoomOut = CreateInlineTextButton("−", 15, FontWeights.Bold);
            zoomOut.ToolTip = "Zoom out (mouse wheel)";
            zoomOut.Click += delegate { ZoomAt(ViewCenter(), 1.0 / 1.5); };

            Button centerMe = CreateInlineTextButton("Me", 10, FontWeights.Bold);
            centerMe.ToolTip = "Zoom to my last position";
            centerMe.Click += delegate
            {
                if (!HasLivePositionOnActiveMap()) return;
                ZoomToPlayer();
                RedrawMapCanvas();
            };

            foreach (Button b in new Button[] { zoomIn, _zoomResetBtn, zoomOut, centerMe })
            {
                b.Foreground = TextSecondaryBrush;
                b.Padding = new Thickness(4, 3, 4, 3);
                b.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(b);
            }
            chip.Child = sp;
            return chip;
        }

        public void RefreshPriceButton()
        {
            if (_pricesBtn == null) return;
            _pricesBtn.Content = _state.HoverPricesEnabled ? "Prices:ON" : "Prices:OFF";
            _pricesBtn.Foreground = _state.HoverPricesEnabled ? AppleGreenBrush : TextSecondaryBrush;
        }

        // ==================== MAP DRAG & ZOOM ====================

        private void ResetView()
        {
            _zoom = 1.0;
            _viewU = 0.5;
            _viewV = 0.5;
        }

        private Point ViewCenter()
        {
            return new Point(
                _mapCanvas.ActualWidth * 0.5,
                CanvasTopSafePad + Math.Max(40.0, _mapCanvas.ActualHeight - CanvasTopSafePad - CanvasBottomSafePad) * 0.5);
        }

        // Keeps your own zoom level if you are already zoomed in
        private void ZoomToPlayer()
        {
            if (_activeMap == null) return;
            _viewMapName = _activeMap.NormalizedName; // Otherwise the next redraw resets the view for a new map
            if (_zoom < 1.5) _zoom = 3.8;
            CenterOnPlayer();
        }

        private void CenterOnPlayer()
        {
            MapVisualMeta meta = _activeMap != null ? MapImageService.GetMeta(_activeMap.NormalizedName) : null;
            if (meta == null || _lastLocation == null) return;
            meta.WorldToImageUV(_lastLocation.X, _lastLocation.Z, out _viewU, out _viewV);
        }

        // Zooms while keeping the map point under the given position where it is
        private void ZoomAt(Point at, double factor)
        {
            double newZoom = Math.Max(1.0, Math.Min(MaxZoom, _zoom * factor));
            if (_drawW < 1 || _drawH < 1 || Math.Abs(newZoom - _zoom) < 0.0001) return;
            double u = (at.X - _drawLeft) / _drawW;
            double v = (at.Y - _drawTop) / _drawH;
            double ratio = newZoom / _zoom;
            Point center = ViewCenter();
            _viewU = u + (center.X - at.X) / (_drawW * ratio);
            _viewV = v + (center.Y - at.Y) / (_drawH * ratio);
            _zoom = newZoom;
            UpdateMapPlacement(_drawW / _drawH);
            QueueRedraw();
        }

        private void OnMapMouseMove(object sender, MouseEventArgs e)
        {
            if (!_panArmed) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndPan();
                return;
            }
            Point now = e.GetPosition(_mapCanvas);
            Vector delta = now - _panLast;
            if (!_isPanning)
            {
                if (delta.Length < 5.0) return; // Still a click on a pin, not a drag
                _isPanning = true;
                _mapCanvas.CaptureMouse();
                _mapCanvas.Cursor = Cursors.SizeAll;
            }
            _panLast = now;
            if (_drawW < 1 || _drawH < 1) return;
            _viewU -= delta.X / _drawW;
            _viewV -= delta.Y / _drawH;
            UpdateMapPlacement(_drawW / _drawH);
            QueueRedraw();
        }

        private void EndPan()
        {
            _panArmed = false;
            if (!_isPanning) return;
            _isPanning = false;
            _mapCanvas.Cursor = null;
            _mapCanvas.ReleaseMouseCapture();
        }

        // Many mouse events can arrive per frame; draw once for all of them
        private void QueueRedraw()
        {
            if (_redrawQueued) return;
            _redrawQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
            {
                _redrawQueued = false;
                RedrawMapCanvas();
            }));
        }

        // Works out where the map image goes for the current zoom and center, without letting it leave the window
        private void UpdateMapPlacement(double aspect)
        {
            double cw = _mapCanvas.ActualWidth;
            double availW = Math.Max(40.0, cw - CanvasSideSafePad * 2.0);
            double availH = Math.Max(40.0, _mapCanvas.ActualHeight - CanvasTopSafePad - CanvasBottomSafePad);
            double fitW = Math.Min(availW, availH * aspect);
            _drawW = fitW * _zoom;
            _drawH = fitW / aspect * _zoom;

            Point center = ViewCenter();
            _drawLeft = PlaceAxis(center.X - _viewU * _drawW, _drawW, CanvasSideSafePad, availW);
            _drawTop = PlaceAxis(center.Y - _viewV * _drawH, _drawH, CanvasTopSafePad, availH);
            _viewU = (center.X - _drawLeft) / _drawW;
            _viewV = (center.Y - _drawTop) / _drawH;
        }

        private static double PlaceAxis(double wanted, double size, double start, double avail)
        {
            if (size <= avail) return start + (avail - size) * 0.5;
            return Math.Min(start, Math.Max(start + avail - size, wanted));
        }

        private UIElement BuildBottomDock()
        {
            _bottomDockShadow = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 4,
                Direction = 270,
                Color = Colors.Black,
                Opacity = 0.68
            };

            _bottomDockBorder = new Border
            {
                Background = BgIslandBrush,
                BorderBrush = BorderStandbyBrush,
                BorderThickness = new Thickness(1.25),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(16, 8, 16, 10),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(14, 0, 14, 12),
                Effect = _bottomDockShadow
            };

            Grid dockRoot = new Grid();
            dockRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Grabber Pill
            dockRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Compact Rest State
            dockRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Expanded Drawer Sheet

            // Row 0: Centered Grabber Pill (34x3px, #44FFFFFF)
            Border grabberHitArea = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(36, 0, 36, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "Click to expand or collapse Extracts & Tasks drawer"
            };
            grabberHitArea.Child = new Border
            {
                Width = 34,
                Height = 3,
                Background = GrabberPillBrush,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            grabberHitArea.MouseLeftButtonUp += delegate
            {
                SetSheetExpanded(!_isSheetExpanded);
            };
            Grid.SetRow(grabberHitArea, 0);
            dockRoot.Children.Add(grabberHitArea);

            // Row 1: Compact Rest State (~68px total dock height)
            _compactDockGrid = new Grid();
            _compactDockGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _compactDockGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _compactDockGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Half: Selected or Nearest Extract
            Border extractHalf = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(4, 2, 6, 2),
                Cursor = Cursors.Hand,
                ToolTip = "Click to open Extracts list (right-click to clear route)"
            };
            extractHalf.MouseEnter += delegate { extractHalf.Background = BgRowHoverBrush; };
            extractHalf.MouseLeave += delegate { extractHalf.Background = Brushes.Transparent; };
            extractHalf.MouseLeftButtonUp += delegate
            {
                _activeBottomTab = _selectedKey != null ? "keys" : "extracts";
                SetSheetExpanded(true);
                RefreshMapAndLists();
            };
            extractHalf.MouseRightButtonUp += delegate
            {
                if (_selectedExtract != null || _selectedKey != null)
                {
                    _selectedKey = null;
                    _selectedExtract = null;
                    RefreshMapAndLists();
                }
            };

            StackPanel exHalfStack = new StackPanel();
            DockPanel exTopRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };

            _compactExtractDist = new TextBlock
            {
                Text = "--",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = AppleGreenBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(_compactExtractDist, Dock.Right);
            exTopRow.Children.Add(_compactExtractDist);

            DockPanel exTitleDock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            _compactExtractDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = AppleGreenBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            };
            DockPanel.SetDock(_compactExtractDot, Dock.Left);
            exTitleDock.Children.Add(_compactExtractDot);

            _compactExtractTitle = new TextBlock
            {
                Text = "Extracts",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            exTitleDock.Children.Add(_compactExtractTitle);
            exTopRow.Children.Add(exTitleDock);
            exHalfStack.Children.Add(exTopRow);

            _compactExtractSub = new TextBlock
            {
                Text = "Click for all extracts",
                FontSize = 9.5,
                Foreground = TextSecondaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(16, 0, 0, 0)
            };
            exHalfStack.Children.Add(_compactExtractSub);
            extractHalf.Child = exHalfStack;
            Grid.SetColumn(extractHalf, 0);
            _compactDockGrid.Children.Add(extractHalf);

            // Center 1px #24FFFFFF Vertical Hairline
            Rectangle dockVerticalDivider = new Rectangle
            {
                Width = 1,
                Fill = DividerHairlineBrush,
                Margin = new Thickness(12, 2, 12, 2),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            Grid.SetColumn(dockVerticalDivider, 1);
            _compactDockGrid.Children.Add(dockVerticalDivider);

            // Right Half: Selected, Pinned, or Nearest Quest
            Border taskHalf = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(6, 2, 4, 2),
                Cursor = Cursors.Hand,
                ToolTip = "Click to open Tasks & Quests list (right-click to clear route)"
            };
            taskHalf.MouseEnter += delegate { taskHalf.Background = BgRowHoverBrush; };
            taskHalf.MouseLeave += delegate { taskHalf.Background = Brushes.Transparent; };
            taskHalf.MouseLeftButtonUp += delegate
            {
                _activeBottomTab = "tasks";
                SetSheetExpanded(true);
                RefreshMapAndLists();
            };
            taskHalf.MouseRightButtonUp += delegate
            {
                if (_selectedTask != null)
                {
                    _selectedTask = null;
                    RefreshMapAndLists();
                }
            };

            StackPanel taskHalfStack = new StackPanel();
            DockPanel taskTopRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };

            _compactTaskDist = new TextBlock
            {
                Text = "--",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = AppleYellowBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(_compactTaskDist, Dock.Right);
            taskTopRow.Children.Add(_compactTaskDist);

            DockPanel taskTitleDock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            _compactTaskIcon = new TextBlock
            {
                Text = "★",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = AppleYellowBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            DockPanel.SetDock(_compactTaskIcon, Dock.Left);
            taskTitleDock.Children.Add(_compactTaskIcon);

            _compactTaskTitle = new TextBlock
            {
                Text = "Tasks & Quests",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            taskTitleDock.Children.Add(_compactTaskTitle);
            taskTopRow.Children.Add(taskTitleDock);
            taskHalfStack.Children.Add(taskTopRow);

            _compactTaskSub = new TextBlock
            {
                Text = "Click for all tasks",
                FontSize = 9.5,
                Foreground = AppleYellowSoftBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(18, 0, 0, 0)
            };
            taskHalfStack.Children.Add(_compactTaskSub);
            taskHalf.Child = taskHalfStack;
            Grid.SetColumn(taskHalf, 2);
            _compactDockGrid.Children.Add(taskHalf);

            Grid.SetRow(_compactDockGrid, 1);
            dockRoot.Children.Add(_compactDockGrid);

            // Row 2: Expanded Sheet State (MaxHeight=380 inside the same #F8000000 CornerRadius=22 dock)
            _expandedSheetGrid = new Grid
            {
                MaxHeight = 380,
                Visibility = Visibility.Collapsed
            };
            _expandedSheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Tabs + Filters + Collapse
            _expandedSheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Hairline
            _expandedSheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Frameless Search (Tasks tab)
            _expandedSheetGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 3: Scrollable rows

            // 2.0 Top Bar: Typographic Tabs (left) | Inline Filters + Collapse Chevron (right)
            DockPanel sheetTopBar = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };

            StackPanel sheetRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(sheetRight, Dock.Right);

            // Extract inline text filters: This raid (once read) · PMC · Scav · All
            _extractFilterPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string[][] exFilters = new string[][]
            {
                new string[] { "raid", "This raid" },
                new string[] { "pmc", "PMC" },
                new string[] { "scav", "Scav" },
                new string[] { "all", "All" }
            };
            for (int i = 0; i < exFilters.Length; i++)
            {
                if (i > 0) _extractFilterPanel.Children.Add(CreateInlineDot());
                string captured = exFilters[i][0];
                Button fb = CreateInlineTextButton(exFilters[i][1], 10.5, FontWeights.SemiBold);
                fb.Click += delegate { _extractFilter = captured; RefreshMapAndLists(); };
                _extractFilterButtons[captured] = fb;
                _extractFilterPanel.Children.Add(fb);
            }
            sheetRight.Children.Add(_extractFilterPanel);

            // Task inline text filters: All · Quest Items · ★ Pinned
            _taskFilterPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            string[][] tFilters = new string[][]
            {
                new string[] { "all", "All" },
                new string[] { "quest_item", "Quest Items" },
                new string[] { "pinned", "★ Pinned" }
            };
            for (int i = 0; i < tFilters.Length; i++)
            {
                if (i > 0) _taskFilterPanel.Children.Add(CreateInlineDot());
                string captured = tFilters[i][0];
                Button tb = CreateInlineTextButton(tFilters[i][1], 10.5, FontWeights.SemiBold);
                tb.Click += delegate { _taskFilter = captured; RefreshMapAndLists(); };
                _taskFilterButtons[captured] = tb;
                _taskFilterPanel.Children.Add(tb);
            }
            sheetRight.Children.Add(_taskFilterPanel);

            _keyFilterPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            foreach (string which in new string[] { "all", "quest" })
            {
                string captured = which;
                if (which == "quest") _keyFilterPanel.Children.Add(CreateInlineDot());
                Button kb = CreateInlineTextButton(which == "all" ? "All" : "Quest keys", 10.5, FontWeights.SemiBold);
                kb.Click += delegate { _keyFilter = captured; RefreshMapAndLists(); };
                _keyFilterButtons[which] = kb;
                _keyFilterPanel.Children.Add(kb);
            }
            sheetRight.Children.Add(_keyFilterPanel);

            sheetRight.Children.Add(CreateVerticalHairline(8));

            Button collapseBtn = CreateInlineTextButton("⌄", 15, FontWeights.Bold);
            collapseBtn.Foreground = TextSecondaryBrush;
            collapseBtn.Padding = new Thickness(4, 0, 2, 2);
            collapseBtn.ToolTip = "Collapse drawer";
            collapseBtn.Click += delegate { SetSheetExpanded(false); };
            sheetRight.Children.Add(collapseBtn);

            sheetTopBar.Children.Add(sheetRight);

            // Typographic Tabs on Left (with 2px active underline)
            StackPanel leftTabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _tabExtractsBtn = CreateTabButton("Extracts (0)", out _tabExtractsText, out _tabExtractsUnderline);
            _tabExtractsBtn.Click += delegate
            {
                _activeBottomTab = "extracts";
                RefreshMapAndLists();
            };
            leftTabs.Children.Add(_tabExtractsBtn);

            _tabTasksBtn = CreateTabButton("★ Tasks & Quests (0)", out _tabTasksText, out _tabTasksUnderline);
            _tabTasksBtn.Margin = new Thickness(16, 0, 0, 0);
            _tabTasksBtn.Click += delegate
            {
                _activeBottomTab = "tasks";
                RefreshMapAndLists();
            };
            leftTabs.Children.Add(_tabTasksBtn);

            _tabKeysBtn = CreateTabButton("Keys (0)", out _tabKeysText, out _tabKeysUnderline);
            _tabKeysBtn.Margin = new Thickness(16, 0, 0, 0);
            _tabKeysBtn.Click += delegate
            {
                _activeBottomTab = "keys";
                RefreshMapAndLists();
            };
            leftTabs.Children.Add(_tabKeysBtn);

            sheetTopBar.Children.Add(leftTabs);
            Grid.SetRow(sheetTopBar, 0);
            _expandedSheetGrid.Children.Add(sheetTopBar);

            // 2.1 Hairline Divider
            Rectangle sheetDivider = new Rectangle
            {
                Height = 1,
                Fill = DividerHairlineBrush,
                Margin = new Thickness(0, 0, 0, 6)
            };
            Grid.SetRow(sheetDivider, 1);
            _expandedSheetGrid.Children.Add(sheetDivider);

            // 2.2 Frameless Search Input (Tasks tab only)
            _taskSearchContainer = new Grid
            {
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = Visibility.Collapsed
            };
            Border searchBg = new Border
            {
                Background = BgSearchBrush,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(0)
            };
            Grid searchInner = new Grid();

            _taskSearchBox = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = TextPrimaryBrush,
                CaretBrush = AppleYellowBrush,
                BorderThickness = new Thickness(0),
                FontSize = 11.5,
                Padding = new Thickness(10, 6, 26, 6),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Filter tasks, quest items, or buildings (e.g. dorms, watch, mole, gas)"
            };
            _taskSearchPlaceholder = new TextBlock
            {
                Text = "Search tasks, quest items, or buildings (e.g. dorms, watch, mole, gas)...",
                FontSize = 11,
                Foreground = TextMutedBrush,
                Margin = new Thickness(11, 0, 26, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _taskSearchClearBtn = CreateInlineTextButton("×", 12, FontWeights.Bold);
            _taskSearchClearBtn.Foreground = TextMutedBrush;
            _taskSearchClearBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _taskSearchClearBtn.VerticalAlignment = VerticalAlignment.Center;
            _taskSearchClearBtn.Margin = new Thickness(0, 0, 8, 0);
            _taskSearchClearBtn.Visibility = Visibility.Collapsed;
            _taskSearchClearBtn.Click += delegate { _taskSearchBox.Text = ""; };

            _taskSearchBox.TextChanged += delegate
            {
                string typed = (_taskSearchBox.Text ?? "").Trim();
                if (_activeBottomTab == "keys") _keySearchQuery = typed;
                else _taskSearchQuery = typed;
                bool empty = string.IsNullOrEmpty(_taskSearchBox.Text);
                _taskSearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                _taskSearchClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                RedrawMapCanvas();
                RebuildBottomList();
            };

            searchInner.Children.Add(_taskSearchBox);
            searchInner.Children.Add(_taskSearchPlaceholder);
            searchInner.Children.Add(_taskSearchClearBtn);
            searchBg.Child = searchInner;
            _taskSearchContainer.Children.Add(searchBg);

            Grid.SetRow(_taskSearchContainer, 2);
            _expandedSheetGrid.Children.Add(_taskSearchContainer);

            // 2.3 Scrollable Flat Hairline-Separated Rows
            ScrollViewer scroller = new ScrollViewer
            {
                MaxHeight = 290,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 4, 0)
            };
            _bottomListPanel = new StackPanel();
            scroller.Content = _bottomListPanel;
            Grid.SetRow(scroller, 3);
            _expandedSheetGrid.Children.Add(scroller);

            Grid.SetRow(_expandedSheetGrid, 2);
            dockRoot.Children.Add(_expandedSheetGrid);

            _bottomDockBorder.Child = dockRoot;
            return _bottomDockBorder;
        }

        private void SetSheetExpanded(bool expanded)
        {
            if (_isSheetExpanded == expanded) return;
            _isSheetExpanded = expanded;

            if (_isSheetExpanded)
            {
                CloseMapPopover();
                _compactDockGrid.Visibility = Visibility.Collapsed;
                _expandedSheetGrid.Visibility = Visibility.Visible;
                AnimateFadeIn(_expandedSheetGrid);
                RebuildBottomList();
            }
            else
            {
                _expandedSheetGrid.Visibility = Visibility.Collapsed;
                _compactDockGrid.Visibility = Visibility.Visible;
                AnimateFadeIn(_compactDockGrid);
            }
        }

        private void ToggleMapPopover()
        {
            if (_isMapPopoverOpen) CloseMapPopover();
            else OpenMapPopover();
        }

        private void OpenMapPopover()
        {
            if (_maps == null || _maps.Count == 0) return;
            _isMapPopoverOpen = true;
            RebuildMapPopover();
            _popoverBackdrop.Visibility = Visibility.Visible;
            _mapPopoverBorder.Visibility = Visibility.Visible;
            AnimateFadeIn(_mapPopoverBorder);
        }

        private void CloseMapPopover()
        {
            _isMapPopoverOpen = false;
            if (_popoverBackdrop != null) _popoverBackdrop.Visibility = Visibility.Collapsed;
            if (_mapPopoverBorder != null) _mapPopoverBorder.Visibility = Visibility.Collapsed;
        }

        private void RebuildMapPopover()
        {
            if (_mapPopoverGrid == null) return;
            _mapPopoverGrid.Children.Clear();

            foreach (TarkovMapData m in _maps)
            {
                TarkovMapData captured = m;
                bool active = (_activeMap != null && string.Equals(m.NormalizedName, _activeMap.NormalizedName, StringComparison.OrdinalIgnoreCase));
                bool isLiveRaidMap = (!string.IsNullOrEmpty(_liveRaidMapNormalizedName) &&
                                      string.Equals(m.NormalizedName, _liveRaidMapNormalizedName, StringComparison.OrdinalIgnoreCase));

                Border item = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(3),
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(1.0)
                };

                SolidColorBrush restBg;
                if (active && isLiveRaidMap)
                {
                    restBg = BgPillLiveBrush;
                    item.BorderBrush = BorderGreenLiveBrush;
                }
                else if (active)
                {
                    restBg = BgRowSelectedYellowBrush;
                    item.BorderBrush = BorderYellowBrush;
                }
                else if (isLiveRaidMap)
                {
                    restBg = BrushFromHex("#1830D158");
                    item.BorderBrush = BrushFromHex("#5530D158");
                }
                else
                {
                    restBg = BgPopoverItemBrush;
                    item.BorderBrush = Brushes.Transparent;
                }
                item.Background = restBg;

                SolidColorBrush capturedRestBg = restBg;
                item.MouseEnter += delegate { if (!active) item.Background = BgPopoverHoverBrush; };
                item.MouseLeave += delegate { item.Background = capturedRestBg; };

                DockPanel rowDock = new DockPanel();
                TextBlock metaCount = new TextBlock
                {
                    Text = string.Format("{0}q", m.Tasks.Count),
                    FontSize = 9,
                    Foreground = TextMutedBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                DockPanel.SetDock(metaCount, Dock.Right);
                rowDock.Children.Add(metaCount);

                StackPanel nameStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (isLiveRaidMap)
                {
                    nameStack.Children.Add(new Ellipse
                    {
                        Width = 7,
                        Height = 7,
                        Fill = AppleGreenBrush,
                        Margin = new Thickness(0, 1, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                nameStack.Children.Add(new TextBlock
                {
                    Text = m.Name,
                    FontSize = 11.5,
                    FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = (active && isLiveRaidMap) ? AppleGreenBrush : (active ? AppleYellowBrush : (isLiveRaidMap ? AppleGreenBrush : TextPrimaryBrush)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                rowDock.Children.Add(nameStack);
                item.Child = rowDock;

                item.MouseLeftButtonUp += delegate
                {
                    bool changed = (_activeMap == null || !string.Equals(_activeMap.NormalizedName, captured.NormalizedName, StringComparison.OrdinalIgnoreCase));
                    _activeMap = captured;
                    _mapLocked = true; // Selecting a map locks it so moving mid-raid stays on that map!
                    _selectedKey = null;
                    _selectedExtract = null;
                    _selectedTask = null;
                    if (changed && !string.Equals(_liveRaidMapNormalizedName, captured.NormalizedName, StringComparison.OrdinalIgnoreCase))
                    {
                        // User manually switched to a different map -> allow fresh pins on this map
                        _liveRaidMapNormalizedName = captured.NormalizedName;
                        _lastLocation = null;
                        _lastPinUtc = null;
                        _raidTrail.Clear();
                        _detectReason = "MANUAL LOCK";
                    }
                    _state.SelectedMapName = captured.Name;
                    StateStore.Save(_state);
                    CloseMapPopover();
                    EnsureActiveMapImageLoaded();
                    AdaptWindowSizeForActiveMap(false);
                    RebuildMapPopover();
                    RefreshMapAndLists();
                };

                _mapPopoverGrid.Children.Add(item);
            }
        }

        private void UpdateControlsAppearance()
        {
            if (_lockChipBtn != null)
            {
                _lockChipBtn.Content = _mapLocked ? "LOCKED" : "AUTO";
                _lockChipBtn.Foreground = _mapLocked ? AppleGreenBrush : TextSecondaryBrush;
                _lockChipBtn.Background = _mapLocked ? BgPillLiveBrush : BgPillStandbyBrush;
                _lockChipBtn.BorderBrush = _mapLocked ? BorderGreenLiveBrush : BorderChipBrush;
            }
            if (_autoDeleteBtn != null)
            {
                _autoDeleteBtn.Content = _state.AutoDeleteScreenshots ? "Del:ON" : "Del:OFF";
                _autoDeleteBtn.Foreground = _state.AutoDeleteScreenshots ? AppleYellowBrush : TextSecondaryBrush;
            }
            RefreshPriceButton();
            if (_layerTasksBtn != null)
            {
                _layerTasksBtn.Foreground = _showTasksLayer ? ApplePurpleBrush : TextOffBrush;
            }
            if (_layerBossesBtn != null)
            {
                _layerBossesBtn.Foreground = _showBossesLayer ? AppleRedBrush : TextOffBrush;
            }
            if (_layerHazardsBtn != null)
            {
                _layerHazardsBtn.Foreground = _showHazardsLayer ? AppleOrangeBrush : TextOffBrush;
            }

            if (_layerKeysBtn != null)
            {
                _layerKeysBtn.Foreground = _showKeysLayer ? AppleYellowBrush : TextOffBrush;
            }

            bool onTasksTab = (_activeBottomTab == "tasks");
            bool onKeysTab = (_activeBottomTab == "keys");
            bool onExtractsTab = !onTasksTab && !onKeysTab;
            if (_tabKeysText != null)
            {
                _tabKeysText.Text = string.Format("Keys ({0})", _activeMap != null ? _activeMap.Keys.Count : 0);
                _tabKeysText.Foreground = onKeysTab ? TextPrimaryBrush : TextMutedBrush;
                _tabKeysText.FontWeight = onKeysTab ? FontWeights.Bold : FontWeights.SemiBold;
                _tabKeysUnderline.Background = onKeysTab ? AppleYellowBrush : Brushes.Transparent;
            }
            if (_keyFilterPanel != null) _keyFilterPanel.Visibility = onKeysTab ? Visibility.Visible : Visibility.Collapsed;
            foreach (KeyValuePair<string, Button> kv in _keyFilterButtons)
            {
                bool active = kv.Key == _keyFilter;
                kv.Value.Foreground = active ? AppleYellowBrush : TextMutedBrush;
                kv.Value.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
            }
            if (_taskSearchBox != null && !onExtractsTab)
            {
                // Tasks and Keys share the search box, each with its own text
                string query = onKeysTab ? _keySearchQuery : _taskSearchQuery;
                if (_taskSearchBox.Text.Trim() != query) _taskSearchBox.Text = query;
                _taskSearchPlaceholder.Text = onKeysTab
                    ? "Search keys, rooms, or quests (e.g. dorm, office, pharmacist)..."
                    : "Search tasks, quest items, or buildings (e.g. dorms, watch, mole, gas)...";
                _taskSearchBox.ToolTip = null;
            }
            int taskCount = (_activeMap != null) ? _activeMap.Tasks.Count : 0;
            int exCount = (_activeMap != null) ? _activeMap.Extracts.Count : 0;

            if (_tabExtractsText != null)
            {
                _tabExtractsText.Text = string.Format("Extracts ({0})", exCount);
                _tabExtractsText.Foreground = onExtractsTab ? TextPrimaryBrush : TextMutedBrush;
                _tabExtractsText.FontWeight = onExtractsTab ? FontWeights.Bold : FontWeights.SemiBold;
                _tabExtractsUnderline.Background = onExtractsTab ? AppleYellowBrush : Brushes.Transparent;
            }
            if (_tabTasksText != null)
            {
                _tabTasksText.Text = string.Format("★ Tasks & Quests ({0})", taskCount);
                _tabTasksText.Foreground = onTasksTab ? TextPrimaryBrush : TextMutedBrush;
                _tabTasksText.FontWeight = onTasksTab ? FontWeights.Bold : FontWeights.SemiBold;
                _tabTasksUnderline.Background = onTasksTab ? ApplePurpleBrush : Brushes.Transparent;
            }

            if (_extractFilterPanel != null) _extractFilterPanel.Visibility = onExtractsTab ? Visibility.Visible : Visibility.Collapsed;
            if (_taskFilterPanel != null) _taskFilterPanel.Visibility = onTasksTab ? Visibility.Visible : Visibility.Collapsed;
            if (_taskSearchContainer != null) _taskSearchContainer.Visibility = !onExtractsTab ? Visibility.Visible : Visibility.Collapsed;

            foreach (KeyValuePair<string, Button> kv in _extractFilterButtons)
            {
                if (kv.Key == "raid")
                {
                    kv.Value.IsEnabled = HasRaidExtracts();
                    kv.Value.Content = !HasRaidExtracts() ? "This raid"
                        : _raidExtracts.Extracts.Count == _raidExtracts.Listed ? string.Format("This raid ({0})", _raidExtracts.Listed)
                        : string.Format("This raid ({0} of {1} read)", _raidExtracts.Extracts.Count, _raidExtracts.Listed);
                }
                bool active = kv.Key == (_extractFilter == "raid" && !HasRaidExtracts() ? "pmc" : _extractFilter);
                kv.Value.Foreground = active ? AppleYellowBrush : TextMutedBrush;
                kv.Value.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
            }
            foreach (KeyValuePair<string, Button> kv in _taskFilterButtons)
            {
                bool active = kv.Key == _taskFilter;
                kv.Value.Foreground = active ? ApplePurpleBrush : TextMutedBrush;
                kv.Value.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
            }
        }

        public void RefreshMapAndLists()
        {
            UpdateControlsAppearance();
            UpdateLiveIndicatorsAndBanner();
            UpdateCompactDockSummary();
            RedrawMapCanvas();
            if (_isSheetExpanded)
            {
                RebuildBottomList();
            }
        }

        // Alias kept for compatibility with external callers
        public void RefreshMapAndExtracts()
        {
            RefreshMapAndLists();
        }

        private void UpdateLiveIndicatorsAndBanner()
        {
            if (_activeMap == null) return;

            bool onLiveMap = IsViewingLiveRaidMap();
            bool hasPos = HasLivePositionOnActiveMap();
            bool hasRoute = (_selectedExtract != null || _selectedTask != null || _selectedKey != null);

            if (_mapDropdownLabel != null)
            {
                _mapDropdownLabel.Text = _activeMap.Name + " ▾";
            }

            // Bottom Dock border highlight when routing
            if (_bottomDockBorder != null)
            {
                _bottomDockBorder.BorderBrush = hasRoute ? BorderYellowBrush : BorderStandbyBrush;
                if (_bottomDockShadow != null)
                {
                    _bottomDockShadow.Color = hasRoute ? ColorFromHex("#FFFFD60A") : Colors.Black;
                    _bottomDockShadow.Opacity = hasRoute ? 0.22 : 0.68;
                }
            }

            if (!hasPos)
            {
                // Outer frame border (unless currently flashing)
                if (!_isFlashing)
                {
                    if (_outerFrameBorder != null)
                    {
                        _outerFrameBorder.BorderBrush = onLiveMap ? BorderGreenLiveBrush : BorderStandbyBrush;
                        _outerFrameBorder.BorderThickness = new Thickness(1.25);
                    }
                    if (_outerShadow != null)
                    {
                        _outerShadow.Color = onLiveMap ? ColorFromHex("#FF30D158") : Colors.Black;
                        _outerShadow.Opacity = onLiveMap ? 0.22 : 0.72;
                    }
                    if (_topNotchBorder != null)
                    {
                        _topNotchBorder.BorderBrush = onLiveMap ? BorderGreenNotchBrush : BorderStandbyBrush;
                    }
                    if (_topNotchShadow != null)
                    {
                        _topNotchShadow.Color = onLiveMap ? ColorFromHex("#FF30D158") : Colors.Black;
                        _topNotchShadow.Opacity = onLiveMap ? 0.22 : 0.65;
                    }
                    if (_notchStatusDot != null)
                    {
                        _notchStatusDot.Fill = onLiveMap ? AppleGreenBrush : TextMutedBrush;
                    }
                    if (_notchDotGlow != null)
                    {
                        _notchDotGlow.Color = ColorFromHex("#FF30D158");
                        _notchDotGlow.Opacity = onLiveMap ? 0.85 : 0.0;
                    }
                }

                if (onLiveMap)
                {
                    _notchThreatText.Text = _mapLocked ? "LOCKED" : "LIVE";
                    _notchThreatText.Foreground = AppleGreenBrush;
                    _notchSubLeftText.Text = "Raid loaded · Press screenshot key";
                    _notchSubLeftText.Foreground = AppleGreenBrush;
                }
                else
                {
                    _notchThreatText.Text = "STANDBY";
                    _notchThreatText.Foreground = TextMutedBrush;
                    _notchSubLeftText.Text = "Preview · Screenshot to pin spawn";
                    _notchSubLeftText.Foreground = TextSecondaryBrush;
                }

                _notchSubRightText.Text = string.Format("{0} quests · {1} extracts", _activeMap.Tasks.Count, _activeMap.Extracts.Count);
                return;
            }

            // Live pinned position on active map
            double bearing = _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg);
            string compass = BearingToCardinal(bearing);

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
                if (d > 35.0 && d < nearestEnemyDist)
                {
                    nearestEnemyDist = d;
                    nearestEnemy = sp;
                }
            }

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
                    ? string.Format("{0:0}m to {1}", nearestExDist, nearestEx.Name)
                    : "Pinned";
            }

            bool closeThreat = (nearestEnemy != null && nearestEnemyDist < 100.0);

            if (nearestEnemy != null && nearestEnemyDist < 220.0)
            {
                double enemyBrg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, nearestEnemy.X, nearestEnemy.Z);
                _notchThreatText.Text = string.Format("PMC {0:0}m {1}", nearestEnemyDist, BearingToCardinal(enemyBrg));
                _notchThreatText.Foreground = closeThreat ? AppleRedBrush : AppleOrangeBrush;
            }
            else
            {
                _notchThreatText.Text = _mapLocked ? "LOCKED" : "LIVE";
                _notchThreatText.Foreground = AppleGreenBrush;
            }

            _notchSubLeftText.Text = string.Format("Facing {0} ({1:0}°) · ({2:0}, {3:0})",
                compass, bearing, _lastLocation.X, _lastLocation.Z);
            _notchSubLeftText.Foreground = closeThreat ? AppleYellowBrush : AppleGreenBrush;

            if (zoneLabel.Length > 28)
            {
                zoneLabel = zoneLabel.Substring(0, 27).TrimEnd() + "…";
            }
            string pingSuffix = _raidTrail.Count == 1 ? " · 1 ping" : string.Format(" · {0} pings", _raidTrail.Count);
            _notchSubRightText.Text = zoneLabel + pingSuffix;

            if (!_isFlashing)
            {
                if (_outerFrameBorder != null)
                {
                    _outerFrameBorder.BorderBrush = BorderGreenLiveBrush;
                    _outerFrameBorder.BorderThickness = new Thickness(1.25);
                }
                if (_outerShadow != null)
                {
                    _outerShadow.Color = ColorFromHex("#FF30D158");
                    _outerShadow.Opacity = 0.24;
                }
                if (_topNotchBorder != null)
                {
                    _topNotchBorder.BorderBrush = closeThreat ? BorderYellowBrush : BorderGreenNotchBrush;
                }
                if (_topNotchShadow != null)
                {
                    _topNotchShadow.Color = closeThreat ? ColorFromHex("#FFFFD60A") : ColorFromHex("#FF30D158");
                    _topNotchShadow.Opacity = 0.26;
                }
                if (_notchStatusDot != null)
                {
                    _notchStatusDot.Fill = closeThreat ? AppleYellowBrush : AppleGreenBrush;
                }
                if (_notchDotGlow != null)
                {
                    _notchDotGlow.Color = closeThreat ? ColorFromHex("#FFFFD60A") : ColorFromHex("#FF30D158");
                    _notchDotGlow.Opacity = 0.90;
                }
            }
        }

        private void UpdateCompactDockSummary()
        {
            if (_activeMap == null || _compactExtractTitle == null) return;

            bool hasPos = HasLivePositionOnActiveMap();
            double myBearing = hasPos ? _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg) : 0;

            // --- Left Half: Selected or Nearest Extract ---
            List<MapExtractPoint> extracts = GetFilteredExtracts();
            MapExtractPoint displayEx = _selectedExtract;
            if (displayEx == null && extracts.Count > 0) displayEx = extracts[0];

            if (_selectedKey != null)
            {
                _compactExtractDot.Fill = _selectedKey.IsQuestKey ? ApplePurpleBrush : AppleYellowBrush;
                _compactExtractTitle.Text = _selectedKey.Name;
                _compactExtractDist.Text = hasPos ? LockDirectionText(ClosestLock(_selectedKey)) : "";
                _compactExtractDist.Foreground = AppleYellowBrush;
                _compactExtractSub.Text = _selectedKey.IsQuestKey ? _selectedKey.QuestText : "Not a quest key · " + _selectedKey.Description;
            }
            else if (displayEx != null)
            {
                bool isRouted = (_selectedExtract == displayEx);
                SolidColorBrush factionBrush = displayEx.Faction == "pmc"
                    ? AppleGreenBrush
                    : (displayEx.Faction == "scav" ? AppleCyanBrush : AppleYellowBrush);

                _compactExtractDot.Fill = factionBrush;
                _compactExtractTitle.Text = displayEx.Name;

                if (hasPos)
                {
                    double dist = Dist2D(_lastLocation.X, _lastLocation.Z, displayEx.X, displayEx.Z);
                    double brg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, displayEx.X, displayEx.Z);
                    string turn = RelativeTurnText(myBearing, brg);

                    _compactExtractDist.Text = string.Format("{0:0}m {1}", dist, BearingToCardinal(brg));
                    _compactExtractDist.Foreground = isRouted ? AppleYellowBrush : factionBrush;

                    string prefix = isRouted ? "ROUTED · " : "";
                    _compactExtractSub.Text = string.Format("{0}{1} · {2} · Click for all {3}",
                        prefix, displayEx.Faction.ToUpperInvariant(), turn, _activeMap.Extracts.Count);
                }
                else
                {
                    _compactExtractDist.Text = string.Format("{0}", _activeMap.Extracts.Count);
                    _compactExtractDist.Foreground = isRouted ? AppleYellowBrush : factionBrush;

                    string prefix = isRouted ? "ROUTED · " : "";
                    _compactExtractSub.Text = string.Format("{0}{1} · Click for all {2} extracts",
                        prefix, displayEx.Faction.ToUpperInvariant(), _activeMap.Extracts.Count);
                }
            }
            else
            {
                _compactExtractDot.Fill = TextMutedBrush;
                _compactExtractTitle.Text = "No matching extracts";
                _compactExtractDist.Text = "0";
                _compactExtractDist.Foreground = TextMutedBrush;
                _compactExtractSub.Text = "Click to adjust extract filter";
            }

            // --- Right Half: Selected, Pinned, or Nearest Quest ---
            MapTaskSpot displayTask = _selectedTask;
            if (displayTask == null && _activeMap.Tasks.Count > 0)
            {
                displayTask = PickFeaturedTask(hasPos);
            }

            if (displayTask != null)
            {
                bool isRouted = (_selectedTask == displayTask);
                bool isPinned = _pinnedTasks.Contains(displayTask.UniqueKey);
                bool isQuestItem = (displayTask.Kind == "quest_item");

                _compactTaskIcon.Text = (isQuestItem || isPinned) ? "★" : "◆";
                _compactTaskIcon.Foreground = (isQuestItem || isPinned || isRouted) ? AppleYellowBrush : ApplePurpleBrush;
                _compactTaskTitle.Text = displayTask.TaskName;

                string kindOrItem = !string.IsNullOrEmpty(displayTask.QuestItemName)
                    ? displayTask.QuestItemName
                    : (isQuestItem ? "Quest Item" : (displayTask.Kind == "plant_mark" ? "Plant / Mark" : "Locate"));

                if (hasPos)
                {
                    double dist = Dist2D(_lastLocation.X, _lastLocation.Z, displayTask.X, displayTask.Z);
                    double brg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, displayTask.X, displayTask.Z);
                    string turn = RelativeTurnText(myBearing, brg);

                    _compactTaskDist.Text = string.Format("{0:0}m {1}", dist, BearingToCardinal(brg));
                    _compactTaskDist.Foreground = (isQuestItem || isPinned || isRouted) ? AppleYellowBrush : ApplePurpleBrush;
                    _compactTaskSub.Text = string.Format("{0} · {1} · {2} tasks", kindOrItem, turn, _activeMap.Tasks.Count);
                }
                else
                {
                    _compactTaskDist.Text = string.Format("{0}", _activeMap.Tasks.Count);
                    _compactTaskDist.Foreground = (isQuestItem || isPinned || isRouted) ? AppleYellowBrush : ApplePurpleBrush;
                    _compactTaskSub.Text = string.Format("{0} · Click for all {1} tasks", kindOrItem, _activeMap.Tasks.Count);
                }
            }
            else
            {
                _compactTaskIcon.Text = "★";
                _compactTaskIcon.Foreground = TextMutedBrush;
                _compactTaskTitle.Text = "No tasks on map";
                _compactTaskDist.Text = "0";
                _compactTaskDist.Foreground = TextMutedBrush;
                _compactTaskSub.Text = "Click to browse tasks";
            }
        }

        private MapTaskSpot PickFeaturedTask(bool hasPos)
        {
            MapTaskSpot bestPinned = null;
            double bestPinnedDist = double.MaxValue;
            MapTaskSpot bestQuestItem = null;
            double bestQuestDist = double.MaxValue;
            MapTaskSpot bestAny = null;
            double bestAnyDist = double.MaxValue;

            foreach (MapTaskSpot ts in _activeMap.Tasks)
            {
                double d = hasPos ? Dist2D(_lastLocation.X, _lastLocation.Z, ts.X, ts.Z) : 0.0;
                bool isPinned = _pinnedTasks.Contains(ts.UniqueKey);

                if (isPinned && (bestPinned == null || (hasPos && d < bestPinnedDist)))
                {
                    bestPinned = ts;
                    bestPinnedDist = d;
                }
                if (ts.Kind == "quest_item" && (bestQuestItem == null || (hasPos && d < bestQuestDist)))
                {
                    bestQuestItem = ts;
                    bestQuestDist = d;
                }
                if (bestAny == null || (hasPos && d < bestAnyDist))
                {
                    bestAny = ts;
                    bestAnyDist = d;
                }
            }

            if (bestPinned != null) return bestPinned;
            if (hasPos && bestAny != null) return bestAny;
            if (bestQuestItem != null) return bestQuestItem;
            return bestAny;
        }

        // ==================== MAP CANVAS RENDERING ====================

        private class TaskBuildingCluster
        {
            public double CenterX;
            public double CenterZ;
            public bool HasQuestItem;
            public bool HasPinned;
            public bool HasSelected;
            public List<MapTaskSpot> Spots = new List<MapTaskSpot>();
        }

        private List<MapTaskSpot> GetVisibleTasksForMap()
        {
            List<MapTaskSpot> list = new List<MapTaskSpot>();
            if (_activeMap == null) return list;

            string q = _taskSearchQuery;
            bool hasQuery = !string.IsNullOrEmpty(q);
            bool filterPinned = (_activeBottomTab == "tasks" && _taskFilter == "pinned");
            bool filterQuestItems = (_activeBottomTab == "tasks" && _taskFilter == "quest_item");

            foreach (MapTaskSpot ts in _activeMap.Tasks)
            {
                bool isPinned = _pinnedTasks.Contains(ts.UniqueKey);
                if (filterPinned && !isPinned) continue;
                if (filterQuestItems && ts.Kind != "quest_item") continue;
                if (hasQuery)
                {
                    bool hit = (ts.TaskName != null && ts.TaskName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (ts.ObjectiveText != null && ts.ObjectiveText.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (ts.QuestItemName != null && ts.QuestItemName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }
                list.Add(ts);
            }
            return list;
        }

        private void RedrawMapCanvas()
        {
            if (_mapCanvas == null || _activeMap == null) return;
            _mapCanvas.Children.Clear();

            double cw = _mapCanvas.ActualWidth;
            double ch = _mapCanvas.ActualHeight;
            if (cw < 80 || ch < 80) return;

            bool hasPos = HasLivePositionOnActiveMap();
            MapVisualMeta meta = MapImageService.GetMeta(_activeMap.NormalizedName);
            BitmapImage mapBmp = MapImageService.TryGetCachedInMemory(_activeMap.NormalizedName);

            double topPad = CanvasTopSafePad;
            double bottomPad = CanvasBottomSafePad;

            Func<double, double, Point> toCanvas = null;

            if (meta != null)
            {
                double imgW = (mapBmp != null && mapBmp.PixelWidth > 0) ? mapBmp.PixelWidth : meta.CropWidth;
                double imgH = (mapBmp != null && mapBmp.PixelHeight > 0) ? mapBmp.PixelHeight : meta.CropHeight;
                if (imgW < 1) imgW = 1000;
                if (imgH < 1) imgH = 1000;

                if (_viewMapName != _activeMap.NormalizedName)
                {
                    _viewMapName = _activeMap.NormalizedName;
                    ResetView();
                }
                UpdateMapPlacement(imgW / imgH);
                double drawW = _drawW, drawH = _drawH, drawLeft = _drawLeft, drawTop = _drawTop;
                if (_zoomResetBtn != null)
                {
                    _zoomResetBtn.Content = _zoom.ToString("0.#") + "×";
                    _zoomResetBtn.Foreground = _zoom > 1.01 ? AppleYellowBrush : TextSecondaryBrush;
                }

                if (mapBmp != null)
                {
                    Image img = new Image
                    {
                        Source = GetMapSource(mapBmp, drawW),
                        Width = drawW,
                        Height = drawH,
                        Stretch = Stretch.Fill,
                        Opacity = 0.92,
                        IsHitTestVisible = false
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    Canvas.SetLeft(img, drawLeft);
                    Canvas.SetTop(img, drawTop);
                    _mapCanvas.Children.Add(img);

                    Rectangle scrim = new Rectangle
                    {
                        Width = drawW,
                        Height = drawH,
                        Fill = BrushFromHex("#1C000000"),
                        IsHitTestVisible = false
                    };
                    Canvas.SetLeft(scrim, drawLeft);
                    Canvas.SetTop(scrim, drawTop);
                    _mapCanvas.Children.Add(scrim);
                }
                else
                {
                    DrawFallbackGrid(cw, ch);
                }

                double capturedLeft = drawLeft, capturedTop = drawTop, capturedW = drawW, capturedH = drawH;
                toCanvas = delegate(double worldX, double worldZ)
                {
                    double u, v;
                    meta.WorldToImageUV(worldX, worldZ, out u, out v);
                    return new Point(capturedLeft + u * capturedW, capturedTop + v * capturedH);
                };
            }
            else
            {
                DrawFallbackGrid(cw, ch);
                toCanvas = BuildBoundsFallbackProjector(cw, ch, hasPos);
                if (toCanvas == null) return;
            }

            // 1. Minefield & Sniper Hazard Polygons
            if (_showHazardsLayer && _activeMap.Hazards.Count > 0)
            {
                foreach (MapHazardZone hz in _activeMap.Hazards)
                {
                    if (hz.Outline.Count < 3) continue;
                    Polygon poly = new Polygon
                    {
                        Fill = BrushFromHex("#34FF453A"),
                        Stroke = BrushFromHex("#BBFF453A"),
                        StrokeThickness = 1.2,
                        StrokeDashArray = new DoubleCollection { 3, 2 },
                        ToolTip = hz.HazardType == "minefield" ? "LANDMINES — Keep Out!" : "SNIPER BORDER — Keep Out!"
                    };
                    foreach (WorldPoint2D wp in hz.Outline)
                    {
                        poly.Points.Add(toCanvas(wp.X, wp.Z));
                    }
                    _mapCanvas.Children.Add(poly);
                }
            }

            // 2. Task & Quest-Item Building Footprints + Smart Clustered Building Pins
            if ((_showTasksLayer || _selectedTask != null) && _activeMap.Tasks.Count > 0)
            {
                // With the layer off, a task picked from the list is still shown
                List<MapTaskSpot> visibleTasks = _showTasksLayer ? GetVisibleTasksForMap() : new List<MapTaskSpot> { _selectedTask };
                bool focusSubset = (_pinnedTasks.Count > 0 && _taskFilter == "pinned") || !string.IsNullOrEmpty(_taskSearchQuery);

                // Building/room footprint polygons underneath pins (skip >55m sector boxes unless selected/pinned)
                foreach (MapTaskSpot ts in visibleTasks)
                {
                    if (ts.Outline.Count < 3) continue;
                    bool isSel = (_selectedTask == ts);
                    bool isPinned = _pinnedTasks.Contains(ts.UniqueKey);
                    bool isQuestItem = (ts.Kind == "quest_item");

                    if (!isSel && !isPinned)
                    {
                        double ominX = double.MaxValue, omaxX = double.MinValue, ominZ = double.MaxValue, omaxZ = double.MinValue;
                        foreach (WorldPoint2D wp in ts.Outline)
                        {
                            if (wp.X < ominX) ominX = wp.X; if (wp.X > omaxX) omaxX = wp.X;
                            if (wp.Z < ominZ) ominZ = wp.Z; if (wp.Z > omaxZ) omaxZ = wp.Z;
                        }
                        if ((omaxX - ominX) > 55.0 || (omaxZ - ominZ) > 55.0) continue;
                    }

                    Polygon bldgPoly = new Polygon { IsHitTestVisible = false };
                    if (isSel)
                    {
                        bldgPoly.Fill = BrushFromHex("#66FFD60A");
                        bldgPoly.Stroke = AppleYellowBrush;
                        bldgPoly.StrokeThickness = 2.0;
                    }
                    else if (isPinned)
                    {
                        bldgPoly.Fill = isQuestItem ? BrushFromHex("#55FFD60A") : BrushFromHex("#48BF5AF2");
                        bldgPoly.Stroke = isQuestItem ? AppleYellowBrush : ApplePurpleBrush;
                        bldgPoly.StrokeThickness = 1.6;
                    }
                    else
                    {
                        bldgPoly.Fill = isQuestItem ? BrushFromHex("#36FFD60A") : BrushFromHex("#2EBF5AF2");
                        bldgPoly.Stroke = isQuestItem ? BrushFromHex("#AAFFD60A") : BrushFromHex("#99BF5AF2");
                        bldgPoly.StrokeThickness = 1.1;
                    }

                    foreach (WorldPoint2D wp in ts.Outline)
                    {
                        bldgPoly.Points.Add(toCanvas(wp.X, wp.Z));
                    }
                    _mapCanvas.Children.Add(bldgPoly);
                }

                // Cluster task spots within 24m into clean building badges
                List<TaskBuildingCluster> clusters = new List<TaskBuildingCluster>();
                foreach (MapTaskSpot ts in visibleTasks)
                {
                    TaskBuildingCluster matched = null;
                    foreach (TaskBuildingCluster cl in clusters)
                    {
                        if (Dist2D(cl.CenterX, cl.CenterZ, ts.X, ts.Z) <= 24.0)
                        {
                            matched = cl;
                            break;
                        }
                    }
                    if (matched == null)
                    {
                        matched = new TaskBuildingCluster { CenterX = ts.X, CenterZ = ts.Z };
                        clusters.Add(matched);
                    }
                    matched.Spots.Add(ts);
                    if (ts.Kind == "quest_item") matched.HasQuestItem = true;
                    if (_pinnedTasks.Contains(ts.UniqueKey)) matched.HasPinned = true;
                    if (_selectedTask == ts) matched.HasSelected = true;
                }

                foreach (TaskBuildingCluster cl in clusters)
                {
                    TaskBuildingCluster capturedCluster = cl;
                    Point p = toCanvas(cl.CenterX, cl.CenterZ);
                    if (p.X < -20 || p.X > cw + 20 || p.Y < -20 || p.Y > ch + 20) continue;

                    StringBuilder tip = new StringBuilder();
                    tip.AppendLine(cl.HasQuestItem ? "★ QUEST ITEM / TASK BUILDING" : "◆ TASK BUILDING");
                    int shown = 0;
                    foreach (MapTaskSpot s in cl.Spots)
                    {
                        if (shown >= 8) { tip.AppendLine(string.Format("  ... +{0} more tasks", cl.Spots.Count - shown)); break; }
                        string itemTag = !string.IsNullOrEmpty(s.QuestItemName) ? (" [" + s.QuestItemName + "]") : "";
                        tip.AppendLine("• " + s.TaskName + itemTag);
                        if (!string.IsNullOrEmpty(s.ObjectiveText)) tip.AppendLine("   " + s.ObjectiveText);
                        shown++;
                    }

                    SolidColorBrush badgeBg = cl.HasSelected ? AppleYellowBrush : (cl.HasQuestItem ? BrushFromHex("#E6F5B800") : BrushFromHex("#DCBF5AF2"));
                    SolidColorBrush badgeFg = (cl.HasSelected || cl.HasQuestItem) ? Brushes.Black : Brushes.White;
                    string icon = cl.HasQuestItem ? "★" : "◆";
                    string labelText = cl.Spots.Count > 1 ? (icon + cl.Spots.Count) : icon;

                    Border pin = new Border
                    {
                        Background = badgeBg,
                        BorderBrush = (cl.HasSelected || cl.HasPinned) ? Brushes.White : Brushes.Black,
                        BorderThickness = new Thickness((cl.HasSelected || cl.HasPinned) ? 1.5 : 1.0),
                        CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(cl.Spots.Count > 1 ? 4 : 3.5, 0.5, cl.Spots.Count > 1 ? 4 : 3.5, 0.5),
                        Cursor = Cursors.Hand,
                        ToolTip = tip.ToString().TrimEnd(),
                        Child = new TextBlock
                        {
                            Text = labelText,
                            FontSize = (cl.HasSelected || cl.HasPinned) ? 9.5 : 8.0,
                            FontWeight = FontWeights.Bold,
                            Foreground = badgeFg
                        }
                    };
                    pin.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        _selectedKey = null;
                        _selectedExtract = null;
                        _selectedTask = capturedCluster.Spots[0];
                        _activeBottomTab = "tasks";
                        RefreshMapAndLists();
                    };
                    pin.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(pin, p.X - pin.DesiredSize.Width * 0.5);
                    Canvas.SetTop(pin, p.Y - pin.DesiredSize.Height * 0.5);
                    _mapCanvas.Children.Add(pin);

                    if (cl.HasSelected || cl.HasPinned || (focusSubset && clusters.Count <= 12))
                    {
                        MapTaskSpot primarySpot = cl.HasSelected ? _selectedTask : cl.Spots[0];
                        string title = !string.IsNullOrEmpty(primarySpot.QuestItemName)
                            ? (primarySpot.TaskName + " · " + primarySpot.QuestItemName)
                            : primarySpot.TaskName;
                        if (title.Length > 36) title = title.Substring(0, 35) + "…";

                        Border tLbl = new Border
                        {
                            Background = BrushFromHex("#EC000000"),
                            BorderBrush = cl.HasQuestItem ? AppleYellowBrush : ApplePurpleBrush,
                            BorderThickness = new Thickness(1.0),
                            CornerRadius = new CornerRadius(6),
                            Padding = new Thickness(5.5, 1.5, 5.5, 1.5),
                            IsHitTestVisible = false,
                            Child = new TextBlock
                            {
                                Text = title,
                                FontSize = 8.5,
                                FontWeight = FontWeights.Bold,
                                Foreground = cl.HasQuestItem ? AppleYellowBrush : BrushFromHex("#FFE5B8FF")
                            }
                        };
                        tLbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        double lx = Math.Max(10, Math.Min(cw - tLbl.DesiredSize.Width - 10, p.X + 9));
                        double ly = Math.Max(topPad + 2, Math.Min(ch - bottomPad - 18, p.Y - 11));
                        Canvas.SetLeft(tLbl, lx);
                        Canvas.SetTop(tLbl, ly);
                        _mapCanvas.Children.Add(tLbl);
                    }
                }
            }

            // 3. Boss Spawn Zones
            if (_showBossesLayer && _activeMap.BossZones.Count > 0)
            {
                foreach (MapBossZone bz in _activeMap.BossZones)
                {
                    Point p = toCanvas(bz.X, bz.Z);
                    if (p.X < -20 || p.X > cw + 20 || p.Y < -20 || p.Y > ch + 20) continue;

                    Ellipse ring = new Ellipse
                    {
                        Width = 22,
                        Height = 22,
                        Fill = BrushFromHex("#24FF453A"),
                        Stroke = BrushFromHex("#BBFF453A"),
                        StrokeThickness = 1.2,
                        StrokeDashArray = new DoubleCollection { 2, 2 },
                        ToolTip = string.Format("Boss Zone: {0} ({1:0}% chance){2}",
                            bz.BossName, bz.SpawnChance * 100.0,
                            string.IsNullOrEmpty(bz.ZoneName) ? "" : (" · " + bz.ZoneName))
                    };
                    Canvas.SetLeft(ring, p.X - 11);
                    Canvas.SetTop(ring, p.Y - 11);
                    _mapCanvas.Children.Add(ring);

                    Border bTag = new Border
                    {
                        Background = BrushFromHex("#D8220808"),
                        BorderBrush = BrushFromHex("#AAFF453A"),
                        BorderThickness = new Thickness(0.8),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(4, 0.5, 4, 0.5),
                        IsHitTestVisible = false,
                        Child = new TextBlock
                        {
                            Text = string.Format("{0} {1:0}%", bz.BossName, bz.SpawnChance * 100.0),
                            FontSize = 7.5,
                            FontWeight = FontWeights.Bold,
                            Foreground = BrushFromHex("#FFFF6961")
                        }
                    };
                    bTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(bTag, Math.Max(10, Math.Min(cw - bTag.DesiredSize.Width - 10, p.X - bTag.DesiredSize.Width * 0.5)));
                    Canvas.SetTop(bTag, Math.Max(topPad + 2, Math.Min(ch - bottomPad - 16, p.Y + 11)));
                    _mapCanvas.Children.Add(bTag);
                }
            }

            // 4. PMC Spawns (nearby enemy spawns 35m-180m highlighted in Apple Orange)
            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                Point p = toCanvas(sp.X, sp.Z);
                if (p.X < -20 || p.X > cw + 20 || p.Y < -20 || p.Y > ch + 20) continue;

                double spDist = hasPos ? Dist2D(_lastLocation.X, _lastLocation.Z, sp.X, sp.Z) : 9999.0;
                bool nearDanger = (hasPos && spDist > 35.0 && spDist <= 180.0);

                if (nearDanger)
                {
                    Ellipse dangerHalo = new Ellipse
                    {
                        Width = 15,
                        Height = 15,
                        Fill = BrushFromHex("#38FF9F0A"),
                        Stroke = AppleOrangeBrush,
                        StrokeThickness = 1.0,
                        IsHitTestVisible = false
                    };
                    Canvas.SetLeft(dangerHalo, p.X - 7.5);
                    Canvas.SetTop(dangerHalo, p.Y - 7.5);
                    _mapCanvas.Children.Add(dangerHalo);
                }

                Ellipse dot = new Ellipse
                {
                    Width = nearDanger ? 7.0 : 4.5,
                    Height = nearDanger ? 7.0 : 4.5,
                    Fill = nearDanger ? AppleOrangeBrush : BrushFromHex("#77D1D1D6"),
                    Stroke = Brushes.Black,
                    StrokeThickness = 0.8,
                    ToolTip = string.IsNullOrEmpty(sp.ZoneName) ? "PMC Spawn" : ("PMC Spawn: " + sp.ZoneName)
                };
                Canvas.SetLeft(dot, p.X - dot.Width * 0.5);
                Canvas.SetTop(dot, p.Y - dot.Height * 0.5);
                _mapCanvas.Children.Add(dot);
            }

            // 5. Extracts
            List<MapExtractPoint> visibleExtracts = GetFilteredExtracts();
            HashSet<string> labeledNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (MapExtractPoint ex in visibleExtracts)
            {
                MapExtractPoint capturedEx = ex;
                Point p = toCanvas(ex.X, ex.Z);
                if (p.X < -30 || p.X > cw + 30 || p.Y < -30 || p.Y > ch + 30) continue;

                bool isSel = (_selectedExtract != null && _selectedExtract == ex);
                SolidColorBrush color = ex.Faction == "pmc" ? AppleGreenBrush : (ex.Faction == "scav" ? AppleCyanBrush : AppleYellowBrush);

                Ellipse dot = new Ellipse
                {
                    Width = isSel ? 13 : 9,
                    Height = isSel ? 13 : 9,
                    Fill = color,
                    Stroke = isSel ? Brushes.White : Brushes.Black,
                    StrokeThickness = isSel ? 1.8 : 1.2,
                    Cursor = Cursors.Hand,
                    ToolTip = ex.Name + " (" + ex.Faction.ToUpperInvariant() + ")"
                };
                dot.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _selectedTask = null;
                    _selectedKey = null;
                    _selectedExtract = capturedEx;
                    _activeBottomTab = "extracts";
                    RefreshMapAndLists();
                };
                Canvas.SetLeft(dot, p.X - dot.Width * 0.5);
                Canvas.SetTop(dot, p.Y - dot.Height * 0.5);
                _mapCanvas.Children.Add(dot);

                if (labeledNames.Add(ex.Name) || isSel)
                {
                    Border lblBox = new Border
                    {
                        Background = isSel ? BrushFromHex("#EC000000") : BrushFromHex("#CC05070A"),
                        BorderBrush = isSel ? AppleYellowBrush : BrushFromHex("#38FFFFFF"),
                        BorderThickness = new Thickness(isSel ? 1.0 : 0.6),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(4.5, 1, 4.5, 1),
                        IsHitTestVisible = false,
                        Child = new TextBlock
                        {
                            Text = ex.Name,
                            FontSize = isSel ? 9.5 : 8.0,
                            FontWeight = isSel ? FontWeights.Bold : FontWeights.SemiBold,
                            Foreground = isSel ? Brushes.White : color
                        }
                    };
                    lblBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double lx = Math.Max(10, Math.Min(cw - lblBox.DesiredSize.Width - 10, p.X + 7));
                    double ly = Math.Max(topPad + 2, Math.Min(ch - bottomPad - 18, p.Y - 9));
                    Canvas.SetLeft(lblBox, lx);
                    Canvas.SetTop(lblBox, ly);
                    _mapCanvas.Children.Add(lblBox);
                }
            }

            // 6. Locked doors and cars
            DrawKeyLocks(toCanvas, cw, ch, topPad, bottomPad);

            // 7. Dashed Route Line to Selected Extract, Task Building or Key
            if (hasPos && (_selectedExtract != null || _selectedTask != null || _selectedKey != null))
            {
                Point pYou = toCanvas(_lastLocation.X, _lastLocation.Z);
                MapLock keyLock = _selectedKey != null ? ClosestLock(_selectedKey) : null;
                Point pDst = keyLock != null ? toCanvas(keyLock.X, keyLock.Z) : _selectedExtract != null
                    ? toCanvas(_selectedExtract.X, _selectedExtract.Z)
                    : toCanvas(_selectedTask.X, _selectedTask.Z);
                SolidColorBrush routeColor = (_selectedExtract != null || keyLock != null)
                    ? AppleYellowBrush
                    : (_selectedTask.Kind == "quest_item" ? AppleYellowBrush : ApplePurpleBrush);

                _mapCanvas.Children.Add(new Line
                {
                    X1 = pYou.X, Y1 = pYou.Y, X2 = pDst.X, Y2 = pDst.Y,
                    Stroke = BrushFromHex("#CC000000"), StrokeThickness = 4.5, IsHitTestVisible = false
                });
                _mapCanvas.Children.Add(new Line
                {
                    X1 = pYou.X, Y1 = pYou.Y, X2 = pDst.X, Y2 = pDst.Y,
                    Stroke = routeColor, StrokeThickness = 2.2,
                    StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false
                });
            }
            else if (hasPos && visibleExtracts.Count > 0)
            {
                // Nothing picked: dotted line to the closest extract (the list is sorted by distance)
                Point pYou = toCanvas(_lastLocation.X, _lastLocation.Z);
                Point pDst = toCanvas(visibleExtracts[0].X, visibleExtracts[0].Z);
                foreach (bool outline in new bool[] { true, false })
                {
                    double size = outline ? 6.5 : 4.0;
                    _mapCanvas.Children.Add(new Line
                    {
                        X1 = pYou.X, Y1 = pYou.Y, X2 = pDst.X, Y2 = pDst.Y,
                        Stroke = outline ? BrushFromHex("#CC000000") : AppleGreenBrush, StrokeThickness = size,
                        StrokeDashArray = new DoubleCollection { 0, 9.0 / size }, // Gaps are counted in line widths
                        StrokeDashCap = PenLineCap.Round, IsHitTestVisible = false
                    });
                }
            }

            // 8. Glowing YOU Pin + Exact Projected Vision Cone
            if (hasPos)
            {
                Point pYou = toCanvas(_lastLocation.X, _lastLocation.Z);
                double yawRad = _lastLocation.WorldYawDeg * Math.PI / 180.0;
                Point pAhead = toCanvas(_lastLocation.X + Math.Sin(yawRad) * 14.0, _lastLocation.Z + Math.Cos(yawRad) * 14.0);
                double radCenter = Math.Atan2(pAhead.Y - pYou.Y, pAhead.X - pYou.X);

                double coneLen = 48.0;
                double spread = 24.0 * Math.PI / 180.0;

                Polygon cone = new Polygon
                {
                    Fill = BrushFromHex("#55FFD60A"),
                    Stroke = BrushFromHex("#CCFFD60A"),
                    StrokeThickness = 1.2,
                    IsHitTestVisible = false
                };
                cone.Points.Add(pYou);
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter - spread) * coneLen, pYou.Y + Math.Sin(radCenter - spread) * coneLen));
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter + spread) * coneLen, pYou.Y + Math.Sin(radCenter + spread) * coneLen));
                _mapCanvas.Children.Add(cone);

                Ellipse outerPulse = new Ellipse
                {
                    Width = 30, Height = 30,
                    Fill = BrushFromHex("#28FFD60A"),
                    Stroke = BrushFromHex("#AAFFD60A"),
                    StrokeThickness = 1.2,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(outerPulse, pYou.X - 15);
                Canvas.SetTop(outerPulse, pYou.Y - 15);
                _mapCanvas.Children.Add(outerPulse);

                Ellipse centerDot = new Ellipse
                {
                    Width = 11, Height = 11,
                    Fill = AppleYellowBrush, Stroke = Brushes.Black, StrokeThickness = 1.8,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(centerDot, pYou.X - 5.5);
                Canvas.SetTop(centerDot, pYou.Y - 5.5);
                _mapCanvas.Children.Add(centerDot);

                Border youBadge = new Border
                {
                    Background = AppleYellowBrush,
                    BorderBrush = Brushes.Black,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(5, 1, 5, 1),
                    IsHitTestVisible = false,
                    Child = new TextBlock { Text = "YOU", FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = Brushes.Black }
                };
                Canvas.SetLeft(youBadge, pYou.X - 15);
                Canvas.SetTop(youBadge, pYou.Y + 11);
                _mapCanvas.Children.Add(youBadge);
            }

            // 9. Loading Indicator Pill (only while map tiles/SVG are downloading for the first time)
            if (_isLoadingActiveMapImage && mapBmp == null)
            {
                Border loadingPill = new Border
                {
                    Background = BgIslandBrush,
                    BorderBrush = BorderYellowBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(14, 7, 14, 7),
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = "Downloading " + _activeMap.Name + " map artwork (cached after first load)...",
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = AppleYellowBrush
                    }
                };
                loadingPill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(loadingPill, (cw - loadingPill.DesiredSize.Width) * 0.5);
                Canvas.SetTop(loadingPill, Math.Max(topPad + 16, ch - bottomPad - loadingPill.DesiredSize.Height - 16));
                _mapCanvas.Children.Add(loadingPill);
            }
        }

        private BitmapSource _smallMap;
        private BitmapImage _smallMapFor;

        // Shrinking the full 4096px image on every frame is slow, so the zoomed-out view uses a smaller copy
        private BitmapSource GetMapSource(BitmapImage full, double drawW)
        {
            const double smallWidth = 1400.0;
            if (full.PixelWidth <= smallWidth || drawW > smallWidth) return full;
            if (_smallMapFor != full)
            {
                double k = smallWidth / full.PixelWidth;
                BitmapSource scaled = new TransformedBitmap(full, new ScaleTransform(k, k));
                _smallMap = new CachedBitmap(scaled, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                _smallMap.Freeze();
                _smallMapFor = full;
            }
            return _smallMap;
        }

        private void DrawFallbackGrid(double cw, double ch)
        {
            SolidColorBrush gridBrush = BrushFromHex("#14FFFFFF");
            for (double gx = 40; gx < cw; gx += 48)
                _mapCanvas.Children.Add(new Line { X1 = gx, Y1 = 0, X2 = gx, Y2 = ch, Stroke = gridBrush, StrokeThickness = 1, IsHitTestVisible = false });
            for (double gy = 40; gy < ch; gy += 48)
                _mapCanvas.Children.Add(new Line { X1 = 0, Y1 = gy, X2 = cw, Y2 = gy, Stroke = gridBrush, StrokeThickness = 1, IsHitTestVisible = false });
        }

        private Func<double, double, Point> BuildBoundsFallbackProjector(double cw, double ch, bool hasPos)
        {
            double minE = double.MaxValue, maxE = double.MinValue;
            double minN = double.MaxValue, maxN = double.MinValue;
            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                double ex, ny; _activeMap.WorldToNorthUp(sp.X, sp.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            foreach (MapExtractPoint ep in _activeMap.Extracts)
            {
                double ex, ny; _activeMap.WorldToNorthUp(ep.X, ep.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            if (hasPos)
            {
                double ex, ny; _activeMap.WorldToNorthUp(_lastLocation.X, _lastLocation.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            if (minE >= maxE || minN >= maxN) return null;

            double availW = Math.Max(40.0, cw - CanvasSideSafePad * 2.0 - 40.0);
            double availH = Math.Max(40.0, ch - CanvasTopSafePad - CanvasBottomSafePad - 20.0);
            double spanE = Math.Max(40.0, maxE - minE);
            double spanN = Math.Max(40.0, maxN - minN);
            double scale = Math.Min(availW / spanE, availH / spanN);
            double offsetX = (cw - spanE * scale) * 0.5;
            double offsetY = CanvasTopSafePad + (ch - CanvasTopSafePad - CanvasBottomSafePad - spanN * scale) * 0.5;

            return delegate(double worldX, double worldZ)
            {
                double ex, ny; _activeMap.WorldToNorthUp(worldX, worldZ, out ex, out ny);
                return new Point(offsetX + (ex - minE) * scale, offsetY + (maxN - ny) * scale);
            };
        }

        // ==================== EXPANDED SHEET LISTS (EXTRACTS / TASKS) ====================

        private List<MapExtractPoint> GetFilteredExtracts()
        {
            List<MapExtractPoint> list = new List<MapExtractPoint>();
            if (_activeMap == null) return list;

            bool raidOnly = _extractFilter == "raid" && HasRaidExtracts();
            foreach (MapExtractPoint ex in raidOnly ? _raidExtracts.Extracts : _activeMap.Extracts)
            {
                if ((_extractFilter == "pmc" || (_extractFilter == "raid" && !raidOnly)) && ex.Faction != "pmc" && ex.Faction != "shared") continue;
                if (_extractFilter == "scav" && ex.Faction != "scav" && ex.Faction != "shared") continue;
                list.Add(ex);
            }

            if (HasLivePositionOnActiveMap())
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

        private void RebuildBottomList()
        {
            if (_bottomListPanel == null) return;
            _bottomListPanel.Children.Clear();
            if (_activeMap == null) return;

            if (_activeBottomTab == "tasks")
            {
                RebuildTaskList();
            }
            else if (_activeBottomTab == "keys")
            {
                RebuildKeyList();
            }
            else
            {
                RebuildExtractList();
            }
        }

        // ==================== KEYS ====================

        private List<MapKey> GetFilteredKeys()
        {
            List<MapKey> list = new List<MapKey>();
            if (_activeMap == null) return list;
            foreach (MapKey k in _activeMap.Keys)
            {
                if (_keyFilter == "quest" && !k.IsQuestKey) continue;
                if (_keySearchQuery.Length > 0 &&
                    (k.Name + " " + k.ShortName + " " + k.Description + " " + k.QuestText).IndexOf(_keySearchQuery, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(k);
            }

            bool hasPos = HasLivePositionOnActiveMap();
            list.Sort(delegate(MapKey a, MapKey b)
            {
                int c = hasPos ? LockDistance(ClosestLock(a)).CompareTo(LockDistance(ClosestLock(b))) : 0;
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private double LockDistance(MapLock l)
        {
            return Dist2D(_lastLocation.X, _lastLocation.Z, l.X, l.Z);
        }

        // The first one while your position is unknown
        private MapLock ClosestLock(MapKey key)
        {
            MapLock best = key.Locks[0];
            if (!HasLivePositionOnActiveMap()) return best;
            foreach (MapLock l in key.Locks)
            {
                if (LockDistance(l) < LockDistance(best)) best = l;
            }
            return best;
        }

        private string LockDirectionText(MapLock l)
        {
            double up = l.Y - _lastLocation.Y;
            return string.Format("{0:0}m {1}{2}", LockDistance(l),
                BearingToCardinal(BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, l.X, l.Z)),
                Math.Abs(up) < 2.5 ? "" : string.Format(" · {0:0}m {1}", Math.Abs(up), up > 0 ? "up" : "down"));
        }

        private void SelectKey(MapKey key, bool zoomToLock)
        {
            _selectedExtract = null;
            _selectedTask = null;
            _selectedKey = key;
            MapVisualMeta meta = MapImageService.GetMeta(_activeMap.NormalizedName);
            if (zoomToLock && meta != null)
            {
                MapLock l = ClosestLock(key);
                _viewMapName = _activeMap.NormalizedName;
                if (_zoom < 5) _zoom = 5;
                meta.WorldToImageUV(l.X, l.Z, out _viewU, out _viewV);
            }
            RefreshMapAndLists();
        }

        private void DrawKeyLocks(Func<double, double, Point> toCanvas, double cw, double ch, double topPad, double bottomPad)
        {
            bool showAll = _showKeysLayer || (_isSheetExpanded && _activeBottomTab == "keys");
            List<MapKey> keys = showAll ? GetFilteredKeys() : new List<MapKey>();
            if (_selectedKey != null)
            {
                keys.Remove(_selectedKey);
                keys.Add(_selectedKey); // Last, so it is on top
            }
            foreach (MapKey key in keys)
            {
                MapKey captured = key;
                bool isSel = key == _selectedKey;
                SolidColorBrush color = key.IsQuestKey ? ApplePurpleBrush : AppleYellowBrush;
                foreach (MapLock l in key.Locks)
                {
                    Point p = toCanvas(l.X, l.Z);
                    if (p.X < -30 || p.X > cw + 30 || p.Y < -30 || p.Y > ch + 30) continue;
                    double size = isSel ? 12 : 8;
                    Rectangle mark = new Rectangle
                    {
                        Width = size,
                        Height = size,
                        RadiusX = 2,
                        RadiusY = 2,
                        Fill = color,
                        Stroke = isSel ? Brushes.White : Brushes.Black,
                        StrokeThickness = isSel ? 1.8 : 1.2,
                        Cursor = Cursors.Hand,
                        ToolTip = key.Name + (l.IsTrunk ? " (car trunk)" : "") + (key.IsQuestKey ? "\n" + key.QuestText : "")
                    };
                    mark.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        _activeBottomTab = "keys";
                        SelectKey(captured, false);
                    };
                    Canvas.SetLeft(mark, p.X - size * 0.5);
                    Canvas.SetTop(mark, p.Y - size * 0.5);
                    _mapCanvas.Children.Add(mark);

                    if (!isSel) continue;
                    Border label = new Border
                    {
                        Background = BrushFromHex("#EC000000"),
                        BorderBrush = color,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(4.5, 1, 4.5, 1),
                        IsHitTestVisible = false,
                        Child = new TextBlock { Text = key.Name, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White }
                    };
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(label, Math.Max(10, Math.Min(cw - label.DesiredSize.Width - 10, p.X + 10)));
                    Canvas.SetTop(label, Math.Max(topPad + 2, Math.Min(ch - bottomPad - 18, p.Y - 9)));
                    _mapCanvas.Children.Add(label);
                }
            }
        }

        private void RebuildKeyList()
        {
            List<MapKey> keys = GetFilteredKeys();
            if (keys.Count == 0)
            {
                _bottomListPanel.Children.Add(new TextBlock
                {
                    Text = _activeMap.Keys.Count == 0 ? "No key data for " + _activeMap.Name + "." : "No matching keys on " + _activeMap.Name + ".",
                    FontSize = 11.5,
                    Foreground = TextSecondaryBrush,
                    Margin = new Thickness(8, 12, 8, 8)
                });
                return;
            }

            bool hasPos = HasLivePositionOnActiveMap();
            foreach (MapKey key in keys)
            {
                MapKey captured = key;
                Brush restBg = key == _selectedKey ? BgRowSelectedYellowBrush : Brushes.Transparent;
                Border row = new Border
                {
                    Background = restBg,
                    BorderBrush = RowHairlineBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 6, 8, 6),
                    Cursor = Cursors.Hand
                };
                row.MouseEnter += delegate { row.Background = BgRowHoverBrush; };
                row.MouseLeave += delegate { row.Background = restBg; };
                row.MouseLeftButtonUp += delegate
                {
                    SetSheetExpanded(false);
                    SelectKey(captured, true);
                };

                StackPanel stack = new StackPanel();
                DockPanel top = new DockPanel();
                if (hasPos)
                {
                    TextBlock right = new TextBlock
                    {
                        Text = LockDirectionText(ClosestLock(key)),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = TextSecondaryBrush,
                        Margin = new Thickness(12, 0, 0, 0)
                    };
                    DockPanel.SetDock(right, Dock.Right);
                    top.Children.Add(right);
                }
                TextBlock title = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis };
                title.Inlines.Add(key.Name);
                if (key.IsQuestKey) title.Inlines.Add(new System.Windows.Documents.Run("  QUEST") { FontSize = 9.5, Foreground = ApplePurpleBrush });
                if (key.Locks[0].IsTrunk) title.Inlines.Add(new System.Windows.Documents.Run("  CAR TRUNK") { FontSize = 9.5, Foreground = TextMutedBrush });
                if (key.Locks.Count > 1) title.Inlines.Add(new System.Windows.Documents.Run("  " + key.Locks.Count + " LOCKS") { FontSize = 9.5, Foreground = TextMutedBrush });
                top.Children.Add(title);
                stack.Children.Add(top);
                if (key.Description.Length > 0)
                {
                    stack.Children.Add(new TextBlock { Text = key.Description, FontSize = 10.5, Foreground = TextSecondaryBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                }
                if (key.IsQuestKey)
                {
                    stack.Children.Add(new TextBlock { Text = key.QuestText, FontSize = 10.5, Foreground = ApplePurpleBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                }
                row.Child = stack;
                _bottomListPanel.Children.Add(row);
            }
        }

        private void RebuildExtractList()
        {
            bool hasPos = HasLivePositionOnActiveMap();
            List<MapExtractPoint> items = GetFilteredExtracts();
            double myBearing = hasPos ? _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg) : 0;

            if (items.Count == 0)
            {
                _bottomListPanel.Children.Add(new TextBlock
                {
                    Text = "No matching extracts on " + _activeMap.Name + ".",
                    FontSize = 11.5,
                    Foreground = TextSecondaryBrush,
                    Margin = new Thickness(8, 12, 8, 8)
                });
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                MapExtractPoint ex = items[i];
                MapExtractPoint captured = ex;
                bool isSel = (_selectedExtract == ex);
                bool isLast = (i == items.Count - 1);
                SolidColorBrush sideBrush = ex.Faction == "pmc" ? AppleGreenBrush : (ex.Faction == "scav" ? AppleCyanBrush : AppleYellowBrush);
                SolidColorBrush restBg = isSel ? BgRowSelectedYellowBrush : Brushes.Transparent;

                Border row = new Border
                {
                    Background = restBg,
                    BorderBrush = isLast ? Brushes.Transparent : RowHairlineBrush,
                    BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1),
                    Padding = new Thickness(0, 7, 8, 7),
                    Cursor = Cursors.Hand
                };
                SolidColorBrush capturedRestBg = restBg;
                row.MouseEnter += delegate { if (!isSel) row.Background = BgRowHoverBrush; };
                row.MouseLeave += delegate { row.Background = capturedRestBg; };
                row.MouseLeftButtonUp += delegate
                {
                    _selectedTask = null;
                    _selectedKey = null;
                    _selectedExtract = captured;
                    SetSheetExpanded(false);
                    RefreshMapAndLists();
                };

                DockPanel rowHost = new DockPanel();

                // 2.5px Left Accent Bar when selected
                Rectangle accentBar = new Rectangle
                {
                    Width = 2.5,
                    Fill = isSel ? AppleYellowBrush : Brushes.Transparent,
                    Margin = new Thickness(0, -3, 9, -3),
                    RadiusX = 1.25,
                    RadiusY = 1.25
                };
                DockPanel.SetDock(accentBar, Dock.Left);
                rowHost.Children.Add(accentBar);

                DockPanel dock = new DockPanel();
                if (hasPos)
                {
                    double dist = Dist2D(_lastLocation.X, _lastLocation.Z, ex.X, ex.Z);
                    double brg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, ex.X, ex.Z);
                    string turn = RelativeTurnText(myBearing, brg);

                    TextBlock right = new TextBlock
                    {
                        Text = string.Format("{0:0}m {1} · {2}", dist, BearingToCardinal(brg), turn),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = isSel ? AppleYellowBrush : TextSecondaryBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(12, 0, 0, 0)
                    };
                    DockPanel.SetDock(right, Dock.Right);
                    dock.Children.Add(right);
                }

                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = sideBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                left.Children.Add(new TextBlock { Text = ex.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush });
                left.Children.Add(new TextBlock { Text = "  " + ex.Faction.ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = sideBrush, VerticalAlignment = VerticalAlignment.Center });
                dock.Children.Add(left);

                rowHost.Children.Add(dock);
                row.Child = rowHost;
                _bottomListPanel.Children.Add(row);
            }
        }

        private void RebuildTaskList()
        {
            bool hasPos = HasLivePositionOnActiveMap();
            double myBearing = hasPos ? _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg) : 0;
            List<MapTaskSpot> items = GetVisibleTasksForMap();

            // Sort: Pinned first, then Distance from YOU (or Quest Items / Alphabetical)
            items.Sort(delegate(MapTaskSpot a, MapTaskSpot b)
            {
                bool pa = _pinnedTasks.Contains(a.UniqueKey);
                bool pb = _pinnedTasks.Contains(b.UniqueKey);
                if (pa != pb) return pb.CompareTo(pa);
                if (hasPos)
                {
                    double da = Dist2D(_lastLocation.X, _lastLocation.Z, a.X, a.Z);
                    double db = Dist2D(_lastLocation.X, _lastLocation.Z, b.X, b.Z);
                    return da.CompareTo(db);
                }
                bool qa = (a.Kind == "quest_item");
                bool qb = (b.Kind == "quest_item");
                if (qa != qb) return qb.CompareTo(qa);
                return string.Compare(a.TaskName, b.TaskName, StringComparison.OrdinalIgnoreCase);
            });

            if (items.Count == 0)
            {
                _bottomListPanel.Children.Add(new TextBlock
                {
                    Text = "No matching tasks or quest items on " + _activeMap.Name + ".",
                    FontSize = 11.5,
                    Foreground = TextSecondaryBrush,
                    Margin = new Thickness(8, 12, 8, 8)
                });
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                MapTaskSpot ts = items[i];
                MapTaskSpot captured = ts;
                bool isSel = (_selectedTask == ts);
                bool isPinned = _pinnedTasks.Contains(ts.UniqueKey);
                bool isQuestItem = (ts.Kind == "quest_item");
                bool isLast = (i == items.Count - 1);
                SolidColorBrush accent = isQuestItem ? AppleYellowBrush : (ts.Kind == "plant_mark" ? ApplePurpleBrush : AppleBlueBrush);
                SolidColorBrush restBg = isSel
                    ? (isQuestItem ? BgRowSelectedYellowBrush : BgRowSelectedPurpleBrush)
                    : Brushes.Transparent;

                Border row = new Border
                {
                    Background = restBg,
                    BorderBrush = isLast ? Brushes.Transparent : RowHairlineBrush,
                    BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1),
                    Padding = new Thickness(0, 6.5, 8, 6.5),
                    Cursor = Cursors.Hand
                };
                SolidColorBrush capturedRestBg = restBg;
                row.MouseEnter += delegate { if (!isSel) row.Background = BgRowHoverBrush; };
                row.MouseLeave += delegate { row.Background = capturedRestBg; };
                row.MouseLeftButtonUp += delegate
                {
                    _selectedKey = null;
                    _selectedExtract = null;
                    _selectedTask = captured;
                    SetSheetExpanded(false);
                    RefreshMapAndLists();
                };

                DockPanel rowHost = new DockPanel();

                // 2.5px Left Accent Bar when selected (or subtle gold bar when pinned)
                Rectangle accentBar = new Rectangle
                {
                    Width = 2.5,
                    Fill = isSel ? accent : (isPinned ? BrushFromHex("#88FFD60A") : Brushes.Transparent),
                    Margin = new Thickness(0, -3, 8, -3),
                    RadiusX = 1.25,
                    RadiusY = 1.25
                };
                DockPanel.SetDock(accentBar, Dock.Left);
                rowHost.Children.Add(accentBar);

                DockPanel dock = new DockPanel();

                // Right side: distance & turn direction from YOU
                if (hasPos)
                {
                    double dist = Dist2D(_lastLocation.X, _lastLocation.Z, ts.X, ts.Z);
                    double brg = BearingBetween(_activeMap, _lastLocation.X, _lastLocation.Z, ts.X, ts.Z);
                    string turn = RelativeTurnText(myBearing, brg);

                    TextBlock distText = new TextBlock
                    {
                        Text = string.Format("{0:0}m {1} · {2}", dist, BearingToCardinal(brg), turn),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = isSel ? accent : TextSecondaryBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(10, 0, 0, 0)
                    };
                    DockPanel.SetDock(distText, Dock.Right);
                    dock.Children.Add(distText);
                }

                // Star pin toggle button
                Button starBtn = CreateInlineTextButton(isPinned ? "★" : "☆", 13, FontWeights.Bold);
                starBtn.Padding = new Thickness(3, 0, 6, 0);
                starBtn.Margin = new Thickness(0, 0, 4, 0);
                starBtn.VerticalAlignment = VerticalAlignment.Center;
                starBtn.Foreground = isPinned ? AppleYellowBrush : TextOffBrush;
                starBtn.ToolTip = "Pin/track this quest to keep its building highlighted on the map";
                starBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    if (_pinnedTasks.Contains(captured.UniqueKey)) _pinnedTasks.Remove(captured.UniqueKey);
                    else _pinnedTasks.Add(captured.UniqueKey);
                    SavePinnedTasks();
                    RefreshMapAndLists();
                };
                DockPanel.SetDock(starBtn, Dock.Left);
                dock.Children.Add(starBtn);

                StackPanel textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                StackPanel topLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                topLine.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = accent, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                topLine.Children.Add(new TextBlock { Text = ts.TaskName, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush });

                if (!string.IsNullOrEmpty(ts.QuestItemName))
                {
                    topLine.Children.Add(new TextBlock
                    {
                        Text = "  ·  " + ts.QuestItemName,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = AppleYellowBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    string kindLabel = ts.Kind == "plant_mark" ? "PLANT/MARK" : (isQuestItem ? "QUEST ITEM" : "LOCATE");
                    topLine.Children.Add(new TextBlock
                    {
                        Text = "  " + kindLabel,
                        FontSize = 9,
                        Foreground = accent,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                textCol.Children.Add(topLine);
                if (!string.IsNullOrEmpty(ts.ObjectiveText))
                {
                    textCol.Children.Add(new TextBlock
                    {
                        Text = ts.ObjectiveText,
                        FontSize = 10,
                        Foreground = TextSecondaryBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(12, 1, 0, 0)
                    });
                }
                dock.Children.Add(textCol);

                rowHost.Children.Add(dock);
                row.Child = rowHost;
                _bottomListPanel.Children.Add(row);
            }
        }

        // ==================== GEOMETRY & COMPASS HELPERS ====================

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

        // ==================== COMPACT DYNAMIC ISLAND WIDGET BUILDERS ====================

        private static Rectangle CreateVerticalHairline(double marginX)
        {
            return new Rectangle
            {
                Width = 1,
                Height = 12,
                Fill = DividerHairlineBrush,
                Margin = new Thickness(marginX, 0, marginX, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static TextBlock CreateInlineDot()
        {
            return new TextBlock
            {
                Text = "·",
                FontSize = 11,
                Foreground = TextOffBrush,
                Margin = new Thickness(5, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private Button CreateFlatButton(object content, Thickness padding, double cornerRadius)
        {
            Button btn = new Button
            {
                Content = content,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = padding,
                Cursor = Cursors.Hand,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;

            btn.MouseEnter += delegate { btn.Background = BgRowHoverBrush; };
            btn.MouseLeave += delegate { btn.Background = Brushes.Transparent; };
            return btn;
        }

        private Button CreateInlineTextButton(string text, double fontSize, FontWeight weight)
        {
            Button btn = new Button
            {
                Content = text,
                FontSize = fontSize,
                FontWeight = weight,
                Background = Brushes.Transparent,
                Foreground = TextSecondaryBrush,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private Button CreateChipPillButton(string text, double fontSize)
        {
            Button btn = new Button
            {
                Content = text,
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                Background = BgPillStandbyBrush,
                Foreground = TextSecondaryBrush,
                BorderBrush = BorderChipBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Cursor = Cursors.Hand,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private Button CreateTabButton(string initialText, out TextBlock textBlock, out Border underline)
        {
            StackPanel stack = new StackPanel();
            textBlock = new TextBlock
            {
                Text = initialText,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextMutedBrush,
                Margin = new Thickness(0, 0, 0, 4)
            };
            underline = new Border
            {
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = Brushes.Transparent
            };
            stack.Children.Add(textBlock);
            stack.Children.Add(underline);

            return CreateFlatButton(stack, new Thickness(2, 1, 2, 0), 6);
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
