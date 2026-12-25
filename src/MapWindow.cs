using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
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
        private static readonly SolidColorBrush AppleCyanBrush = BrushFromHex("#FF64D2FF");
        private static readonly SolidColorBrush TextPrimaryBrush = BrushFromHex("#FFF5F5F7");
        private static readonly SolidColorBrush TextSecondaryBrush = BrushFromHex("#FF98989D");
        private static readonly SolidColorBrush TextMutedBrush = BrushFromHex("#FF636366");

        private readonly OverlayState _state;
        private List<TarkovMapData> _maps = new List<TarkovMapData>();
        private TarkovMapData _activeMap;
        private ScreenshotLocation _lastLocation;

        private WrapPanel _mapPillPanel;
        private TextBlock _spawnStatusTitle;
        private TextBlock _spawnStatusSub;
        private Canvas _mapCanvas;
        private Button _autoDeleteBtn;

        public event Action<bool> AutoDeleteChanged;

        public MapWindow(OverlayState state)
        {
            _state = state;

            Title = "EFT Spawn Location";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = new FontFamily("Segoe UI");

            BuildUi();
            PositionOnSecondMonitor();

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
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
            RefreshView();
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

            double w = Math.Min(820, Math.Max(600, waW - 60));
            double h = Math.Min(760, Math.Max(560, waH - 120));
            Width = Math.Min(w, waW - 24);
            Height = Math.Min(h, waH - 24);
            Left = waLeft + (waW - Width) * 0.5;
            Top = waTop + (waH - Height) * 0.25;
        }

        public void ShowWithoutStealingFocus()
        {
            PositionOnSecondMonitor();
            ShowActivated = false;
            if (!IsVisible) Show();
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

        public void ApplyScreenshotLocation(ScreenshotLocation loc, bool showWindowOnSecondMonitor)
        {
            if (loc == null) return;
            _lastLocation = loc;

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
            RefreshView();
        }

        public void TriggerDemoSpawnPin()
        {
            if (_activeMap == null || _activeMap.PmcSpawns.Count == 0) return;
            MapSpawnPoint sp = _activeMap.PmcSpawns[Math.Min(4, _activeMap.PmcSpawns.Count - 1)];
            _lastLocation = new ScreenshotLocation
            {
                X = sp.X + 1.2,
                Y = sp.Y,
                Z = sp.Z - 0.8,
                WorldYawDeg = 45.0,
                TimestampLocal = DateTime.Now
            };
            RefreshView();
        }

        // ==================== UI CONSTRUCTION ====================

        private void BuildUi()
        {
            Border outer = new Border
            {
                Background = BgCapsuleBrush,
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(16, 14, 16, 16)
            };

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Map Pills
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Spawn Location Status
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spawn-Only Map Canvas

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
            _autoDeleteBtn.ToolTip = "Automatically delete temporary Tarkov PrintScreen PNGs after reading your spawn location";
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
            demoBtn.Click += delegate { TriggerDemoSpawnPin(); };
            rightControls.Children.Add(demoBtn);

            Button hideBtn = CreatePillButton("Hide [F7]", 10);
            hideBtn.Margin = new Thickness(6, 0, 0, 0);
            hideBtn.Click += delegate { Hide(); };
            rightControls.Children.Add(hideBtn);

            header.Children.Add(rightControls);

            StackPanel titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = AppleYellowBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            titleStack.Children.Add(new TextBlock { Text = "Your Spawn Location", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush });
            header.Children.Add(titleStack);

            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // 2. Map Selector Pills
            _mapPillPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(_mapPillPanel, 1);
            root.Children.Add(_mapPillPanel);

            // 3. Spawn Location Banner
            Border statusCard = new Border
            {
                Background = BgSurfaceBrush,
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(13, 9, 13, 9),
                Margin = new Thickness(0, 0, 0, 10)
            };
            StackPanel stStack = new StackPanel();
            _spawnStatusTitle = new TextBlock { Text = "Press PrintScreen in-raid to show your spawn", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush };
            _spawnStatusSub = new TextBlock { Text = "Only your spawn pin and facing direction appear here.", FontSize = 11, Foreground = TextSecondaryBrush, Margin = new Thickness(0, 2, 0, 0) };
            stStack.Children.Add(_spawnStatusTitle);
            stStack.Children.Add(_spawnStatusSub);
            statusCard.Child = stStack;

            Grid.SetRow(statusCard, 2);
            root.Children.Add(statusCard);

            // 4. Clean Spawn-Only Map Canvas (ONLY compass grid + your YOU pin & facing cone!)
            Border canvasBorder = new Border
            {
                Background = BrushFromHex("#FF0B0E13"),
                BorderBrush = BorderGlassBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                ClipToBounds = true
            };
            _mapCanvas = new Canvas { Background = Brushes.Transparent };
            canvasBorder.Child = _mapCanvas;
            Grid.SetRow(canvasBorder, 3);
            root.Children.Add(canvasBorder);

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
                    _state.SelectedMapName = captured.Name;
                    StateStore.Save(_state);
                    RebuildMapPills();
                    RefreshView();
                };
                _mapPillPanel.Children.Add(pill);
            }
        }

        public void RefreshView()
        {
            UpdateStatusBanner();
            RedrawMapCanvas();
        }

        private void UpdateStatusBanner()
        {
            if (_activeMap == null) return;

            if (_lastLocation == null)
            {
                _spawnStatusTitle.Text = _activeMap.Name + " — Ready for PrintScreen";
                _spawnStatusSub.Text = "Press PrintScreen when you spawn to plot your exact location and facing direction.";
                return;
            }

            double bearing = _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg);
            string compass = BearingToCardinal(bearing);
            string sector = ComputeMapSector(_activeMap, _lastLocation.X, _lastLocation.Z);

            // Check if a clean human zone name exists near the spawn
            string namedZone = "";
            double bestDist = 90.0;
            foreach (MapSpawnPoint sp in _activeMap.PmcSpawns)
            {
                if (string.IsNullOrEmpty(sp.ZoneName)) continue;
                double d = Dist2D(_lastLocation.X, _lastLocation.Z, sp.X, sp.Z);
                if (d < bestDist)
                {
                    bestDist = d;
                    namedZone = sp.ZoneName;
                }
            }

            string locationText = !string.IsNullOrEmpty(namedZone)
                ? string.Format("{0} ({1})", namedZone, sector)
                : sector;

            _spawnStatusTitle.Text = string.Format("{0}  ·  {1}", _activeMap.Name, locationText);
            _spawnStatusSub.Text = string.Format(
                "Facing {0} ({1:0}°)  ·  Coords ({2:0}, {3:0})  ·  Pinned {4}",
                compass, bearing, _lastLocation.X, _lastLocation.Z, _lastLocation.TimestampLocal.ToString("HH:mm:ss"));
        }

        private void RedrawMapCanvas()
        {
            if (_mapCanvas == null || _activeMap == null) return;
            _mapCanvas.Children.Clear();

            double cw = _mapCanvas.ActualWidth;
            double ch = _mapCanvas.ActualHeight;
            if (cw < 80 || ch < 80) return;

            // Compute North-Up bounding box of the map (used purely for accurate map framing, nothing else drawn!)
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

            double pad = 44.0;
            double spanE = Math.Max(40.0, maxE - minE);
            double spanN = Math.Max(40.0, maxN - minN);
            double scale = Math.Min((cw - pad * 2) / spanE, (ch - pad * 2) / spanN);
            double offsetX = (cw - spanE * scale) * 0.5;
            double offsetY = (ch - spanN * scale) * 0.5;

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

            // Subtle map boundary rectangle so your relative position on the map is immediately clear
            Rectangle mapBoundsRect = new Rectangle
            {
                Width = spanE * scale,
                Height = spanN * scale,
                Stroke = BrushFromHex("#24FFFFFF"),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 4 },
                RadiusX = 8,
                RadiusY = 8
            };
            Canvas.SetLeft(mapBoundsRect, offsetX);
            Canvas.SetTop(mapBoundsRect, offsetY);
            _mapCanvas.Children.Add(mapBoundsRect);

            // Center crosshair lines inside map boundary
            double midX = offsetX + (spanE * scale) * 0.5;
            double midY = offsetY + (spanN * scale) * 0.5;
            _mapCanvas.Children.Add(new Line { X1 = offsetX, Y1 = midY, X2 = offsetX + spanE * scale, Y2 = midY, Stroke = BrushFromHex("#1AFFFFFF"), StrokeThickness = 1 });
            _mapCanvas.Children.Add(new Line { X1 = midX, Y1 = offsetY, X2 = midX, Y2 = offsetY + spanN * scale, Stroke = BrushFromHex("#1AFFFFFF"), StrokeThickness = 1 });

            // Cardinal compass letters (N / S / E / W)
            AddCompassLetter("N", cw * 0.5 - 6, 8, AppleYellowBrush);
            AddCompassLetter("S", cw * 0.5 - 5, ch - 22, TextMutedBrush);
            AddCompassLetter("W", 10, ch * 0.5 - 8, TextMutedBrush);
            AddCompassLetter("E", cw - 20, ch * 0.5 - 8, TextMutedBrush);

            // ONLY draw YOUR spawn location pin + facing direction cone (nothing else!)
            if (_lastLocation != null)
            {
                double ex, ny;
                _activeMap.WorldToNorthUp(_lastLocation.X, _lastLocation.Z, out ex, out ny);
                Point pYou = new Point(offsetX + (ex - minE) * scale, offsetY + (maxN - ny) * scale);

                double bearingDeg = _activeMap.WorldYawToCompassBearing(_lastLocation.WorldYawDeg);
                double radCenter = (bearingDeg - 90.0) * Math.PI / 180.0;
                double coneLen = 52.0;
                double spread = 25.0 * Math.PI / 180.0;

                Polygon cone = new Polygon
                {
                    Fill = BrushFromHex("#48FFD60A"),
                    Stroke = BrushFromHex("#A0FFD60A"),
                    StrokeThickness = 1.2
                };
                cone.Points.Add(pYou);
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter - spread) * coneLen, pYou.Y + Math.Sin(radCenter - spread) * coneLen));
                cone.Points.Add(new Point(pYou.X + Math.Cos(radCenter + spread) * coneLen, pYou.Y + Math.Sin(radCenter + spread) * coneLen));
                _mapCanvas.Children.Add(cone);

                Ellipse halo = new Ellipse
                {
                    Width = 26,
                    Height = 26,
                    Fill = BrushFromHex("#32FFD60A"),
                    Stroke = AppleYellowBrush,
                    StrokeThickness = 1.4
                };
                Canvas.SetLeft(halo, pYou.X - 13);
                Canvas.SetTop(halo, pYou.Y - 13);
                _mapCanvas.Children.Add(halo);

                Ellipse centerDot = new Ellipse
                {
                    Width = 11,
                    Height = 11,
                    Fill = AppleYellowBrush,
                    Stroke = Brushes.Black,
                    StrokeThickness = 1.5
                };
                Canvas.SetLeft(centerDot, pYou.X - 5.5);
                Canvas.SetTop(centerDot, pYou.Y - 5.5);
                _mapCanvas.Children.Add(centerDot);

                Border youBadge = new Border
                {
                    Background = AppleYellowBrush,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 2, 7, 2),
                    Child = new TextBlock { Text = "YOU", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.Black }
                };
                Canvas.SetLeft(youBadge, pYou.X - 17);
                Canvas.SetTop(youBadge, pYou.Y + 14);
                _mapCanvas.Children.Add(youBadge);
            }
        }

        private string ComputeMapSector(TarkovMapData map, double worldX, double worldZ)
        {
            double minE = double.MaxValue, maxE = double.MinValue;
            double minN = double.MaxValue, maxN = double.MinValue;
            foreach (MapSpawnPoint sp in map.PmcSpawns)
            {
                double ex, ny;
                map.WorldToNorthUp(sp.X, sp.Z, out ex, out ny);
                if (ex < minE) minE = ex; if (ex > maxE) maxE = ex;
                if (ny < minN) minN = ny; if (ny > maxN) maxN = ny;
            }
            if (minE >= maxE || minN >= maxN) return "Pinned Spawn";

            double px, py;
            map.WorldToNorthUp(worldX, worldZ, out px, out py);
            double normE = (px - minE) / (maxE - minE); // 0 = West, 1 = East
            double normN = (py - minN) / (maxN - minN); // 0 = South, 1 = North

            string ns = normN > 0.65 ? "North" : (normN < 0.35 ? "South" : "");
            string ew = normE > 0.65 ? "East" : (normE < 0.35 ? "West" : "");
            if (ns == "" && ew == "") return "Center Sector";
            return (ns + (ns != "" && ew != "" ? "-" : "") + ew) + " Sector";
        }

        private void AddCompassLetter(string text, double x, double y, SolidColorBrush color)
        {
            TextBlock tb = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = color };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            _mapCanvas.Children.Add(tb);
        }

        private static double Dist2D(double x1, double z1, double x2, double z2)
        {
            double dx = x2 - x1;
            double dz = z2 - z1;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static string BearingToCardinal(double deg)
        {
            string[] dirs = new string[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            int idx = (int)Math.Round(deg / 45.0) % 8;
            return dirs[idx];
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
    }
}
