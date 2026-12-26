using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TarkovOverlay
{
    public class OverlayWindow : Window
    {
        private const int HOTKEY_TOGGLE_MAP = 9000;
        private const int HOTKEY_TOGGLE_PAUSE = 9001;
        private const int HOTKEY_DEBUG_SNAPSHOT = 9002;
        private const int HOTKEY_SCAN_MODDED_GUN = 9003;

        // Style #2: Apple Dynamic Island Capsule Palette
        private static readonly SolidColorBrush BgIslandBrush = BrushFromHex("#F8000000");
        private static readonly SolidColorBrush DividerBrush = BrushFromHex("#24FFFFFF");
        private static readonly SolidColorBrush BorderYellowBrush = BrushFromHex("#CCFFD60A");
        private static readonly SolidColorBrush BorderCyanBrush = BrushFromHex("#4564D2FF");
        private static readonly SolidColorBrush BorderMutedBrush = BrushFromHex("#30FFFFFF");

        private static readonly SolidColorBrush AppleYellowBrush = BrushFromHex("#FFFFD60A");
        private static readonly SolidColorBrush AppleYellowSoftBrush = BrushFromHex("#FFC9B458");
        private static readonly SolidColorBrush AppleCyanBrush = BrushFromHex("#FF64D2FF");
        private static readonly SolidColorBrush AppleSlateBrush = BrushFromHex("#FFD1D1D6");
        private static readonly SolidColorBrush AppleRedBrush = BrushFromHex("#FFFF453A");

        private static readonly SolidColorBrush TextPrimaryBrush = BrushFromHex("#FFFFFFFF");
        private static readonly SolidColorBrush TextSecondaryBrush = BrushFromHex("#FFAEAEB2");
        private static readonly SolidColorBrush TextMutedBrush = BrushFromHex("#FF8E8E93");

        private readonly OverlayState _state;
        private readonly HoverOcrScanner _scanner;
        private readonly ScreenshotWatcher _screenshotWatcher;
        private readonly TarkovLogWatcher _logWatcher;
        private readonly ExtractListReader _extractReader;
        private readonly MapWindow _mapWindow;

        private HwndSource _hwndSource;
        private IntPtr _hwnd;
        private Forms.NotifyIcon _trayIcon;
        private Forms.ToolStripMenuItem _pvpMenuItem;
        private Forms.ToolStripMenuItem _pveMenuItem;
        private Forms.ToolStripMenuItem _pauseMenuItem;

        private DispatcherTimer _cursorFollowTimer;
        private DispatcherTimer _autoRefreshTimer;
        private CancellationTokenSource _scanCts;

        private volatile ItemMatcher _matcher;
        private volatile bool _isPaused;
        private volatile bool _isPreviewActive;

        private FleaItemResult _currentItem;
        private int _matchedCursorX;
        private int _matchedCursorY;
        private DateTime _previewEndUtc = DateTime.MinValue;
        private bool _wasVisible;

        // Dynamic Island UI Elements
        private Border _islandBorder;
        private DropShadowEffect _islandShadow;
        private Ellipse _statusDot;
        private TextBlock _itemNameText;
        private TextBlock _primaryPriceText;
        private TextBlock _primarySubLeftText;
        private TextBlock _primarySubRightText;
        private Rectangle _dividerLine;
        private DockPanel _secondaryRow;
        private TextBlock _secondaryLeftText;
        private TextBlock _secondaryRightText;
        private TextBlock _extraHintText;

        private readonly bool _showMapOnStart;

        public OverlayWindow(bool showMapOnStart)
        {
            _showMapOnStart = showMapOnStart;
            _state = StateStore.Load();
            _scanner = new HoverOcrScanner();
            _isPaused = !_state.HoverPricesEnabled;
            _mapWindow = new MapWindow(_state);
            _mapWindow.PriceToggleRequested += TogglePause;

            _screenshotWatcher = new ScreenshotWatcher();
            _screenshotWatcher.AutoDeleteAfterRead = _state.AutoDeleteScreenshots;
            _screenshotWatcher.LocationDetected += OnScreenshotLocationDetected;
            _mapWindow.AutoDeleteChanged += delegate(bool enabled)
            {
                _screenshotWatcher.AutoDeleteAfterRead = enabled;
            };

            _extractReader = new ExtractListReader(delegate(List<string> lines)
            {
                return Dispatcher.Invoke(new Func<bool>(delegate { return _mapWindow.ApplyExtractList(lines); }));
            });
            _screenshotWatcher.ReadPicture = _extractReader.ReadScreenshot;

            _logWatcher = new TarkovLogWatcher();
            _logWatcher.RaidStarting += _extractReader.WatchRaidStart;
            _logWatcher.RaidMapDetected += OnLogRaidMapDetected;
            _logWatcher.RaidEnded += OnLogRaidEnded;

            Title = "EFT Dynamic Island Overlay";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            IsHitTestVisible = false;
            FontFamily = new FontFamily("Segoe UI");

            Opacity = 0;
            Left = -2000;
            Top = -2000;

            BuildDynamicIslandUi();
            InitTrayIcon();
            InitTimers();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            Color color = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }

            int exStyle = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
            int overlayStyle = exStyle
                | NativeMethods.WS_EX_TRANSPARENT
                | NativeMethods.WS_EX_NOACTIVATE
                | NativeMethods.WS_EX_TOOLWINDOW
                | NativeMethods.WS_EX_LAYERED;
            NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, overlayStyle);

            try
            {
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
            catch { }

            NativeMethods.RegisterHotKey(_hwnd, HOTKEY_TOGGLE_MAP, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F7);
            NativeMethods.RegisterHotKey(_hwnd, HOTKEY_TOGGLE_PAUSE, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F8);
            NativeMethods.RegisterHotKey(_hwnd, HOTKEY_DEBUG_SNAPSHOT, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F9);
            NativeMethods.RegisterHotKey(_hwnd, HOTKEY_SCAN_MODDED_GUN, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F10);
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (_currentItem == null)
            {
                HideTooltip();
            }
            LoadCatalogAsync(false);
            LoadMapsAsync();
            if (_showMapOnStart) _mapWindow.ShowWhenReady();
            if (!_scanner.IsAvailable)
            {
                ShowTrayBalloon("Item detection is off", "Windows has no OCR language installed. Add one in Settings > Time & language > Language, then restart the overlay.");
            }
            _screenshotWatcher.Start();
            _logWatcher.Start();
            StartHoverScannerLoop();
        }

        private void OnScreenshotLocationDetected(ScreenshotLocation loc)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _mapWindow.ApplyScreenshotLocation(loc, true);
            }));
        }

        private void OnLogRaidMapDetected(string normalizedMapName)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _mapWindow.ApplyQueuedMapFromLog(normalizedMapName, true);
            }));
        }

        private void OnLogRaidEnded()
        {
            _extractReader.StopWatching();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _mapWindow.OnRaidEndedFromLog();
            }));
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_TOGGLE_MAP)
                {
                    _mapWindow.ToggleVisible();
                    handled = true;
                }
                else if (id == HOTKEY_TOGGLE_PAUSE)
                {
                    TogglePause();
                    handled = true;
                }
                else if (id == HOTKEY_DEBUG_SNAPSHOT)
                {
                    RunDebugSnapshot();
                    handled = true;
                }
                else if (id == HOTKEY_SCAN_MODDED_GUN)
                {
                    RunModdedGunInspectScan();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_scanCts != null) _scanCts.Cancel();
            if (_cursorFollowTimer != null) _cursorFollowTimer.Stop();
            if (_autoRefreshTimer != null) _autoRefreshTimer.Stop();
            if (_screenshotWatcher != null) _screenshotWatcher.Dispose();
            if (_logWatcher != null) _logWatcher.Dispose();
            StateStore.Save(_state);

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_TOGGLE_MAP);
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_TOGGLE_PAUSE);
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_DEBUG_SNAPSHOT);
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_SCAN_MODDED_GUN);
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_extractReader != null) _extractReader.Dispose();
            if (_scanner != null) _scanner.Dispose();
            if (_mapWindow != null)
            {
                _mapWindow.Hide();
            }
            if (Application.Current != null)
            {
                Application.Current.Shutdown();
            }
        }

        // ==================== DYNAMIC ISLAND CAPSULE UI (STYLE #2) ====================

        private void BuildDynamicIslandUi()
        {
            _islandShadow = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 4,
                Direction = 270,
                Color = Colors.Black,
                Opacity = 0.65
            };

            _islandBorder = new Border
            {
                Background = BgIslandBrush,
                BorderBrush = BorderYellowBrush,
                BorderThickness = new Thickness(1.25),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(16, 11, 16, 11),
                Margin = new Thickness(14),
                MinWidth = 266,
                MaxWidth = 345,
                Effect = _islandShadow
            };

            StackPanel stack = new StackPanel();

            // Row 1: Glowing dot + Item Name (left) | BIG BOLD Price (right)
            DockPanel row1 = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };

            _primaryPriceText = new TextBlock
            {
                Text = "115,000 ₽",
                FontSize = 16.5,
                FontWeight = FontWeights.Bold,
                Foreground = AppleYellowBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            DockPanel.SetDock(_primaryPriceText, Dock.Right);
            row1.Children.Add(_primaryPriceText);

            DockPanel leftTitle = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = AppleYellowBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            };
            DockPanel.SetDock(_statusDot, Dock.Left);
            leftTitle.Children.Add(_statusDot);

            _itemNameText = new TextBlock
            {
                Text = "Water filter",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            leftTitle.Children.Add(_itemNameText);
            row1.Children.Add(leftTitle);
            stack.Children.Add(row1);

            // Row 2: Venue & per-slot summary (left) | Live $ / € conversion (right)
            DockPanel row2 = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            _primarySubRightText = new TextBlock
            {
                Text = "~$685 · ~€622",
                FontSize = 10,
                Foreground = AppleYellowSoftBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(_primarySubRightText, Dock.Right);
            row2.Children.Add(_primarySubRightText);

            _primarySubLeftText = new TextBlock
            {
                Text = "Flea · 58k/slot (1×2)",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = AppleYellowBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            row2.Children.Add(_primarySubLeftText);
            stack.Children.Add(row2);

            // Subtle Apple Hairline Divider
            _dividerLine = new Rectangle
            {
                Height = 1,
                Fill = DividerBrush,
                Margin = new Thickness(0, 0, 0, 7)
            };
            stack.Children.Add(_dividerLine);

            // Row 3: Secondary comparison (Best Trader vs Flea)
            _secondaryRow = new DockPanel();
            _secondaryRightText = new TextBlock
            {
                Text = "32,000 ₽",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(_secondaryRightText, Dock.Right);
            _secondaryRow.Children.Add(_secondaryRightText);

            _secondaryLeftText = new TextBlock
            {
                Text = "Best Trader · Therapist",
                FontSize = 10.5,
                Foreground = TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _secondaryRow.Children.Add(_secondaryLeftText);
            stack.Children.Add(_secondaryRow);

            // Optional Row 4: Gun inspect hint or detected custom mods list
            _extraHintText = new TextBlock
            {
                Text = "",
                FontSize = 9.5,
                Foreground = TextMutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0),
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(_extraHintText);

            _islandBorder.Child = stack;
            Content = _islandBorder;
        }

        private void ApplyTierChrome(bool isYellowLoot, bool isMidLoot)
        {
            if (isYellowLoot)
            {
                _islandBorder.BorderBrush = BorderYellowBrush;
                _islandBorder.BorderThickness = new Thickness(1.25);
                _islandShadow.Color = (Color)ColorConverter.ConvertFromString("#FFFFD60A");
                _islandShadow.Opacity = 0.26;
                _statusDot.Fill = AppleYellowBrush;
            }
            else if (isMidLoot)
            {
                _islandBorder.BorderBrush = BorderCyanBrush;
                _islandBorder.BorderThickness = new Thickness(1.0);
                _islandShadow.Color = Colors.Black;
                _islandShadow.Opacity = 0.65;
                _statusDot.Fill = AppleCyanBrush;
            }
            else
            {
                _islandBorder.BorderBrush = BorderMutedBrush;
                _islandBorder.BorderThickness = new Thickness(1.0);
                _islandShadow.Color = Colors.Black;
                _islandShadow.Opacity = 0.65;
                _statusDot.Fill = TextMutedBrush;
            }
        }

        public void DisplayItemTooltip(FleaItemResult item, int cursorX, int cursorY)
        {
            if (item == null || !item.IsSellableAnywhere)
            {
                HideTooltip();
                return;
            }

            _currentItem = item;
            _matchedCursorX = cursorX;
            _matchedCursorY = cursorY;

            int threshold = _state.HighlightPerSlotThreshold > 0 ? _state.HighlightPerSlotThreshold : 20000;
            bool isYellowLoot = item.BestPricePerSlot >= threshold;
            bool isMidLoot = !isYellowLoot && item.BestPricePerSlot >= (threshold / 2);

            SolidColorBrush tierAccent = isYellowLoot ? AppleYellowBrush : (isMidLoot ? AppleCyanBrush : AppleSlateBrush);
            SolidColorBrush altConvBrush = isYellowLoot ? AppleYellowSoftBrush : TextMutedBrush;

            ApplyTierChrome(isYellowLoot, isMidLoot);

            _itemNameText.Text = item.Name;
            _itemNameText.Foreground = isYellowLoot || isMidLoot ? TextPrimaryBrush : AppleSlateBrush;

            bool traderWins = item.TraderBeatsFlea;
            string modeTag = _state.GameMode == "pve" ? "PvE" : "PvP";
            double usdRate = TarkovApiService.GetUsdToRubRate(_state.GameMode);
            double eurRate = TarkovApiService.GetEurToRubRate(_state.GameMode);

            if (!traderWins && item.HasFleaPrice)
            {
                // FLEA WINS (primary top section = Flea Lowest)
                _primaryPriceText.Text = FormatRub(item.FleaSellPrice);
                _primaryPriceText.Foreground = tierAccent;

                string fleaLabel = item.IsLiveFleaOffer ? "Flea" : "Flea 24h";
                _primarySubLeftText.Text = string.Format("{0} · {1}/slot ({2}×{3}) · {4}",
                    fleaLabel, FormatCompactRub(item.BestPricePerSlot), item.Width, item.Height, modeTag);
                _primarySubLeftText.Foreground = tierAccent;

                _primarySubRightText.Text = string.Format("~${0} · ~€{1}",
                    FormatConvertedCurrency(item.FleaSellPrice / usdRate),
                    FormatConvertedCurrency(item.FleaSellPrice / eurRate));
                _primarySubRightText.Foreground = altConvBrush;
                _primarySubRightText.Visibility = Visibility.Visible;

                // Secondary bottom row = Best of all 9 Traders
                _dividerLine.Visibility = Visibility.Visible;
                _secondaryRow.Visibility = Visibility.Visible;
                if (item.HasTraderPrice)
                {
                    _secondaryLeftText.Text = "Best Trader · " + item.EffectiveBestTraderName;
                    _secondaryLeftText.Foreground = TextMutedBrush;
                    _secondaryRightText.Text = FormatTraderPriceString(item);
                    _secondaryRightText.Foreground = TextSecondaryBrush;
                }
                else
                {
                    _secondaryLeftText.Text = "Best Trader";
                    _secondaryLeftText.Foreground = TextMutedBrush;
                    _secondaryRightText.Text = "None";
                    _secondaryRightText.Foreground = TextMutedBrush;
                }
            }
            else
            {
                // TRADER WINS (or Trader-Only item — primary top section = Best Trader)
                _primaryPriceText.Text = FormatTraderPriceString(item);
                _primaryPriceText.Foreground = tierAccent;

                _primarySubLeftText.Text = string.Format("{0} · {1}/slot ({2}×{3}) · {4}",
                    item.EffectiveBestTraderName, FormatCompactRub(item.BestPricePerSlot), item.Width, item.Height, modeTag);
                _primarySubLeftText.Foreground = tierAccent;

                _primarySubRightText.Text = "";
                _primarySubRightText.Visibility = Visibility.Collapsed;

                // Secondary bottom row = Flea Lowest (with live $ / €) or Not on Flea
                _dividerLine.Visibility = Visibility.Visible;
                _secondaryRow.Visibility = Visibility.Visible;
                if (item.HasFleaPrice)
                {
                    _secondaryLeftText.Text = string.Format("Flea Lowest (~${0} · ~€{1})",
                        FormatConvertedCurrency(item.FleaSellPrice / usdRate),
                        FormatConvertedCurrency(item.FleaSellPrice / eurRate));
                    _secondaryLeftText.Foreground = TextMutedBrush;
                    _secondaryRightText.Text = FormatRub(item.FleaSellPrice);
                    _secondaryRightText.Foreground = TextSecondaryBrush;
                }
                else
                {
                    _secondaryLeftText.Text = "Flea Market";
                    _secondaryLeftText.Foreground = TextMutedBrush;
                    _secondaryRightText.Text = item.IsFleaBanned ? "Not on Flea" : "No offers";
                    _secondaryRightText.Foreground = item.IsFleaBanned ? AppleRedBrush : TextMutedBrush;
                }
            }

            List<string> hints = new List<string>();
            if (item.HasFleaPrice)
            {
                hints.Add(string.Format("Flea after fee ≈ {0} · price seen {1}", FormatRub(item.FleaNetPrice), FormatAge(item.LastScanUtc)));
            }
            if (item.IsGun && !item.IsPreset)
            {
                hints.Add("100% stock build · Inspect gun + F10 for custom mods");
            }
            if (hints.Count > 0)
            {
                _extraHintText.Text = string.Join("\n", hints.ToArray());
                _extraHintText.Visibility = Visibility.Visible;
            }
            else
            {
                _extraHintText.Visibility = Visibility.Collapsed;
            }

            ShowAnimatedNearCursor(cursorX, cursorY);
        }

        public void DisplayModdedGunMechanicCard(ModdedGunMechanicResult gunRes, int cursorX, int cursorY)
        {
            if (gunRes == null)
            {
                HideTooltip();
                return;
            }

            int slots = gunRes.BaseGun != null ? Math.Max(4, gunRes.BaseGun.Slots) : Math.Max(1, gunRes.DetectedMods.Count);
            int perSlot = gunRes.TotalMechanicRub / slots;
            int threshold = _state.HighlightPerSlotThreshold > 0 ? _state.HighlightPerSlotThreshold : 20000;
            bool isYellowLoot = perSlot >= threshold;
            bool isMidLoot = !isYellowLoot && perSlot >= (threshold / 2);

            SolidColorBrush tierAccent = isYellowLoot ? AppleYellowBrush : (isMidLoot ? AppleCyanBrush : AppleSlateBrush);
            ApplyTierChrome(isYellowLoot, isMidLoot);

            _itemNameText.Text = gunRes.BaseGun != null ? gunRes.BaseGun.Name : "Modded Weapon";
            _itemNameText.Foreground = TextPrimaryBrush;

            _primaryPriceText.Text = FormatRub(gunRes.TotalMechanicRub);
            _primaryPriceText.Foreground = tierAccent;

            _primarySubLeftText.Text = string.Format("Mechanic Total · {0}/slot ({1} slots)", FormatCompactRub(perSlot), slots);
            _primarySubLeftText.Foreground = tierAccent;

            double usdRate = TarkovApiService.GetUsdToRubRate(_state.GameMode);
            double eurRate = TarkovApiService.GetEurToRubRate(_state.GameMode);
            _primarySubRightText.Text = string.Format("~${0} · ~€{1}",
                FormatConvertedCurrency(gunRes.TotalMechanicRub / usdRate),
                FormatConvertedCurrency(gunRes.TotalMechanicRub / eurRate));
            _primarySubRightText.Foreground = isYellowLoot ? AppleYellowSoftBrush : TextMutedBrush;
            _primarySubRightText.Visibility = Visibility.Visible;

            _dividerLine.Visibility = Visibility.Visible;
            _secondaryRow.Visibility = Visibility.Visible;
            _secondaryLeftText.Text = string.Format("Base + {0} mods", gunRes.DetectedMods.Count);
            _secondaryLeftText.Foreground = TextMutedBrush;
            _secondaryRightText.Text = string.Format("{0} + {1}", FormatCompactRub(gunRes.BaseGunMechanicRub), FormatCompactRub(gunRes.ModsMechanicRub));
            _secondaryRightText.Foreground = TextSecondaryBrush;

            if (gunRes.DetectedMods.Count > 0)
            {
                List<string> topNames = new List<string>();
                int limit = Math.Min(6, gunRes.DetectedMods.Count);
                for (int i = 0; i < limit; i++)
                {
                    FleaItemResult mod = gunRes.DetectedMods[i];
                    topNames.Add(!string.IsNullOrEmpty(mod.ShortName) ? mod.ShortName : mod.Name);
                }
                string suffix = gunRes.DetectedMods.Count > limit ? string.Format(" +{0} more", gunRes.DetectedMods.Count - limit) : "";
                _extraHintText.Text = "Mods: " + string.Join(", ", topNames.ToArray()) + suffix;
                _extraHintText.Visibility = Visibility.Visible;
            }
            else
            {
                _extraHintText.Text = "No extra mods detected — ensure Inspect mod tiles are visible";
                _extraHintText.Visibility = Visibility.Visible;
            }

            ShowAnimatedNearCursor(cursorX, cursorY);
        }

        private void ShowAnimatedNearCursor(int cursorX, int cursorY)
        {
            bool animateFade = !_wasVisible;
            _wasVisible = true;
            Visibility = Visibility.Visible;
            UpdateLayout();
            PositionNearCursor(cursorX, cursorY);

            if (animateFade)
            {
                DoubleAnimation fade = new DoubleAnimation(0.0, _state.Opacity, new Duration(TimeSpan.FromMilliseconds(110)));
                fade.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                BeginAnimation(Window.OpacityProperty, fade);
            }
            else
            {
                BeginAnimation(Window.OpacityProperty, null);
                Opacity = _state.Opacity;
            }

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    _hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
        }

        private void HideTooltip()
        {
            _currentItem = null;
            _wasVisible = false;
            BeginAnimation(Window.OpacityProperty, null);
            Opacity = 0;
            Visibility = Visibility.Hidden;
        }

        private void PositionNearCursor(int screenX, int screenY)
        {
            double scaleX = 1.0, scaleY = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                Matrix m = src.CompositionTarget.TransformFromDevice;
                scaleX = m.M11;
                scaleY = m.M22;
            }

            double dipX = screenX * scaleX;
            double dipY = screenY * scaleY;

            Drawing.Rectangle boundsPx = Forms.Screen.FromPoint(new Drawing.Point(screenX, screenY)).Bounds;
            double scrLeft = boundsPx.Left * scaleX;
            double scrTop = boundsPx.Top * scaleY;
            double scrRight = boundsPx.Right * scaleX;
            double scrBottom = boundsPx.Bottom * scaleY;

            double w = ActualWidth > 10 ? ActualWidth : 295;
            double h = ActualHeight > 10 ? ActualHeight : 110;

            double targetX = dipX + 8;
            double targetY = dipY - h - 4;

            if (targetY < scrTop + 4) targetY = dipY + 38;
            if (targetX + w > scrRight - 4) targetX = dipX - w - 8;
            if (targetX < scrLeft + 4) targetX = scrLeft + 4;
            if (targetY + h > scrBottom - 4) targetY = scrBottom - h - 4;

            Left = targetX;
            Top = targetY;
        }

        // ==================== LIVE HOVER REFRESH & TIMERS ====================

        private FleaItemResult FindItemById(List<FleaItemResult> items, string id)
        {
            if (items == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, id, StringComparison.OrdinalIgnoreCase)) return items[i];
            }
            return null;
        }

        private void TriggerLiveHoverRefresh(string hoveredItemId, int cursorX, int cursorY)
        {
            string mode = _state.GameMode;
            Task.Run(async delegate
            {
                try
                {
                    CatalogRefreshResult refresh = await TarkovApiService.RefreshIfChangedAsync(mode, false, 3.0);
                    if (refresh.Items == null || _state.GameMode != mode) return;
                    if (!refresh.Changed && _matcher != null) return;

                    ItemMatcher updatedMatcher = new ItemMatcher(refresh.Items);
                    if (_state.GameMode != mode) return;
                    _matcher = updatedMatcher;
                    MemoryTrim.Schedule();

                    FleaItemResult updatedItem = FindItemById(refresh.Items, hoveredItemId);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        string label = mode == "pve" ? "PvE" : "PvP";
                        UpdateTrayTooltip(string.Format("EFT Overlay ({0}) - {1} items (live sync)", label, updatedMatcher.SellableItemCount));
                        if (updatedItem != null && !_isPaused && !_isPreviewActive && _currentItem != null &&
                            string.Equals(_currentItem.Id, updatedItem.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            DisplayItemTooltip(updatedItem, cursorX, cursorY);
                        }
                    }));
                }
                catch { }
            });
        }

        private void InitTimers()
        {
            _cursorFollowTimer = new DispatcherTimer();
            _cursorFollowTimer.Interval = TimeSpan.FromMilliseconds(16);
            _cursorFollowTimer.Tick += delegate
            {
                if (_isPreviewActive)
                {
                    if (DateTime.UtcNow >= _previewEndUtc)
                    {
                        _isPreviewActive = false;
                        HideTooltip();
                        return;
                    }
                    NativeMethods.POINT ptPrev;
                    if (NativeMethods.GetCursorPos(out ptPrev)) PositionNearCursor(ptPrev.X, ptPrev.Y);
                    return;
                }

                if (_currentItem == null) return;

                if (_isPaused || !IsCursorVisible())
                {
                    HideTooltip();
                    return;
                }

                NativeMethods.POINT pt;
                if (NativeMethods.GetCursorPos(out pt))
                {
                    int dx = pt.X - _matchedCursorX;
                    int dy = pt.Y - _matchedCursorY;
                    if (dx * dx + dy * dy > 65 * 65)
                    {
                        HideTooltip();
                        return;
                    }
                    PositionNearCursor(pt.X, pt.Y);
                }
            };
            _cursorFollowTimer.Start();

            _autoRefreshTimer = new DispatcherTimer();
            _autoRefreshTimer.Interval = TimeSpan.FromMinutes(1);
            _autoRefreshTimer.Tick += delegate
            {
                if (_isPaused && _matcher != null) return;
                TriggerLiveHoverRefresh(_currentItem != null ? _currentItem.Id : null, _matchedCursorX, _matchedCursorY);
            };
            _autoRefreshTimer.Start();
        }

        private void StartHoverScannerLoop()
        {
            _scanCts = new CancellationTokenSource();
            CancellationToken ct = _scanCts.Token;

            Task.Run(delegate
            {
                int lastScanX = -9999;
                int lastScanY = -9999;
                DateTime lastMoveUtc = DateTime.UtcNow;
                bool scannedSinceMove = false;
                bool lastScanMatched = false;
                int consecutiveMisses = 0;
                int stillScans = 0;
                long lastHash = 0;
                ItemMatcher lastMatcher = null;

                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        if (_isPaused || _isPreviewActive || _matcher == null || !_scanner.IsAvailable)
                        {
                            lastHash = 0;
                            Thread.Sleep(200);
                            continue;
                        }

                        // Only read the screen while Tarkov is the active window
                        if (!IsCursorVisible() || !NativeMethods.IsTarkovForeground())
                        {
                            lastHash = 0;
                            stillScans = 0;
                            if (_currentItem != null) Dispatcher.BeginInvoke(new Action(HideTooltip));
                            scannedSinceMove = false;
                            lastScanMatched = false;
                            Thread.Sleep(120);
                            continue;
                        }

                        NativeMethods.POINT pt;
                        if (!NativeMethods.GetCursorPos(out pt))
                        {
                            Thread.Sleep(100);
                            continue;
                        }

                        // Keep cursor price tooltips strictly off the 2nd monitor (only your spawn location appears there!)
                        if (Forms.Screen.AllScreens.Length > 1 && !Forms.Screen.FromPoint(new Drawing.Point(pt.X, pt.Y)).Primary)
                        {
                            lastHash = 0;
                            if (_currentItem != null) Dispatcher.BeginInvoke(new Action(HideTooltip));
                            scannedSinceMove = false;
                            lastScanMatched = false;
                            Thread.Sleep(120);
                            continue;
                        }

                        int distSq = (pt.X - lastScanX) * (pt.X - lastScanX) + (pt.Y - lastScanY) * (pt.Y - lastScanY);
                        if (distSq > 25)
                        {
                            lastScanX = pt.X;
                            lastScanY = pt.Y;
                            lastMoveUtc = DateTime.UtcNow;
                            lastHash = 0;
                            stillScans = 0;
                            scannedSinceMove = false;
                            lastScanMatched = false;
                            Thread.Sleep(45);
                            continue;
                        }

                        double msStill = (DateTime.UtcNow - lastMoveUtc).TotalMilliseconds;
                        if (!scannedSinceMove && msStill < 70)
                        {
                            Thread.Sleep(30);
                            continue;
                        }

                        if (scannedSinceMove)
                        {
                            // Quick re-checks while the game's own tooltip fades in, then about once a second
                            int waitMs = stillScans >= 6 ? 900 : (lastScanMatched ? 260 : 110);
                            for (int waited = 0; waited < waitMs; waited += 50)
                            {
                                Thread.Sleep(50);
                                NativeMethods.POINT ptWait;
                                if (NativeMethods.GetCursorPos(out ptWait) &&
                                    (Math.Abs(ptWait.X - lastScanX) > 5 || Math.Abs(ptWait.Y - lastScanY) > 5)) break;
                            }
                            if (ct.IsCancellationRequested || _isPaused || _isPreviewActive || !IsCursorVisible()) continue;

                            NativeMethods.POINT ptCheck;
                            if (NativeMethods.GetCursorPos(out ptCheck))
                            {
                                if (Math.Abs(ptCheck.X - lastScanX) > 5 || Math.Abs(ptCheck.Y - lastScanY) > 5) continue;
                            }
                        }

                        ItemMatcher matcher = _matcher;
                        if (matcher == null) continue;

                        ScanCaptureResult scan = _scanner.CaptureAndReadNearCursor(pt.X, pt.Y, null, matcher == lastMatcher ? lastHash : 0);
                        stillScans++;
                        lastHash = scan.PixelHash;
                        lastMatcher = matcher;
                        if (scan.Unchanged) continue; // Nothing on screen changed: keep the current result, skip OCR
                        FleaItemResult matched = matcher.MatchFromSegments(scan.RawPassSegments);
                        if (matched == null) matched = matcher.MatchFromSegments(scan.ContrastPassSegments);
                        scannedSinceMove = true;

                        if (matched != null && matched.IsSellableAnywhere)
                        {
                            bool isNewHover = !lastScanMatched || _currentItem == null || !string.Equals(_currentItem.Id, matched.Id, StringComparison.OrdinalIgnoreCase);
                            lastScanMatched = true;
                            consecutiveMisses = 0;
                            FleaItemResult capturedItem = matched;
                            int cx = pt.X;
                            int cy = pt.Y;
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                if (!_isPaused && !_isPreviewActive) DisplayItemTooltip(capturedItem, cx, cy);
                            }));

                            if (isNewHover) TriggerLiveHoverRefresh(capturedItem.Id, cx, cy);
                        }
                        else
                        {
                            lastScanMatched = false;
                            consecutiveMisses++;
                            if (consecutiveMisses >= 1 && _currentItem != null)
                            {
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    if (!_isPreviewActive) HideTooltip();
                                }));
                            }
                        }
                    }
                    catch
                    {
                        Thread.Sleep(250);
                    }
                }
            }, ct);
        }

        private static bool IsCursorVisible()
        {
            NativeMethods.CURSORINFO ci = new NativeMethods.CURSORINFO();
            ci.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.CURSORINFO));
            if (NativeMethods.GetCursorInfo(ref ci)) return (ci.flags & NativeMethods.CURSOR_SHOWING) != 0;
            return true;
        }

        // ==================== CATALOG, MAPS & TRAY ICON ====================

        private async void LoadCatalogAsync(bool forceRefresh)
        {
            string mode = _state.GameMode;
            string label = mode == "pve" ? "PvE" : "PvP";
            UpdateTrayTooltip("EFT Overlay (" + label + ") - Syncing...");

            try
            {
                List<FleaItemResult> catalog = await TarkovApiService.EnsureCatalogLoadedAsync(mode, forceRefresh);
                if (_state.GameMode != mode) return;
                ItemMatcher matcher = new ItemMatcher(catalog);
                _matcher = matcher;
                MemoryTrim.Schedule();

                UpdateTrayTooltip(string.Format("EFT Overlay ({0}) - {1} items (live sync)", label, matcher.SellableItemCount));
                if (!forceRefresh)
                {
                    ShowTrayBalloon(
                        "EFT Dynamic Island Overlay Ready (" + label + ")",
                        "Price checker is " + (_isPaused ? "off (F8 turns it on)" : "on (F8 turns it off)") + " · Press your Tarkov screenshot key in a raid to see where you are.");
                }
            }
            catch (Exception ex)
            {
                UpdateTrayTooltip("EFT Overlay - Sync failed");
                ShowTrayBalloon("Price Sync Failed", ex.Message);
            }
        }

        private async void LoadMapsAsync()
        {
            string mode = _state.GameMode;
            while (_state.GameMode == mode && (_scanCts == null || !_scanCts.IsCancellationRequested))
            {
                List<TarkovMapData> maps = null;
                try
                {
                    maps = await MapDataService.LoadMapsAsync(mode);
                }
                catch { }

                if (_state.GameMode != mode) return;
                if (maps != null && maps.Count > 0)
                {
                    _mapWindow.SetMaps(maps);
                    MemoryTrim.Schedule();
                    return;
                }
                await Task.Delay(30000);
            }
        }

        private void InitTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Text = "EFT Dynamic Island Overlay";
            _trayIcon.Icon = CreateTacticalIcon();
            _trayIcon.Visible = true;

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

            menu.Items.Add("Show / Hide Spawn Location on Monitor 2 (F7)", null, delegate { Dispatcher.Invoke(new Action(_mapWindow.ToggleVisible)); });
            menu.Items.Add(new Forms.ToolStripSeparator());

            _pvpMenuItem = new Forms.ToolStripMenuItem("Mode: PvP (Regular)");
            _pvpMenuItem.Checked = (_state.GameMode != "pve");
            _pvpMenuItem.Click += delegate { Dispatcher.Invoke(new Action(delegate { SwitchGameMode("regular"); })); };
            menu.Items.Add(_pvpMenuItem);

            _pveMenuItem = new Forms.ToolStripMenuItem("Mode: PvE");
            _pveMenuItem.Checked = (_state.GameMode == "pve");
            _pveMenuItem.Click += delegate { Dispatcher.Invoke(new Action(delegate { SwitchGameMode("pve"); })); };
            menu.Items.Add(_pveMenuItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            _pauseMenuItem = new Forms.ToolStripMenuItem(PriceMenuText());
            _pauseMenuItem.Click += delegate { Dispatcher.Invoke(new Action(TogglePause)); };
            menu.Items.Add(_pauseMenuItem);

            menu.Items.Add("Refresh Live Prices Now", null, delegate { Dispatcher.Invoke(new Action(delegate { LoadCatalogAsync(true); })); });

            Forms.ToolStripMenuItem threshMenu = new Forms.ToolStripMenuItem("Yellow Highlight Threshold");
            int[] thresholds = new int[] { 15000, 20000, 25000, 30000 };
            foreach (int t in thresholds)
            {
                int capturedT = t;
                Forms.ToolStripMenuItem ti = new Forms.ToolStripMenuItem(string.Format("{0:N0} ₽ / slot", t));
                ti.Checked = (_state.HighlightPerSlotThreshold == t);
                ti.Click += delegate
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        _state.HighlightPerSlotThreshold = capturedT;
                        StateStore.Save(_state);
                        foreach (Forms.ToolStripMenuItem child in threshMenu.DropDownItems) child.Checked = (child == ti);
                    }));
                };
                threshMenu.DropDownItems.Add(ti);
            }
            menu.Items.Add(threshMenu);

            Forms.ToolStripMenuItem opMenu = new Forms.ToolStripMenuItem("Tooltip Opacity");
            double[] ops = new double[] { 0.96, 0.85, 0.72 };
            foreach (double op in ops)
            {
                double capturedOp = op;
                Forms.ToolStripMenuItem item = new Forms.ToolStripMenuItem(Math.Round(op * 100) + "%");
                item.Click += delegate
                {
                    Dispatcher.Invoke(new Action(delegate
                    {
                        _state.Opacity = capturedOp;
                        StateStore.Save(_state);
                    }));
                };
                opMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(opMenu);

            menu.Items.Add("Scan Modded Gun Inspect Window (F10)", null, delegate { Dispatcher.Invoke(new Action(RunModdedGunInspectScan)); });
            menu.Items.Add("Preview Dynamic Island Tooltip (3s)", null, delegate { Dispatcher.Invoke(new Action(TriggerPreviewAtCursor)); });
            menu.Items.Add("Debug Snapshot at Cursor (F9)", null, delegate { Dispatcher.Invoke(new Action(RunDebugSnapshot)); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Overlay", null, delegate { Dispatcher.Invoke(new Action(Close)); });

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate { Dispatcher.Invoke(new Action(_mapWindow.ToggleVisible)); };
        }

        private void SwitchGameMode(string mode)
        {
            if (_state.GameMode == mode) return;
            _state.GameMode = mode;
            StateStore.Save(_state);
            _pvpMenuItem.Checked = (mode != "pve");
            _pveMenuItem.Checked = (mode == "pve");
            _matcher = null; // Never show the old mode's prices under the new label
            HideTooltip();
            LoadCatalogAsync(false);
            LoadMapsAsync();
        }

        private string PriceMenuText()
        {
            return _isPaused ? "Turn Price Checker On (F8)" : "Turn Price Checker Off (F8)";
        }

        private void TogglePause()
        {
            _isPaused = !_isPaused;
            _state.HoverPricesEnabled = !_isPaused;
            StateStore.Save(_state);
            _mapWindow.RefreshPriceButton();
            if (_isPaused)
            {
                HideTooltip();
                _pauseMenuItem.Text = PriceMenuText();
            }
            else
            {
                _pauseMenuItem.Text = PriceMenuText();
                TriggerLiveHoverRefresh(null, 0, 0); // Prices are not kept fresh while the checker is off
            }
        }

        private void TriggerPreviewAtCursor()
        {
            FleaItemResult demo = new FleaItemResult
            {
                Name = "Water filter",
                ShortName = "Filter",
                LastLowPrice = 115000,
                Low24hPrice = 104000,
                Avg24hPrice = 118500,
                LastOfferCount = 42,
                LastScanUtc = DateTime.UtcNow.AddMinutes(-2),
                BestTraderPriceRub = 32000,
                BestTraderNativePrice = 32000,
                BestTraderCurrency = "RUB",
                BestTraderName = "Therapist",
                Width = 1,
                Height = 2
            };

            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            _isPreviewActive = true;
            _previewEndUtc = DateTime.UtcNow.AddSeconds(3);
            DisplayItemTooltip(demo, pt.X, pt.Y);
        }

        private void RunModdedGunInspectScan()
        {
            Task.Run(delegate
            {
                try
                {
                    NativeMethods.POINT pt;
                    NativeMethods.GetCursorPos(out pt);
                    ItemMatcher m = _matcher;
                    if (m == null) return;

                    ScanCaptureResult scan = _scanner.CaptureAndReadInspectWindow(pt.X, pt.Y, null);
                    ModdedGunMechanicResult gunRes = m.MatchModdedGunForMechanic(scan.RawPassSegments, scan.ContrastPassSegments);

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _isPreviewActive = true;
                        _previewEndUtc = DateTime.UtcNow.AddSeconds(6.0);
                        if (gunRes != null)
                        {
                            DisplayModdedGunMechanicCard(gunRes, pt.X, pt.Y);
                        }
                        else
                        {
                            ApplyTierChrome(false, true);
                            _itemNameText.Text = "F10 Gun Scan";
                            _primaryPriceText.Text = "No Gun Seen";
                            _primaryPriceText.Foreground = AppleCyanBrush;
                            _primarySubLeftText.Text = "Double-click gun to open Inspect window";
                            _primarySubLeftText.Foreground = TextSecondaryBrush;
                            _primarySubRightText.Visibility = Visibility.Collapsed;
                            _dividerLine.Visibility = Visibility.Collapsed;
                            _secondaryRow.Visibility = Visibility.Collapsed;
                            _extraHintText.Text = "Make sure attached mod tiles are visible, then press F10";
                            _extraHintText.Visibility = Visibility.Visible;
                            ShowAnimatedNearCursor(pt.X, pt.Y);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    ShowTrayBalloon("Gun Mod Scan Error", ex.Message);
                }
            });
        }

        private void RunDebugSnapshot()
        {
            Task.Run(delegate
            {
                try
                {
                    NativeMethods.POINT pt;
                    NativeMethods.GetCursorPos(out pt);
                    bool cursorVis = IsCursorVisible();
                    string debugDir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TarkovFleaOverlay");
                    System.IO.Directory.CreateDirectory(debugDir);

                    string pngPath = System.IO.Path.Combine(debugDir, "last_capture.png");
                    string logPath = System.IO.Path.Combine(debugDir, "debug.log");

                    ScanCaptureResult scan = _scanner.CaptureAndReadNearCursor(pt.X, pt.Y, pngPath, 0);
                    ItemMatcher m = _matcher;
                    FleaItemResult hitRaw = m != null ? m.MatchFromSegments(scan.RawPassSegments) : null;
                    FleaItemResult hitContrast = (hitRaw == null && m != null) ? m.MatchFromSegments(scan.ContrastPassSegments) : null;
                    FleaItemResult hit = hitRaw ?? hitContrast;

                    string report = string.Format(
                        "[{0}] Cursor=({1},{2}) Visible={3} CaptureRect={4} SellableItems={5}\r\n" +
                        "  Pass1(Raw):      {6}\r\n" +
                        "  Pass2(Contrast): {7}\r\n" +
                        "  Match:           {8}\r\n",
                        DateTime.Now.ToString("HH:mm:ss"), pt.X, pt.Y, cursorVis,
                        scan.CaptureRect.ToString(), m != null ? m.SellableItemCount : -1,
                        string.Join(" | ", scan.RawPassLines.ToArray()),
                        string.Join(" | ", scan.ContrastPassLines.ToArray()),
                        hit != null ? (hit.Name + " | Flea=" + FormatRub(hit.FleaSellPrice) + " | " + hit.EffectiveBestTraderName + "=" + FormatRub(hit.EffectiveBestTraderPriceRub)) : "NONE");

                    System.IO.File.WriteAllText(logPath, report);

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _isPreviewActive = true;
                        _previewEndUtc = DateTime.UtcNow.AddSeconds(3.5);
                        if (hit != null)
                        {
                            DisplayItemTooltip(hit, pt.X, pt.Y);
                        }
                        else
                        {
                            string seen = scan.RawPassLines.Count > 0
                                ? string.Join(" | ", scan.RawPassLines.ToArray())
                                : (scan.ContrastPassLines.Count > 0 ? string.Join(" | ", scan.ContrastPassLines.ToArray()) : "(no text detected)");
                            ApplyTierChrome(false, true);
                            _itemNameText.Text = "Debug [F9]";
                            _primaryPriceText.Text = "No Match";
                            _primaryPriceText.Foreground = AppleCyanBrush;
                            _primarySubLeftText.Text = seen.Length > 38 ? seen.Substring(0, 38) + "..." : seen;
                            _primarySubLeftText.Foreground = TextSecondaryBrush;
                            _primarySubRightText.Visibility = Visibility.Collapsed;
                            _dividerLine.Visibility = Visibility.Collapsed;
                            _secondaryRow.Visibility = Visibility.Collapsed;
                            _extraHintText.Text = string.Format("Cursor ({0},{1}) · Saved last_capture.png", pt.X, pt.Y);
                            _extraHintText.Visibility = Visibility.Visible;
                            ShowAnimatedNearCursor(pt.X, pt.Y);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    ShowTrayBalloon("Debug Snapshot Error", ex.Message);
                }
            });
        }

        private static string FormatAge(DateTime? scanUtc)
        {
            if (!scanUtc.HasValue) return "at unknown time";
            double min = Math.Max(0.0, (DateTime.UtcNow - scanUtc.Value).TotalMinutes);
            if (min < 60) return string.Format("{0:0} min ago", min);
            if (min < 48 * 60) return string.Format("{0:0} h ago", min / 60);
            return string.Format("{0:0} days ago", min / 1440);
        }

        private string FormatTraderPriceString(FleaItemResult item)
        {
            bool usingGunBuild = item.IsGun && !item.IsPreset && item.MechanicDefaultBuildPriceRub > 0 && item.MechanicDefaultBuildPriceRub >= item.BestTraderPriceRub;
            string priceStr = FormatRub(item.EffectiveBestTraderPriceRub);
            if (!usingGunBuild)
            {
                if (item.BestTraderCurrency == "USD" && item.BestTraderNativePrice > 0)
                    priceStr = string.Format("{0} (${1:N0})", priceStr, item.BestTraderNativePrice);
                else if (item.BestTraderCurrency == "EUR" && item.BestTraderNativePrice > 0)
                    priceStr = string.Format("{0} (€{1:N0})", priceStr, item.BestTraderNativePrice);
            }
            return priceStr;
        }

        private void UpdateTrayTooltip(string text)
        {
            if (_trayIcon == null) return;
            if (text.Length > 63) text = text.Substring(0, 63);
            _trayIcon.Text = text;
        }

        private void ShowTrayBalloon(string title, string body)
        {
            if (_trayIcon == null) return;
            try { _trayIcon.ShowBalloonTip(2500, title, body, Forms.ToolTipIcon.None); } catch { }
        }

        private Drawing.Icon CreateTacticalIcon()
        {
            Drawing.Bitmap bmp = new Drawing.Bitmap(32, 32);
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(Drawing.Color.FromArgb(255, 0, 0, 0));
                using (Drawing.Pen yellow = new Drawing.Pen(Drawing.Color.FromArgb(255, 255, 214, 10), 2.5f))
                {
                    g.DrawEllipse(yellow, 4, 4, 24, 24);
                }
                using (Drawing.Font f = new Drawing.Font("Segoe UI", 13, Drawing.FontStyle.Bold))
                using (Drawing.SolidBrush b = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 255, 214, 10)))
                {
                    g.DrawString("₽", f, b, 7, 3);
                }
            }
            return Drawing.Icon.FromHandle(bmp.GetHicon());
        }

        private static string FormatRub(int value)
        {
            if (value <= 0) return "0 ₽";
            return string.Format(CultureInfo.InvariantCulture, "{0:N0} ₽", value);
        }

        private static string FormatCompactRub(int value)
        {
            if (value >= 1000000) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}M ₽", value / 1000000.0);
            if (value >= 10000) return string.Format(CultureInfo.InvariantCulture, "{0:N0}k ₽", Math.Round(value / 1000.0));
            return FormatRub(value);
        }

        private static string FormatConvertedCurrency(double amount)
        {
            if (amount <= 0) return "0";
            if (amount < 10.0) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}", amount);
            return string.Format(CultureInfo.InvariantCulture, "{0:N0}", Math.Round(amount));
        }
    }
}
