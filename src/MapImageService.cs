using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using Drawing = System.Drawing;

namespace TarkovOverlay
{
    public class MapVisualMeta
    {
        public string NormalizedName { get; set; }
        public double CoordinateRotationDeg { get; set; }
        public double[] Transform { get; set; } // [scaleX, marginX, scaleY, marginY]
        public double BoundX0 { get; set; }
        public double BoundZ0 { get; set; }
        public double BoundX1 { get; set; }
        public double BoundZ1 { get; set; }
        public string TileUrlTemplate { get; set; }
        public string SvgUrl { get; set; }
        public string SvgBaseLayer { get; set; }
        public int TileZoom { get; set; }

        // Computed crop bounds in z=TileZoom pixel coordinates (for tile maps)
        public double CropLeft { get; private set; }
        public double CropTop { get; private set; }
        public double CropWidth { get; private set; }
        public double CropHeight { get; private set; }

        // Computed rotated bounds (for SVG maps)
        public double MinRotX { get; private set; }
        public double MaxRotX { get; private set; }
        public double MinRotY { get; private set; }
        public double MaxRotY { get; private set; }

        public bool IsTileMap
        {
            get { return !string.IsNullOrEmpty(TileUrlTemplate); }
        }

        public void InitializeGeometry()
        {
            double[] xs = new double[] { BoundX0, BoundX1 };
            double[] zs = new double[] { BoundZ0, BoundZ1 };

            double minRx = double.MaxValue, maxRx = double.MinValue;
            double minRy = double.MaxValue, maxRy = double.MinValue;
            double minPx = double.MaxValue, maxPx = double.MinValue;
            double minPy = double.MaxValue, maxPy = double.MinValue;

            double scale = Math.Pow(2.0, TileZoom);
            double worldSize = 256.0 * scale;

            foreach (double x in xs)
            {
                foreach (double z in zs)
                {
                    double rx, ry;
                    RotateWorld(x, z, out rx, out ry);
                    if (rx < minRx) minRx = rx;
                    if (rx > maxRx) maxRx = rx;
                    if (ry < minRy) minRy = ry;
                    if (ry > maxRy) maxRy = ry;

                    if (Transform != null && Transform.Length >= 4)
                    {
                        double px = scale * (Transform[0] * rx + Transform[1]);
                        double py = scale * (-Transform[2] * ry + Transform[3]);
                        if (px < minPx) minPx = px;
                        if (px > maxPx) maxPx = px;
                        if (py < minPy) minPy = py;
                        if (py > maxPy) maxPy = py;
                    }
                }
            }

            MinRotX = minRx;
            MaxRotX = maxRx;
            MinRotY = minRy;
            MaxRotY = maxRy;

            if (IsTileMap && minPx < maxPx && minPy < maxPy)
            {
                double cl = Math.Max(0.0, Math.Floor(minPx));
                double ct = Math.Max(0.0, Math.Floor(minPy));
                double cr = Math.Min(worldSize, Math.Ceiling(maxPx));
                double cb = Math.Min(worldSize, Math.Ceiling(maxPy));
                CropLeft = cl;
                CropTop = ct;
                CropWidth = Math.Max(1.0, cr - cl);
                CropHeight = Math.Max(1.0, cb - ct);
            }
            else
            {
                CropLeft = 0;
                CropTop = 0;
                CropWidth = Math.Max(1.0, MaxRotX - MinRotX);
                CropHeight = Math.Max(1.0, MaxRotY - MinRotY);
            }
        }

        public void RotateWorld(double worldX, double worldZ, out double rx, out double ry)
        {
            double rad = CoordinateRotationDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            rx = worldX * cos - worldZ * sin;
            ry = worldX * sin + worldZ * cos;
        }

        public bool ContainsWorldPoint(double worldX, double worldZ, double marginMeters)
        {
            double minX = Math.Min(BoundX0, BoundX1) - marginMeters;
            double maxX = Math.Max(BoundX0, BoundX1) + marginMeters;
            double minZ = Math.Min(BoundZ0, BoundZ1) - marginMeters;
            double maxZ = Math.Max(BoundZ0, BoundZ1) + marginMeters;
            return worldX >= minX && worldX <= maxX && worldZ >= minZ && worldZ <= maxZ;
        }

