using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TarkovOverlay
{
    public class OverlayWindow : Window
    {
        private const int HOTKEY_TOGGLE_PAUSE = 9001;
        private const int HOTKEY_DEBUG_SNAPSHOT = 9002;
        private const int HOTKEY_SCAN_MODDED_GUN = 9003;

        // Cohesive Tier Palette:
        //   >= 20,000 RUB/slot -> Vivid YELLOW highlight (PICK UP)
        //   10,000 - 19,999    -> Cool CYAN (mid value, no yellow)
        //   < 10,000           -> Muted SLATE GRAY (low value, no yellow)
        private static readonly SolidColorBrush BgTooltipNormalBrush = BrushFromHex("#F00B0E14");
        private static readonly SolidColorBrush BgTooltipYellowBrush = BrushFromHex("#F4161409");
        private static readonly SolidColorBrush BgWinYellowBrush = BrushFromHex("#34FACC15");
        private static readonly SolidColorBrush BgWinCyanBrush = BrushFromHex("#2438BDF8");
        private static readonly SolidColorBrush BgWinMutedBrush = BrushFromHex("#2264748B");
        private static readonly SolidColorBrush BgLoseRowBrush = BrushFromHex("#FF12161E");

        private static readonly SolidColorBrush BorderYellowBrush = BrushFromHex("#FFFACC15");
        private static readonly SolidColorBrush BorderCyanBrush = BrushFromHex("#9038BDF8");
        private static readonly SolidColorBrush BorderMutedBrush = BrushFromHex("#65475569");
        private static readonly SolidColorBrush BorderDebugBrush = BrushFromHex("#B538BDF8");

        private static readonly SolidColorBrush AccentYellowBrush = BrushFromHex("#FFFACC15");
        private static readonly SolidColorBrush AccentCyanBrush = BrushFromHex("#FF38BDF8");
        private static readonly SolidColorBrush AccentSlateBrush = BrushFromHex("#FFCBD5E1");
        private static readonly SolidColorBrush AccentRedBrush = BrushFromHex("#FFEF4444");

        private static readonly SolidColorBrush TextPrimaryBrush = BrushFromHex("#FFF8FAFC");
        private static readonly SolidColorBrush TextSecondaryBrush = BrushFromHex("#FF94A3B8");
        private static readonly SolidColorBrush TextMutedBrush = BrushFromHex("#FF64748B");

        private readonly OverlayState _state;
        private readonly HoverOcrScanner _scanner;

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

        // UI Elements
        private Border _cardBorder;
        private TextBlock _itemNameText;
        private Border _tierPillBorder;
        private TextBlock _tierPillText;
        private Border _modePillBorder;
        private TextBlock _modePillText;

        private Border _fleaRowBorder;
        private TextBlock _fleaLabelText;
        private TextBlock _fleaPriceText;
        private TextBlock _fleaAltCurrencyText;

        private Border _traderRowBorder;
        private TextBlock _traderLabelText;
        private TextBlock _traderPriceText;

        private TextBlock _metaText;
        private TextBlock _gunHintText;

        public OverlayWindow()
        {
            _state = StateStore.Load();
            _scanner = new HoverOcrScanner();

            Title = "EFT Flea & Trader Cursor Overlay";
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

            BuildTooltipUi();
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

            // Always click-through, non-activating, hidden from Alt+Tab
            int exStyle = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
            int overlayStyle = exStyle
                | NativeMethods.WS_EX_TRANSPARENT
                | NativeMethods.WS_EX_NOACTIVATE
                | NativeMethods.WS_EX_TOOLWINDOW
                | NativeMethods.WS_EX_LAYERED;
            NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, overlayStyle);

            // Exclude our own overlay from Windows desktop capture so OCR never reads our own text
            try
            {
                NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
            catch
            {
            }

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
            StartHoverScannerLoop();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_TOGGLE_PAUSE)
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
            StateStore.Save(_state);

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_TOGGLE_PAUSE);
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_DEBUG_SNAPSHOT);
                NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_SCAN_MODDED_GUN);
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_scanner != null)
            {
                _scanner.Dispose();
            }
        }

        // ==================== TOOLTIP UI ====================

        private void BuildTooltipUi()
        {
            _cardBorder = new Border
            {
                Background = BgTooltipNormalBrush,
                BorderBrush = BorderYellowBrush,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 7, 9, 7),
                MinWidth = 256,
                MaxWidth = 340
            };

            StackPanel stack = new StackPanel();

            // Header row: Item Name + Optional Yellow 20K+ Pill + Mode Pill (PVP / PVE)
            DockPanel headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

            StackPanel badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(badges, Dock.Right);

            _tierPillText = new TextBlock
            {
                Text = "20K+/SLOT",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black
            };
            _tierPillBorder = new Border
            {
                Background = AccentYellowBrush,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = _tierPillText
            };
            badges.Children.Add(_tierPillBorder);

            _modePillText = new TextBlock
            {
                Text = "PVP",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                Foreground = TextSecondaryBrush
            };
            _modePillBorder = new Border
            {
                BorderBrush = BorderMutedBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _modePillText
            };
            badges.Children.Add(_modePillBorder);
            headerRow.Children.Add(badges);

            _itemNameText = new TextBlock
            {
                Text = "LEDX Skin Transilluminator",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerRow.Children.Add(_itemNameText);
            stack.Children.Add(headerRow);

            // Row 1: FLEA LOWEST CURRENT OFFER (+ live $ / € conversions)
            _fleaRowBorder = new Border
            {
                Background = BgWinYellowBrush,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 4, 7, 4),
                Margin = new Thickness(0, 0, 0, 3)
            };
            StackPanel fleaStack = new StackPanel();
            DockPanel fleaDock = new DockPanel();
            _fleaPriceText = new TextBlock
            {
                Text = "500,000 ₽",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = AccentYellowBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(_fleaPriceText, Dock.Right);
            fleaDock.Children.Add(_fleaPriceText);

            _fleaLabelText = new TextBlock
            {
                Text = "★ FLEA LOWEST",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = AccentYellowBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            fleaDock.Children.Add(_fleaLabelText);
            fleaStack.Children.Add(fleaDock);

            _fleaAltCurrencyText = new TextBlock
            {
                Text = "~$2,976  ·  ~€2,703",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9.5,
                Foreground = TextSecondaryBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 1, 0, 0)
            };
            fleaStack.Children.Add(_fleaAltCurrencyText);

            _fleaRowBorder.Child = fleaStack;
            stack.Children.Add(_fleaRowBorder);

            // Row 2: HIGHEST OF ALL 9 TRADERS
            _traderRowBorder = new Border
            {
                Background = BgLoseRowBrush,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 4, 7, 4),
                Margin = new Thickness(0, 0, 0, 4)
            };
            DockPanel traderDock = new DockPanel();
            _traderPriceText = new TextBlock
            {
                Text = "494,700 ₽",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(_traderPriceText, Dock.Right);
            traderDock.Children.Add(_traderPriceText);

            _traderLabelText = new TextBlock
            {
                Text = "  THERAPIST",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextSecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            traderDock.Children.Add(_traderLabelText);
            _traderRowBorder.Child = traderDock;
            stack.Children.Add(_traderRowBorder);

            // Footer telemetry: per-slot, offer count, scan freshness
            _metaText = new TextBlock
            {
                Text = "1x1 · 500k ₽/slot · 58 offers · 2m ago",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9,
                Foreground = TextMutedBrush
            };
            stack.Children.Add(_metaText);

            // Optional gun inspect hint / detected mods breakdown line
            _gunHintText = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 8.5,
                Foreground = TextSecondaryBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0),
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(_gunHintText);

            _cardBorder.Child = stack;
            Content = _cardBorder;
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

            // Determine loot value tier from per-slot average (default threshold: 20,000 RUB/slot)
            int threshold = _state.HighlightPerSlotThreshold > 0 ? _state.HighlightPerSlotThreshold : 20000;
            bool isYellowLoot = item.BestPricePerSlot >= threshold;
            bool isMidLoot = !isYellowLoot && item.BestPricePerSlot >= (threshold / 2);

            SolidColorBrush tierAccent = isYellowLoot ? AccentYellowBrush : (isMidLoot ? AccentCyanBrush : AccentSlateBrush);
            SolidColorBrush tierWinBg = isYellowLoot ? BgWinYellowBrush : (isMidLoot ? BgWinCyanBrush : BgWinMutedBrush);
            SolidColorBrush tierBorder = isYellowLoot ? BorderYellowBrush : (isMidLoot ? BorderCyanBrush : BorderMutedBrush);

            _cardBorder.Background = isYellowLoot ? BgTooltipYellowBrush : BgTooltipNormalBrush;
            _cardBorder.BorderBrush = tierBorder;
            _cardBorder.BorderThickness = isYellowLoot ? new Thickness(1.5) : new Thickness(1.0);

            // Yellow pickup badge shown ONLY for >= 20k/slot items
            if (isYellowLoot)
            {
                _tierPillText.Text = string.Format("{0}K+/SLOT", threshold / 1000);
                _tierPillBorder.Visibility = Visibility.Visible;
            }
            else
            {
                _tierPillBorder.Visibility = Visibility.Collapsed;
            }

            bool isPve = (_state.GameMode == "pve");
            _modePillText.Text = isPve ? "PVE" : "PVP";
            _modePillText.Foreground = isYellowLoot ? AccentYellowBrush : (isMidLoot ? AccentCyanBrush : TextMutedBrush);
            _modePillBorder.BorderBrush = isYellowLoot ? BorderYellowBrush : (isMidLoot ? BorderCyanBrush : BorderMutedBrush);

            _itemNameText.Text = item.Name;
            _itemNameText.Foreground = isYellowLoot ? TextPrimaryBrush : (isMidLoot ? TextPrimaryBrush : AccentSlateBrush);

            bool traderWins = item.TraderBeatsFlea;
            bool fleaWins = item.HasFleaPrice && !traderWins;

            // 1. Flea Market row (most recent lowest offer + live $ / € conversions, or NOT ON FLEA)
            if (item.HasFleaPrice)
            {
                string fleaTag = item.IsLiveFleaOffer ? "FLEA LOWEST" : "FLEA 24H LOW";
                _fleaPriceText.Text = FormatRub(item.FleaSellPrice);

                double usdRate = TarkovApiService.GetUsdToRubRate(_state.GameMode);
                double eurRate = TarkovApiService.GetEurToRubRate(_state.GameMode);
                _fleaAltCurrencyText.Text = string.Format(
                    "~${0}  ·  ~€{1}",
                    FormatConvertedCurrency(item.FleaSellPrice / usdRate),
                    FormatConvertedCurrency(item.FleaSellPrice / eurRate));
                _fleaAltCurrencyText.Foreground = isYellowLoot && fleaWins ? BrushFromHex("#FFFEF08A") : TextSecondaryBrush;
                _fleaAltCurrencyText.Visibility = Visibility.Visible;

                if (fleaWins)
                {
                    _fleaRowBorder.Background = tierWinBg;
                    _fleaLabelText.Text = "★ " + fleaTag;
                    _fleaLabelText.Foreground = tierAccent;
                    _fleaPriceText.Foreground = tierAccent;
                    _fleaPriceText.FontSize = 14;
                    _fleaPriceText.FontWeight = FontWeights.Bold;
                }
                else
                {
                    _fleaRowBorder.Background = BgLoseRowBrush;
                    _fleaLabelText.Text = "  " + fleaTag;
                    _fleaLabelText.Foreground = TextSecondaryBrush;
                    _fleaPriceText.Foreground = TextSecondaryBrush;
                    _fleaPriceText.FontSize = 12.5;
                    _fleaPriceText.FontWeight = FontWeights.SemiBold;
                }
            }
            else
            {
                _fleaRowBorder.Background = BgLoseRowBrush;
                _fleaLabelText.Text = "  FLEA MARKET";
                _fleaLabelText.Foreground = TextMutedBrush;
                _fleaPriceText.Text = item.IsFleaBanned ? "NOT ON FLEA" : "NO OFFERS";
                _fleaPriceText.Foreground = item.IsFleaBanned ? AccentRedBrush : TextMutedBrush;
                _fleaPriceText.FontSize = 11;
                _fleaPriceText.FontWeight = FontWeights.Bold;
                _fleaAltCurrencyText.Visibility = Visibility.Collapsed;
            }

            // 2. Highest Trader row (best offer across all 9 traders; for guns includes default build Mechanic total)
            if (item.HasTraderPrice)
            {
                _traderRowBorder.Visibility = Visibility.Visible;
                string traderUpper = item.EffectiveBestTraderName.ToUpperInvariant();
                bool usingGunBuild = item.IsGun && item.MechanicDefaultBuildPriceRub > 0 && item.MechanicDefaultBuildPriceRub >= item.BestTraderPriceRub;
                string priceStr = FormatRub(item.EffectiveBestTraderPriceRub);
                if (!usingGunBuild)
                {
                    if (item.BestTraderCurrency == "USD" && item.BestTraderNativePrice > 0)
                    {
                        priceStr = string.Format("{0} (${1:N0})", priceStr, item.BestTraderNativePrice);
                    }
                    else if (item.BestTraderCurrency == "EUR" && item.BestTraderNativePrice > 0)
                    {
                        priceStr = string.Format("{0} (€{1:N0})", priceStr, item.BestTraderNativePrice);
                    }
                }

                _traderPriceText.Text = priceStr;

                if (traderWins)
                {
                    _traderRowBorder.Background = tierWinBg;
                    _traderLabelText.Text = "★ " + traderUpper;
                    _traderLabelText.Foreground = tierAccent;
                    _traderLabelText.FontWeight = FontWeights.Bold;
                    _traderPriceText.Foreground = tierAccent;
                    _traderPriceText.FontSize = 14;
                    _traderPriceText.FontWeight = FontWeights.Bold;
                }
                else
                {
                    _traderRowBorder.Background = BgLoseRowBrush;
                    _traderLabelText.Text = "  " + traderUpper;
                    _traderLabelText.Foreground = TextSecondaryBrush;
                    _traderLabelText.FontWeight = FontWeights.SemiBold;
                    _traderPriceText.Foreground = TextSecondaryBrush;
                    _traderPriceText.FontSize = 12.5;
                    _traderPriceText.FontWeight = FontWeights.SemiBold;
                }
            }
            else
            {
                _traderRowBorder.Visibility = Visibility.Visible;
                _traderRowBorder.Background = BgLoseRowBrush;
                _traderLabelText.Text = "  NO TRADER BUY";
                _traderLabelText.Foreground = TextMutedBrush;
                _traderPriceText.Text = "-";
                _traderPriceText.Foreground = TextMutedBrush;
            }

            // 3. Bottom telemetry
            string ageStr = FormatScanAge(item.LastScanUtc);
            string offersPart = item.HasFleaPrice
                ? (item.LastOfferCount > 0 ? string.Format("{0} offers", item.LastOfferCount) : "flea")
                : "trader only";
            _metaText.Text = string.Format(
                "{0}x{1} · {2}/slot · {3}{4}",
                item.Width,
                item.Height,
                FormatCompactRub(item.BestPricePerSlot),
                offersPart,
                string.IsNullOrEmpty(ageStr) ? "" : (" · " + ageStr));
            _metaText.Foreground = isYellowLoot ? AccentYellowBrush : (isMidLoot ? AccentCyanBrush : TextMutedBrush);

            if (item.IsGun && !item.IsPreset)
            {
                _gunHintText.Text = "100% stock build · Inspect gun + F10 for custom mods";
                _gunHintText.Foreground = TextSecondaryBrush;
                _gunHintText.Visibility = Visibility.Visible;
            }
            else
            {
                _gunHintText.Visibility = Visibility.Collapsed;
            }

            Opacity = _state.Opacity;
            Visibility = Visibility.Visible;
            UpdateLayout();
            PositionNearCursor(cursorX, cursorY);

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
            Opacity = 0;
            Visibility = Visibility.Hidden;
        }

        private void PositionNearCursor(int screenX, int screenY)
        {
            double scaleX = 1.0;
            double scaleY = 1.0;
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

            double w = ActualWidth > 10 ? ActualWidth : 265;
            double h = ActualHeight > 10 ? ActualHeight : 96;

            double targetX = dipX + 16;
            double targetY = dipY - h - 14;

            if (targetY < scrTop + 6)
            {
                targetY = dipY + 46;
            }
            if (targetX + w > scrRight - 6)
            {
                targetX = dipX - w - 16;
            }
            if (targetX < scrLeft + 6) targetX = scrLeft + 6;
            if (targetY + h > scrBottom - 6) targetY = scrBottom - h - 6;

            Left = targetX;
            Top = targetY;
        }

        // ==================== CURSOR TRACKING & HOVER OCR LOOP ====================

        private FleaItemResult FindItemById(List<FleaItemResult> items, string id)
        {
            if (items == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return items[i];
                }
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
                    // Lightweight HTTP ETag check (304 Not Modified = 0 bytes / ~80ms when unchanged;
                    // downloads fresh prices immediately whenever json.tarkov.dev publishes a newer scan)
                    CatalogRefreshResult refresh = await TarkovApiService.RefreshIfChangedAsync(mode, false, 3.0);
                    if (!refresh.Changed || refresh.Items == null || _state.GameMode != mode) return;

                    ItemMatcher updatedMatcher = new ItemMatcher(refresh.Items);
                    _matcher = updatedMatcher;

                    FleaItemResult updatedItem = FindItemById(refresh.Items, hoveredItemId);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        string label = mode == "pve" ? "PvE" : "PvP";
                        UpdateTrayTooltip(string.Format("EFT Flea Overlay ({0}) - {1} items (live hover sync)", label, updatedMatcher.SellableItemCount));
                        if (updatedItem != null && !_isPaused && !_isPreviewActive && _currentItem != null &&
                            string.Equals(_currentItem.Id, updatedItem.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            DisplayItemTooltip(updatedItem, cursorX, cursorY);
                        }
                    }));
                }
                catch
                {
                    // Keep showing cached prices silently if a background refresh hiccups
                }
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
                    if (NativeMethods.GetCursorPos(out ptPrev))
                    {
                        PositionNearCursor(ptPrev.X, ptPrev.Y);
                    }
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

            // Passive background fallback ETag check every 60s (primary refresh triggers instantly on every item hover)
            _autoRefreshTimer = new DispatcherTimer();
            _autoRefreshTimer.Interval = TimeSpan.FromMinutes(1);
            _autoRefreshTimer.Tick += delegate { TriggerLiveHoverRefresh(_currentItem != null ? _currentItem.Id : null, _matchedCursorX, _matchedCursorY); };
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

                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        if (_isPaused || _isPreviewActive || _matcher == null || !_scanner.IsAvailable)
                        {
                            Thread.Sleep(200);
                            continue;
                        }

                        if (!IsCursorVisible())
                        {
                            if (_currentItem != null)
                            {
                                Dispatcher.BeginInvoke(new Action(HideTooltip));
                            }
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

                        int distSq = (pt.X - lastScanX) * (pt.X - lastScanX) + (pt.Y - lastScanY) * (pt.Y - lastScanY);
                        if (distSq > 25)
                        {
                            lastScanX = pt.X;
                            lastScanY = pt.Y;
                            lastMoveUtc = DateTime.UtcNow;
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
                            // Retry quickly (110ms) if first scan missed (Tarkov tooltip fade-in), slower (260ms) once matched
                            Thread.Sleep(lastScanMatched ? 260 : 110);
                            if (ct.IsCancellationRequested || _isPaused || _isPreviewActive || !IsCursorVisible()) continue;

                            NativeMethods.POINT ptCheck;
                            if (NativeMethods.GetCursorPos(out ptCheck))
                            {
                                if (Math.Abs(ptCheck.X - lastScanX) > 5 || Math.Abs(ptCheck.Y - lastScanY) > 5)
                                {
                                    continue;
                                }
                            }
                        }

                        ItemMatcher matcher = _matcher;
                        if (matcher == null) continue;

                        ScanCaptureResult scan = _scanner.CaptureAndReadNearCursor(pt.X, pt.Y, null);
                        FleaItemResult matched = matcher.MatchFromSegments(scan.RawPassSegments);
                        if (matched == null)
                        {
                            matched = matcher.MatchFromSegments(scan.ContrastPassSegments);
                        }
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
                                if (!_isPaused && !_isPreviewActive)
                                {
                                    DisplayItemTooltip(capturedItem, cx, cy);
                                }
                            }));

                            // Every time you hover/re-hover an item, check json.tarkov.dev via ETag immediately
                            // and live-update the tooltip in place if newer prices are available!
                            if (isNewHover)
                            {
                                TriggerLiveHoverRefresh(capturedItem.Id, cx, cy);
                            }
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
            if (NativeMethods.GetCursorInfo(ref ci))
            {
                return (ci.flags & NativeMethods.CURSOR_SHOWING) != 0;
            }
            return true;
        }

        // ==================== CATALOG & TRAY ICON ====================

        private async void LoadCatalogAsync(bool forceRefresh)
        {
            string mode = _state.GameMode;
            string label = mode == "pve" ? "PvE" : "PvP";
            UpdateTrayTooltip("EFT Flea Overlay (" + label + ") - Syncing prices...");

            try
            {
                List<FleaItemResult> catalog = await TarkovApiService.EnsureCatalogLoadedAsync(mode, forceRefresh);
                ItemMatcher matcher = new ItemMatcher(catalog);
                _matcher = matcher;

                string readyText = string.Format("EFT Flea Overlay ({0}) - {1} items (live hover sync)", label, matcher.SellableItemCount);
                UpdateTrayTooltip(readyText);

                if (!forceRefresh)
                {
                    ShowTrayBalloon(
                        "EFT Flea & Trader Overlay Ready (" + label + ")",
                        string.Format("Loaded {0:N0} items. Live ETag sync runs on every hover so prices stay up to date instantly.", matcher.SellableItemCount));
                }
            }
            catch (Exception ex)
            {
                UpdateTrayTooltip("EFT Flea Overlay - Sync failed");
                ShowTrayBalloon("Price Sync Failed", ex.Message);
            }
        }

        private void InitTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Text = "EFT Flea & Trader Cursor Overlay";
            _trayIcon.Icon = CreateTacticalIcon();
            _trayIcon.Visible = true;

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

            _pvpMenuItem = new Forms.ToolStripMenuItem("Mode: PvP (Regular)");
            _pvpMenuItem.Checked = (_state.GameMode != "pve");
            _pvpMenuItem.Click += delegate { Dispatcher.Invoke(new Action(delegate { SwitchGameMode("regular"); })); };
            menu.Items.Add(_pvpMenuItem);

            _pveMenuItem = new Forms.ToolStripMenuItem("Mode: PvE");
            _pveMenuItem.Checked = (_state.GameMode == "pve");
            _pveMenuItem.Click += delegate { Dispatcher.Invoke(new Action(delegate { SwitchGameMode("pve"); })); };
            menu.Items.Add(_pveMenuItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            _pauseMenuItem = new Forms.ToolStripMenuItem("Pause Hover Detection (F8)");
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
                        foreach (Forms.ToolStripMenuItem child in threshMenu.DropDownItems)
                        {
                            child.Checked = (child == ti);
                        }
                    }));
                };
                threshMenu.DropDownItems.Add(ti);
            }
            menu.Items.Add(threshMenu);

            Forms.ToolStripMenuItem opMenu = new Forms.ToolStripMenuItem("Tooltip Opacity");
            double[] ops = new double[] { 0.95, 0.85, 0.70 };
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
            menu.Items.Add("Preview Tooltip at Cursor (3s)", null, delegate { Dispatcher.Invoke(new Action(TriggerPreviewAtCursor)); });
            menu.Items.Add("Debug Snapshot at Cursor (F9)", null, delegate { Dispatcher.Invoke(new Action(RunDebugSnapshot)); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Overlay", null, delegate { Dispatcher.Invoke(new Action(Close)); });

            _trayIcon.ContextMenuStrip = menu;
        }

        private void SwitchGameMode(string mode)
        {
            if (_state.GameMode == mode) return;
            _state.GameMode = mode;
            StateStore.Save(_state);
            _pvpMenuItem.Checked = (mode != "pve");
            _pveMenuItem.Checked = (mode == "pve");
            HideTooltip();
            LoadCatalogAsync(false);
        }

        private void TogglePause()
        {
            _isPaused = !_isPaused;
            if (_isPaused)
            {
                HideTooltip();
                _pauseMenuItem.Text = "Resume Hover Detection (F8)";
                ShowTrayBalloon("EFT Flea Overlay Paused", "Hover price detection paused. Press F8 to resume.");
            }
            else
            {
                _pauseMenuItem.Text = "Pause Hover Detection (F8)";
                ShowTrayBalloon("EFT Flea Overlay Active", "Hover over any Flea-sellable item to compare Flea vs Trader.");
            }
        }

        private void TriggerPreviewAtCursor()
        {
            FleaItemResult demo = new FleaItemResult
            {
                Name = "LEDX Skin Transilluminator",
                ShortName = "LEDX",
                LastLowPrice = 500000,
                Low24hPrice = 485555,
                Avg24hPrice = 567684,
                LastOfferCount = 58,
                LastScanUtc = DateTime.UtcNow.AddMinutes(-3),
                BestTraderPriceRub = 494700,
                BestTraderNativePrice = 494700,
                BestTraderCurrency = "RUB",
                BestTraderName = "Therapist",
                Width = 1,
                Height = 1
            };

            NativeMethods.POINT pt;
            NativeMethods.GetCursorPos(out pt);
            _isPreviewActive = true;
            _previewEndUtc = DateTime.UtcNow.AddSeconds(3);
            DisplayItemTooltip(demo, pt.X, pt.Y);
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

            SolidColorBrush tierAccent = isYellowLoot ? AccentYellowBrush : (isMidLoot ? AccentCyanBrush : AccentSlateBrush);
            SolidColorBrush tierWinBg = isYellowLoot ? BgWinYellowBrush : (isMidLoot ? BgWinCyanBrush : BgWinMutedBrush);
            SolidColorBrush tierBorder = isYellowLoot ? BorderYellowBrush : (isMidLoot ? BorderCyanBrush : BorderMutedBrush);

            _cardBorder.Background = isYellowLoot ? BgTooltipYellowBrush : BgTooltipNormalBrush;
            _cardBorder.BorderBrush = tierBorder;
            _cardBorder.BorderThickness = isYellowLoot ? new Thickness(1.5) : new Thickness(1.0);

            if (isYellowLoot)
            {
                _tierPillText.Text = string.Format("{0}K+/SLOT", threshold / 1000);
                _tierPillBorder.Visibility = Visibility.Visible;
            }
            else
            {
                _tierPillBorder.Visibility = Visibility.Collapsed;
            }

            _modePillText.Text = "MOD SCAN";
            _modePillText.Foreground = tierAccent;
            _modePillBorder.BorderBrush = tierBorder;

            _itemNameText.Text = gunRes.BaseGun != null ? gunRes.BaseGun.Name : "Modded Weapon (Inspect Scan)";
            _itemNameText.Foreground = TextPrimaryBrush;

            // Row 1: Total Mechanic Trade Price (Gun + All Detected Mods)
            _fleaRowBorder.Background = tierWinBg;
            _fleaLabelText.Text = "★ MECHANIC TOTAL";
            _fleaLabelText.Foreground = tierAccent;
            _fleaPriceText.Text = FormatRub(gunRes.TotalMechanicRub);
            _fleaPriceText.Foreground = tierAccent;
            _fleaPriceText.FontSize = 15;
            _fleaPriceText.FontWeight = FontWeights.Bold;

            double usdRate = TarkovApiService.GetUsdToRubRate(_state.GameMode);
            double eurRate = TarkovApiService.GetEurToRubRate(_state.GameMode);
            _fleaAltCurrencyText.Text = string.Format(
                "~${0}  ·  ~€{1}",
                FormatConvertedCurrency(gunRes.TotalMechanicRub / usdRate),
                FormatConvertedCurrency(gunRes.TotalMechanicRub / eurRate));
            _fleaAltCurrencyText.Foreground = isYellowLoot ? BrushFromHex("#FFFEF08A") : TextSecondaryBrush;
            _fleaAltCurrencyText.Visibility = Visibility.Visible;

            // Row 2: Breakdown (Base Gun + Detected Mods)
            _traderRowBorder.Visibility = Visibility.Visible;
            _traderRowBorder.Background = BgLoseRowBrush;
            _traderLabelText.Text = string.Format("  BASE + {0} MODS", gunRes.DetectedMods.Count);
            _traderLabelText.Foreground = TextSecondaryBrush;
            _traderLabelText.FontWeight = FontWeights.SemiBold;
            _traderPriceText.Text = string.Format("{0} + {1}", FormatCompactRub(gunRes.BaseGunMechanicRub), FormatCompactRub(gunRes.ModsMechanicRub));
            _traderPriceText.Foreground = TextPrimaryBrush;
            _traderPriceText.FontSize = 11;
            _traderPriceText.FontWeight = FontWeights.SemiBold;

            _metaText.Text = string.Format("Est. {0}/slot ({1} slots) · Mechanic trade-in", FormatCompactRub(perSlot), slots);
            _metaText.Foreground = tierAccent;

            if (gunRes.DetectedMods.Count > 0)
            {
                List<string> topNames = new List<string>();
                int limit = Math.Min(6, gunRes.DetectedMods.Count);
                for (int i = 0; i < limit; i++)
                {
                    FleaItemResult mod = gunRes.DetectedMods[i];
                    string label = !string.IsNullOrEmpty(mod.ShortName) ? mod.ShortName : mod.Name;
                    topNames.Add(label);
                }
                string suffix = gunRes.DetectedMods.Count > limit ? string.Format(" +{0} more", gunRes.DetectedMods.Count - limit) : "";
                _gunHintText.Text = "Mods: " + string.Join(", ", topNames.ToArray()) + suffix;
                _gunHintText.Foreground = TextSecondaryBrush;
                _gunHintText.Visibility = Visibility.Visible;
            }
            else
            {
                _gunHintText.Text = "No extra mods detected — make sure Inspect window mod slots are visible";
                _gunHintText.Foreground = TextMutedBrush;
                _gunHintText.Visibility = Visibility.Visible;
            }

            Opacity = _state.Opacity;
            Visibility = Visibility.Visible;
            UpdateLayout();
            PositionNearCursor(cursorX, cursorY);

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    _hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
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
                            _cardBorder.Background = BgTooltipNormalBrush;
                            _cardBorder.BorderBrush = BorderDebugBrush;
                            _cardBorder.BorderThickness = new Thickness(1);
                            _tierPillBorder.Visibility = Visibility.Collapsed;
                            _itemNameText.Text = "F10 Gun Scan — No Gun/Mods Seen";
                            _modePillText.Text = "MOD SCAN";
                            _modePillText.Foreground = AccentCyanBrush;
                            _modePillBorder.BorderBrush = BorderCyanBrush;
                            _fleaRowBorder.Background = BgLoseRowBrush;
                            _fleaLabelText.Text = "TIP:";
                            _fleaLabelText.Foreground = AccentCyanBrush;
                            _fleaPriceText.Text = "Open Gun Inspect Window";
                            _fleaPriceText.Foreground = TextPrimaryBrush;
                            _fleaPriceText.FontSize = 10.5;
                            _fleaAltCurrencyText.Visibility = Visibility.Collapsed;
                            _traderRowBorder.Visibility = Visibility.Collapsed;
                            _metaText.Text = "Double-click gun so mod tiles show, then press F10";
                            _metaText.Foreground = TextSecondaryBrush;
                            _gunHintText.Visibility = Visibility.Collapsed;
                            Opacity = _state.Opacity;
                            Visibility = Visibility.Visible;
                            UpdateLayout();
                            PositionNearCursor(pt.X, pt.Y);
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
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity", "scratch", "tarkov-overlay");
                    if (!System.IO.Directory.Exists(debugDir))
                    {
                        debugDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    }
                    string pngPath = System.IO.Path.Combine(debugDir, "last_capture.png");
                    string logPath = System.IO.Path.Combine(debugDir, "debug.log");

                    ScanCaptureResult scan = _scanner.CaptureAndReadNearCursor(pt.X, pt.Y, pngPath);
                    ItemMatcher m = _matcher;
                    FleaItemResult hitRaw = m != null ? m.MatchFromSegments(scan.RawPassSegments) : null;
                    FleaItemResult hitContrast = (hitRaw == null && m != null) ? m.MatchFromSegments(scan.ContrastPassSegments) : null;
                    FleaItemResult hit = hitRaw ?? hitContrast;

                    string report = string.Format(
                        "[{0}] Cursor=({1},{2}) Visible={3} CaptureRect={4} SellableItems={5}\r\n" +
                        "  Pass1(Raw):      {6}\r\n" +
                        "  Pass2(Contrast): {7}\r\n" +
                        "  Match:           {8}\r\n",
                        DateTime.Now.ToString("HH:mm:ss"),
                        pt.X, pt.Y, cursorVis,
                        scan.CaptureRect.ToString(),
                        m != null ? m.SellableItemCount : -1,
                        string.Join(" | ", scan.RawPassLines.ToArray()),
                        string.Join(" | ", scan.ContrastPassLines.ToArray()),
                        hit != null ? (hit.Name + " | Flea=" + FormatRub(hit.FleaSellPrice) + " | " + hit.BestTraderName + "=" + FormatRub(hit.BestTraderPriceRub)) : "NONE");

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
                            _cardBorder.Background = BgTooltipNormalBrush;
                            _cardBorder.BorderBrush = BorderDebugBrush;
                            _cardBorder.BorderThickness = new Thickness(1);
                            _tierPillBorder.Visibility = Visibility.Collapsed;
                            _itemNameText.Text = "DEBUG [F9] — No Item Match";
                            _modePillText.Text = m != null ? (m.SellableItemCount + " ITEMS") : "LOADING";
                            _modePillText.Foreground = AccentCyanBrush;
                            _modePillBorder.BorderBrush = AccentCyanBrush;
                            _fleaRowBorder.Background = BgLoseRowBrush;
                            _fleaLabelText.Text = "OCR:";
                            _fleaLabelText.Foreground = AccentCyanBrush;
                            _fleaPriceText.Text = seen.Length > 32 ? seen.Substring(0, 32) + "..." : seen;
                            _fleaPriceText.Foreground = TextPrimaryBrush;
                            _fleaPriceText.FontSize = 10.5;
                            _fleaAltCurrencyText.Visibility = Visibility.Collapsed;
                            _traderRowBorder.Visibility = Visibility.Collapsed;
                            _metaText.Text = string.Format("Cursor ({0},{1}) · Saved last_capture.png", pt.X, pt.Y);
                            _metaText.Foreground = TextMutedBrush;
                            _gunHintText.Visibility = Visibility.Collapsed;
                            Opacity = _state.Opacity;
                            Visibility = Visibility.Visible;
                            UpdateLayout();
                            PositionNearCursor(pt.X, pt.Y);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    ShowTrayBalloon("Debug Snapshot Error", ex.Message);
                }
            });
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
            try
            {
                _trayIcon.ShowBalloonTip(2500, title, body, Forms.ToolTipIcon.None);
            }
            catch { }
        }

        private Drawing.Icon CreateTacticalIcon()
        {
            Drawing.Bitmap bmp = new Drawing.Bitmap(32, 32);
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(Drawing.Color.FromArgb(255, 16, 20, 26));
                using (Drawing.Pen gold = new Drawing.Pen(Drawing.Color.FromArgb(255, 212, 176, 106), 2.5f))
                {
                    g.DrawEllipse(gold, 4, 4, 24, 24);
                }
                using (Drawing.Font f = new Drawing.Font("Consolas", 14, Drawing.FontStyle.Bold))
                using (Drawing.SolidBrush b = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 212, 176, 106)))
                {
                    g.DrawString("₽", f, b, 6, 4);
                }
            }
            return Drawing.Icon.FromHandle(bmp.GetHicon());
        }

        private static string FormatRub(int value)
        {
            if (value <= 0) return "0 ₽";
            return string.Format(CultureInfo.InvariantCulture, "{0:N0} ₽", value);
        }

        private static string FormatConvertedCurrency(double amount)
        {
            if (amount <= 0) return "0";
            if (amount < 10.0) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}", amount);
            return string.Format(CultureInfo.InvariantCulture, "{0:N0}", Math.Round(amount));
        }

        private static string FormatCompactRub(int value)
        {
            if (value >= 1000000) return string.Format(CultureInfo.InvariantCulture, "{0:0.0}M ₽", value / 1000000.0);
            if (value >= 10000) return string.Format(CultureInfo.InvariantCulture, "{0:N0}k ₽", Math.Round(value / 1000.0));
            return FormatRub(value);
        }

        private static string FormatScanAge(DateTime? scanUtc)
        {
            if (!scanUtc.HasValue) return "";
            TimeSpan span = DateTime.UtcNow - scanUtc.Value;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return string.Format("{0}m ago", (int)Math.Round(span.TotalMinutes));
            if (span.TotalHours < 24) return string.Format("{0}h ago", (int)Math.Round(span.TotalHours));
            return "";
        }
    }
}