        // Converts Unity world (X, Z) to normalized [0..1] image coordinates (u = left->right, v = top->bottom)
        public void WorldToImageUV(double worldX, double worldZ, out double u, out double v)
        {
            double rx, ry;
            RotateWorld(worldX, worldZ, out rx, out ry);

            if (IsTileMap && Transform != null && Transform.Length >= 4)
            {
                double scale = Math.Pow(2.0, TileZoom);
                double px = scale * (Transform[0] * rx + Transform[1]);
                double py = scale * (-Transform[2] * ry + Transform[3]);
                u = (px - CropLeft) / CropWidth;
                v = (py - CropTop) / CropHeight;
            }
            else
            {
                double spanX = Math.Max(1.0, MaxRotX - MinRotX);
                double spanY = Math.Max(1.0, MaxRotY - MinRotY);
                u = (rx - MinRotX) / spanX;
                v = (MaxRotY - ry) / spanY;
            }
        }
    }

    public static class MapImageService
    {
        private const string CacheVersion = "v1";
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, MapVisualMeta> _meta = new Dictionary<string, MapVisualMeta>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, BitmapImage> _memCache = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Task<BitmapImage>> _inFlight = new Dictionary<string, Task<BitmapImage>>(StringComparer.OrdinalIgnoreCase);

        static MapImageService()
        {
            // Verified Leaflet tile & SVG projection metadata from tarkov.dev (maps.json)
            RegisterTile("customs", 180,
                new double[] { 0.23896557775529176, 168.6241482183996, 0.23896557775529176, 136.3617596092633 },
                705.64, -305.53, -365.64, 235.54,
                "https://assets.tarkov.dev/maps/customs_26-12-18/main/{z}/{x}/{y}.png", 2);

            RegisterTile("woods", 180,
                new double[] { 0.1855, 112.95, 0.1855, 167.85 },
                646.0, -914.0, -761.0, 442.0,
                "https://assets.tarkov.dev/maps/woods/main_0.16/{z}/{x}/{y}.png", 2);

            RegisterTile("shoreline", 180,
                new double[] { 0.16, 83.2, 0.16, 111.1 },
                504.0, -415.0, -1056.0, 618.0,
                "https://assets.tarkov.dev/maps/shoreline/main_summer/{z}/{x}/{y}.png", 2);

            RegisterTile("interchange", 180,
                new double[] { 0.23344884187488602, 149.40725879992706, 0.23344884187488602, 129.91593048969543 },
                640.0, -478.8, -456.6, 462.4,
                "https://assets.tarkov.dev/maps/interchange_summer/main/{z}/{x}/{y}.png", 2);

            RegisterTile("reserve", 180,
                new double[] { 0.395, 122.0, 0.395, 137.65 },
                289.0, -293.0, -303.0, 244.0,
                "https://assets.tarkov.dev/maps/reserve/main/{z}/{x}/{y}.png", 2);

            RegisterTile("factory", 90,
                new double[] { 1.629765625, 119.85296406250002, 1.629765625, 139.41015156250003 },
                85.54, -83.54, -71.54, 73.54,
                "https://assets.tarkov.dev/maps/factory_v3/main/{z}/{x}/{y}.png", 2);

            RegisterTile("ground-zero", 180,
                new double[] { 0.524, 167.3, 0.524, 65.1 },
                249.0, -124.0, -99.0, 364.0,
                "https://assets.tarkov.dev/maps/groundzero/main_summer/{z}/{x}/{y}.png", 2);

            RegisterTile("the-lab", 270,
                new double[] { 0.575, 281.2, 0.575, 193.7 },
                -80.0, -477.0, -287.0, -193.0,
                "https://assets.tarkov.dev/maps/labs_v4/1st/{z}/{x}/{y}.png", 2);

            RegisterSvg("streets-of-tarkov", 180,
                new double[] { 0.38, 0.0, 0.38, 0.0 },
                323.0, -295.0, -280.0, 532.0,
                "https://assets.tarkov.dev/maps/svg/StreetsOfTarkov.svg", "Ground_Level");

            RegisterSvg("lighthouse", 180,
                new double[] { 0.2, 0.0, 0.2, 0.0 },
                515.0, -998.0, -545.0, 725.0,
                "https://assets.tarkov.dev/maps/svg/Lighthouse.svg", "Ground_Level");
        }

        private static void RegisterTile(string norm, double rot, double[] transform, double x0, double z0, double x1, double z1, string tileUrl, int zoom)
        {
            MapVisualMeta m = new MapVisualMeta
            {
                NormalizedName = norm,
                CoordinateRotationDeg = rot,
                Transform = transform,
                BoundX0 = x0,
                BoundZ0 = z0,
                BoundX1 = x1,
                BoundZ1 = z1,
                TileUrlTemplate = tileUrl,
                TileZoom = zoom
            };
            m.InitializeGeometry();
            _meta[norm] = m;
        }

        private static void RegisterSvg(string norm, double rot, double[] transform, double x0, double z0, double x1, double z1, string svgUrl, string baseLayer)
        {
            MapVisualMeta m = new MapVisualMeta
            {
                NormalizedName = norm,
                CoordinateRotationDeg = rot,
                Transform = transform,
                BoundX0 = x0,
                BoundZ0 = z0,
                BoundX1 = x1,
                BoundZ1 = z1,
                SvgUrl = svgUrl,
                SvgBaseLayer = baseLayer,
                TileZoom = 2
            };
            m.InitializeGeometry();
            _meta[norm] = m;
        }

        public static MapVisualMeta GetMeta(string normalizedName)
        {
            if (string.IsNullOrEmpty(normalizedName)) return null;
            MapVisualMeta m;
            return _meta.TryGetValue(normalizedName, out m) ? m : null;
        }

        public static BitmapImage TryGetCachedInMemory(string normalizedName)
        {
            if (string.IsNullOrEmpty(normalizedName)) return null;
            lock (_lock)
            {
                BitmapImage img;
                return _memCache.TryGetValue(normalizedName, out img) ? img : null;
            }
        }

        public static Task<BitmapImage> GetOrLoadMapImageAsync(string normalizedName)
        {
            if (string.IsNullOrEmpty(normalizedName)) return Task.FromResult<BitmapImage>(null);
            MapVisualMeta meta = GetMeta(normalizedName);
            if (meta == null) return Task.FromResult<BitmapImage>(null);

            lock (_lock)
            {
                BitmapImage cached;
                if (_memCache.TryGetValue(normalizedName, out cached))
                {
                    return Task.FromResult(cached);
                }
                Task<BitmapImage> existing;
                if (_inFlight.TryGetValue(normalizedName, out existing))
                {
                    return existing;
                }

                Task<BitmapImage> loadTask = Task.Run(delegate
                {
                    try
                    {
                        BitmapImage loaded = LoadOrBuildMapBitmap(meta);
                        if (loaded != null)
                        {
                            lock (_lock)
                            {
                                _memCache[normalizedName] = loaded;
                            }
                        }
                        return loaded;
                    }
                    catch
                    {
                        return null;
                    }
                    finally
                    {
                        lock (_lock)
                        {
                            _inFlight.Remove(normalizedName);
                        }
                    }
                });

                _inFlight[normalizedName] = loadTask;
                return loadTask;
            }
        }

        private static string GetCacheFilePath(string normalizedName)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "TarkovFleaOverlay", "maps");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, CacheVersion + "_" + normalizedName + ".png");
        }

        private static BitmapImage LoadOrBuildMapBitmap(MapVisualMeta meta)
        {
            string cachePath = GetCacheFilePath(meta.NormalizedName);
            if (File.Exists(cachePath))
            {
                FileInfo fi = new FileInfo(cachePath);
                if (fi.Length > 2048)
                {
                    BitmapImage fromDisk = LoadFrozenBitmapFromFile(cachePath);
                    if (fromDisk != null) return fromDisk;
                }
            }

            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            if (ServicePointManager.DefaultConnectionLimit < 16)
            {
                ServicePointManager.DefaultConnectionLimit = 16;
            }

            if (meta.IsTileMap)
            {
                // An incomplete map is shown for this session only, so the next launch downloads it again
                string partialPath = cachePath + ".partial.png";
                if (!BuildAndSaveTileMap(meta, cachePath, partialPath))
                {
                    return File.Exists(partialPath) ? LoadFrozenBitmapFromFile(partialPath) : null;
                }
            }
            else if (!string.IsNullOrEmpty(meta.SvgUrl))
            {
                BuildAndSaveSvgMap(meta, cachePath);
            }

            return File.Exists(cachePath) ? LoadFrozenBitmapFromFile(cachePath) : null;
        }

        private static bool BuildAndSaveTileMap(MapVisualMeta meta, string outPath, string partialPath)
        {
            int z = meta.TileZoom;
            int minTx = Math.Max(0, (int)Math.Floor(meta.CropLeft / 256.0));
            int maxTx = Math.Min((1 << z) - 1, (int)Math.Floor((meta.CropLeft + meta.CropWidth - 1.0) / 256.0));
            int minTy = Math.Max(0, (int)Math.Floor(meta.CropTop / 256.0));
            int maxTy = Math.Min((1 << z) - 1, (int)Math.Floor((meta.CropTop + meta.CropHeight - 1.0) / 256.0));

            int outW = Math.Max(1, (int)Math.Round(meta.CropWidth));
            int outH = Math.Max(1, (int)Math.Round(meta.CropHeight));

            List<Task<TileResult>> tasks = new List<Task<TileResult>>();
            for (int tx = minTx; tx <= maxTx; tx++)
            {
                for (int ty = minTy; ty <= maxTy; ty++)
                {
                    int ctx = tx;
                    int cty = ty;
                    string url = meta.TileUrlTemplate
                        .Replace("{z}", z.ToString(CultureInfo.InvariantCulture))
                        .Replace("{x}", ctx.ToString(CultureInfo.InvariantCulture))
                        .Replace("{y}", cty.ToString(CultureInfo.InvariantCulture));
                    tasks.Add(Task.Run(delegate { return DownloadTile(url, ctx, cty); }));
                }
            }

            Task.WaitAll(tasks.ToArray());

            int successCount = 0;
            using (Drawing.Bitmap canvas = new Drawing.Bitmap(outW, outH, Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(canvas))
            {
                g.Clear(Drawing.Color.FromArgb(255, 12, 15, 20));
                g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;

                foreach (Task<TileResult> t in tasks)
                {
                    TileResult tr = t.Result;
                    if (tr == null || tr.Bytes == null || tr.Bytes.Length == 0) continue;
                    try
                    {
                        using (MemoryStream ms = new MemoryStream(tr.Bytes))
                        using (Drawing.Image tileImg = Drawing.Image.FromStream(ms))
                        {
                            float destX = (float)(tr.TileX * 256.0 - meta.CropLeft);
                            float destY = (float)(tr.TileY * 256.0 - meta.CropTop);
                            g.DrawImage(tileImg, destX, destY, 256f, 256f);
                            successCount++;
                        }
                    }
                    catch { }
                }

                bool complete = successCount == tasks.Count;
                if (successCount > 0)
                {
                    string finalPath = complete ? outPath : partialPath;
                    string tmp = finalPath + ".tmp";
                    canvas.Save(tmp, Drawing.Imaging.ImageFormat.Png);
                    if (File.Exists(finalPath)) File.Delete(finalPath);
                    File.Move(tmp, finalPath);
                }
                if (complete && File.Exists(partialPath)) File.Delete(partialPath);
                return complete;
            }
        }

        private class TileResult
        {
            public int TileX;
            public int TileY;
            public byte[] Bytes;
        }

        private static TileResult DownloadTile(string url, int tx, int ty)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                TileResult r = TryDownloadTile(url, tx, ty);
                if (r != null) return r;
                System.Threading.Thread.Sleep(500);
            }
            return TryDownloadTile(url, tx, ty);
        }

        private static TileResult TryDownloadTile(string url, int tx, int ty)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "TarkovFleaOverlay/2.0";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return new TileResult { TileX = tx, TileY = ty, Bytes = ms.ToArray() };
                }
            }
            catch
            {
                return null;
            }
        }

        private static void BuildAndSaveSvgMap(MapVisualMeta meta, string outPath)
        {
            string svgText = DownloadText(meta.SvgUrl);
            if (string.IsNullOrEmpty(svgText)) return;

            // Render WPF DrawingVisual on a dedicated STA thread so RenderTargetBitmap works cleanly from background workers
            Exception renderEx = null;
            System.Threading.Thread sta = new System.Threading.Thread(delegate()
            {
                try
                {
                    RenderSvgToPng(svgText, meta.SvgBaseLayer, outPath);
                }
                catch (Exception ex)
                {
                    renderEx = ex;
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
            sta.Join(20000);
            if (renderEx != null) throw renderEx;
        }

        private class SvgStyle
        {
            public Brush Fill;
            public bool HasFill;
            public double FillOpacity = 1.0;
            public Brush Stroke;
            public bool HasStroke;
            public double StrokeWidth = 1.0;
            public DoubleCollection StrokeDashArray;

            public SvgStyle Clone()
            {
                return new SvgStyle
                {
                    Fill = Fill,
                    HasFill = HasFill,
                    FillOpacity = FillOpacity,
                    Stroke = Stroke,
                    HasStroke = HasStroke,
                    StrokeWidth = StrokeWidth,
                    StrokeDashArray = StrokeDashArray
                };
            }
        }

        private static void RenderSvgToPng(string svgText, string baseLayerId, string outPath)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.LoadXml(svgText);

            XmlElement svgEl = doc.DocumentElement;
            if (svgEl == null) return;

            double vbX = 0, vbY = 0, vbW = 1000, vbH = 1000;
            string vb = svgEl.GetAttribute("viewBox");
            if (!string.IsNullOrEmpty(vb))
            {
                string[] parts = Regex.Split(vb.Trim(), @"[\s,]+");
                if (parts.Length == 4)
                {
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out vbX);
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out vbY);
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out vbW);
                    double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out vbH);
                }
            }

            if (vbW <= 0) vbW = 1000;
            if (vbH <= 0) vbH = 1000;

            double maxDim = 1100.0;
            double scale = Math.Min(maxDim / vbW, maxDim / vbH);
            int bmpW = Math.Max(64, (int)Math.Round(vbW * scale));
            int bmpH = Math.Max(64, (int)Math.Round(vbH * scale));

            // Parse CSS class rules from <style>
            Dictionary<string, Dictionary<string, string>> cssClasses = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            XmlNodeList styleNodes = doc.GetElementsByTagName("style");
            foreach (XmlNode sn in styleNodes)
            {
                ParseCssRules(sn.InnerText, cssClasses);
            }

            // Index elements by id for <use xlink:href="#id">
            Dictionary<string, XmlElement> byId = new Dictionary<string, XmlElement>(StringComparer.Ordinal);
            IndexById(svgEl, byId);

            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(12, 15, 20)), null, new Rect(0, 0, bmpW, bmpH));
                dc.PushTransform(new ScaleTransform(scale, scale));
                dc.PushTransform(new TranslateTransform(-vbX, -vbY));

                SvgStyle rootStyle = new SvgStyle();
                foreach (XmlNode child in svgEl.ChildNodes)
                {
                    XmlElement cel = child as XmlElement;
                    if (cel == null) continue;
                    string tag = cel.LocalName;
                    if (tag == "style" || tag == "defs") continue;
                    if (tag == "g" && !string.IsNullOrEmpty(baseLayerId))
                    {
                        string gid = cel.GetAttribute("id");
                        string keep = cel.GetAttribute("data-keep-with-group");
                        if (!string.IsNullOrEmpty(gid) &&
                            !string.Equals(gid, baseLayerId, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(keep, baseLayerId, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }
                    DrawSvgElement(dc, cel, rootStyle, cssClasses, byId, 0);
                }

                dc.Pop();
                dc.Pop();
            }

            RenderTargetBitmap rtb = new RenderTargetBitmap(bmpW, bmpH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);

            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            string tmp = outPath + ".tmp";
            using (FileStream fs = File.Create(tmp))
            {
                enc.Save(fs);
            }
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
        }

        private static void IndexById(XmlElement el, Dictionary<string, XmlElement> map)
        {
            string id = el.GetAttribute("id");
            if (!string.IsNullOrEmpty(id)) map[id] = el;
            foreach (XmlNode child in el.ChildNodes)
            {
                XmlElement cel = child as XmlElement;
                if (cel != null) IndexById(cel, map);
            }
        }

        private static void ParseCssRules(string css, Dictionary<string, Dictionary<string, string>> cssClasses)
        {
            if (string.IsNullOrEmpty(css)) return;
            MatchCollection matches = Regex.Matches(css, @"\.([A-Za-z0-9_\-]+)\s*\{([^}]*)\}");
            foreach (Match m in matches)
            {
                string cls = m.Groups[1].Value.Trim();
                string body = m.Groups[2].Value;
                Dictionary<string, string> props;
                if (!cssClasses.TryGetValue(cls, out props))
                {
                    props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    cssClasses[cls] = props;
                }
                ParseStyleDeclarations(body, props);
            }
        }

        private static void ParseStyleDeclarations(string decls, Dictionary<string, string> target)
        {
            if (string.IsNullOrEmpty(decls)) return;
            string[] parts = decls.Split(';');
            foreach (string part in parts)
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string k = part.Substring(0, colon).Trim();
                string v = part.Substring(colon + 1).Trim();
                if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(v))
                {
                    target[k] = v;
                }
            }
        }

        private static SvgStyle ComputeStyle(XmlElement el, SvgStyle parent, Dictionary<string, Dictionary<string, string>> cssClasses)
        {
            SvgStyle st = parent.Clone();
            Dictionary<string, string> props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string clsAttr = el.GetAttribute("class");
            if (!string.IsNullOrEmpty(clsAttr))
            {
                string[] classes = Regex.Split(clsAttr.Trim(), @"\s+");
                foreach (string c in classes)
                {
                    Dictionary<string, string> rule;
                    if (cssClasses.TryGetValue(c, out rule))
                    {
                        foreach (KeyValuePair<string, string> kv in rule) props[kv.Key] = kv.Value;
                    }
                }
            }

            string inlineStyle = el.GetAttribute("style");
            if (!string.IsNullOrEmpty(inlineStyle)) ParseStyleDeclarations(inlineStyle, props);

            string[] directAttrs = new string[] { "fill", "fill-opacity", "stroke", "stroke-width", "stroke-dasharray" };
            foreach (string a in directAttrs)
            {
                string av = el.GetAttribute(a);
                if (!string.IsNullOrEmpty(av)) props[a] = av;
            }

            string val;
            if (props.TryGetValue("fill", out val))
            {
                if (string.Equals(val, "none", StringComparison.OrdinalIgnoreCase))
                {
                    st.Fill = null;
                    st.HasFill = true;
                }
                else
                {
                    Brush b = ParseSvgBrush(val);
                    if (b != null) { st.Fill = b; st.HasFill = true; }
                }
            }
            if (props.TryGetValue("fill-opacity", out val))
            {
                double fo;
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out fo))
                    st.FillOpacity = Math.Max(0.0, Math.Min(1.0, fo));
            }
            if (props.TryGetValue("stroke", out val))
            {
                if (string.Equals(val, "none", StringComparison.OrdinalIgnoreCase))
                {
                    st.Stroke = null;
                    st.HasStroke = true;
                }
                else
                {
                    Brush b = ParseSvgBrush(val);
                    if (b != null) { st.Stroke = b; st.HasStroke = true; }
                }
            }
            if (props.TryGetValue("stroke-width", out val))
            {
                double sw;
                if (double.TryParse(val.Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out sw))
                    st.StrokeWidth = Math.Max(0.2, sw);
            }
            if (props.TryGetValue("stroke-dasharray", out val))
            {
                if (string.Equals(val, "none", StringComparison.OrdinalIgnoreCase))
                {
                    st.StrokeDashArray = null;
                }
                else
                {
                    string[] dp = Regex.Split(val.Trim(), @"[\s,]+");
                    DoubleCollection dc = new DoubleCollection();
                    foreach (string s in dp)
                    {
                        double d;
                        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0) dc.Add(d);
                    }
                    if (dc.Count > 0) st.StrokeDashArray = dc;
                }
            }

            return st;
        }

        private static Brush ParseSvgBrush(string colorStr)
        {
            if (string.IsNullOrEmpty(colorStr)) return null;
            string s = colorStr.Trim();
            try
            {
                if (s.StartsWith("#") && s.Length == 4)
                {
                    // Expand #rgb -> #rrggbb
                    s = "#" + s[1] + s[1] + s[2] + s[2] + s[3] + s[3];
                }
                Color c = (Color)ColorConverter.ConvertFromString(s);
                SolidColorBrush b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }
            catch
            {
                return null;
            }
        }

        private static void DrawSvgElement(DrawingContext dc, XmlElement el, SvgStyle parentStyle, Dictionary<string, Dictionary<string, string>> cssClasses, Dictionary<string, XmlElement> byId, int depth)
        {
            if (depth > 20) return;
            SvgStyle st = ComputeStyle(el, parentStyle, cssClasses);
            string tag = el.LocalName;

            if (tag == "g")
            {
                foreach (XmlNode child in el.ChildNodes)
                {
                    XmlElement cel = child as XmlElement;
                    if (cel != null) DrawSvgElement(dc, cel, st, cssClasses, byId, depth + 1);
                }
                return;
            }

            if (tag == "use")
            {
                string href = el.GetAttribute("href");
                if (string.IsNullOrEmpty(href)) href = el.GetAttribute("href", "http://www.w3.org/1999/xlink");
                if (!string.IsNullOrEmpty(href) && href.StartsWith("#"))
                {
                    XmlElement target;
                    if (byId.TryGetValue(href.Substring(1), out target))
                    {
                        double ux = 0, uy = 0;
                        double.TryParse(el.GetAttribute("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out ux);
                        double.TryParse(el.GetAttribute("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out uy);
                        if (ux != 0 || uy != 0) dc.PushTransform(new TranslateTransform(ux, uy));
                        DrawSvgElement(dc, target, st, cssClasses, byId, depth + 1);
                        if (ux != 0 || uy != 0) dc.Pop();
                    }
                }
                return;
            }

            Brush fill = st.HasFill ? st.Fill : null;
            if (fill != null && st.FillOpacity < 0.999)
            {
                Brush cloned = fill.Clone();
                cloned.Opacity = st.FillOpacity;
                cloned.Freeze();
                fill = cloned;
            }

            Pen pen = null;
            if (st.HasStroke && st.Stroke != null)
            {
                pen = new Pen(st.Stroke, st.StrokeWidth);
                pen.LineJoin = PenLineJoin.Round;
                pen.StartLineCap = PenLineCap.Round;
                pen.EndLineCap = PenLineCap.Round;
                if (st.StrokeDashArray != null)
                {
                    pen.DashStyle = new DashStyle(st.StrokeDashArray, 0);
                }
                pen.Freeze();
            }

            if (fill == null && pen == null) return;

            if (tag == "path")
            {
                string d = el.GetAttribute("d");
                if (!string.IsNullOrEmpty(d))
                {
                    try
                    {
                        Geometry geom = Geometry.Parse(NormalizeSvgPathData(d));
                        dc.DrawGeometry(fill, pen, geom);
                    }
                    catch { }
                }
            }
            else if (tag == "circle")
            {
                double cx = 0, cy = 0, r = 0;
                double.TryParse(el.GetAttribute("cx"), NumberStyles.Float, CultureInfo.InvariantCulture, out cx);
                double.TryParse(el.GetAttribute("cy"), NumberStyles.Float, CultureInfo.InvariantCulture, out cy);
                double.TryParse(el.GetAttribute("r"), NumberStyles.Float, CultureInfo.InvariantCulture, out r);
                if (r > 0) dc.DrawEllipse(fill, pen, new Point(cx, cy), r, r);
            }
        }

        // Inserts separating spaces between SVGO-compacted decimals like "77.0327.003198" -> "77.0327 .003198"
        private static string NormalizeSvgPathData(string d)
        {
            if (string.IsNullOrEmpty(d)) return d;
            StringBuilder sb = new StringBuilder(d.Length + 64);
            bool inNumber = false;
            bool hasDot = false;
            char prev = '\0';

            for (int i = 0; i < d.Length; i++)
            {
                char c = d[i];
                if (c == '.')
                {
                    if (inNumber && hasDot)
                    {
                        sb.Append(' ');
                        hasDot = true;
                        inNumber = true;
                    }
                    else
                    {
                        inNumber = true;
                        hasDot = true;
                    }
                    sb.Append(c);
                }
                else if (c >= '0' && c <= '9')
                {
                    inNumber = true;
                    sb.Append(c);
                }
                else if (c == '-' || c == '+')
                {
                    if (inNumber && prev != 'e' && prev != 'E')
                    {
                        sb.Append(' ');
                        hasDot = false;
                        inNumber = true;
                    }
                    else if (!inNumber)
                    {
                        inNumber = true;
                        hasDot = false;
                    }
                    sb.Append(c);
                }
                else if (c == 'e' || c == 'E')
                {
                    sb.Append(c);
                }
                else
                {
                    inNumber = false;
                    hasDot = false;
                    sb.Append(c);
                }
                prev = c;
            }
            return sb.ToString();
        }

        private static string DownloadText(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "TarkovFleaOverlay/2.0";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static BitmapImage LoadFrozenBitmapFromFile(string path)
        {
            try
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}
