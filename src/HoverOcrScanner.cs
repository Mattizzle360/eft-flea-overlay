using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace TarkovOverlay
{
    public class OcrTextSegment
    {
        public string Text;
        public double DistanceToCursor; // Pixels in original capture space from cursor point
    }

    public class ScanCaptureResult
    {
        public Rectangle CaptureRect;
        public List<OcrTextSegment> RawPassSegments = new List<OcrTextSegment>();
        public List<OcrTextSegment> ContrastPassSegments = new List<OcrTextSegment>();

        public List<string> RawPassLines
        {
            get
            {
                List<string> list = new List<string>(RawPassSegments.Count);
                foreach (OcrTextSegment s in RawPassSegments) list.Add(s.Text);
                return list;
            }
        }

        public List<string> ContrastPassLines
        {
            get
            {
                List<string> list = new List<string>(ContrastPassSegments.Count);
                foreach (OcrTextSegment s in ContrastPassSegments) list.Add(s.Text);
                return list;
            }
        }
    }

    public sealed class HoverOcrScanner : IDisposable
    {
        private readonly OcrEngine _engine;

        public HoverOcrScanner()
        {
            _engine = OcrEngine.TryCreateFromUserProfileLanguages();
        }

        public bool IsAvailable
        {
            get { return _engine != null; }
        }

        public Bitmap CaptureRegionNearCursor(int cursorX, int cursorY, out Rectangle captureRect)
        {
            Rectangle screenBounds = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursorX, cursorY)).Bounds;

            // Symmetric 860x220 capture centered on cursor so Tarkov tooltips are captured completely
            // whether Tarkov renders them right, left, above, or below the cursor (including far-right stash columns!)
            int capW = 860;
            int capH = 220;

            int x = cursorX - (capW / 2);
            int y = cursorY - (capH / 2);

            if (x < screenBounds.Left) x = screenBounds.Left;
            if (y < screenBounds.Top) y = screenBounds.Top;
            if (x + capW > screenBounds.Right) x = Math.Max(screenBounds.Left, screenBounds.Right - capW);
            if (y + capH > screenBounds.Bottom) y = Math.Max(screenBounds.Top, screenBounds.Bottom - capH);
            if (x + capW > screenBounds.Right) capW = Math.Max(40, screenBounds.Right - x);
            if (y + capH > screenBounds.Bottom) capH = Math.Max(30, screenBounds.Bottom - y);

            captureRect = new Rectangle(x, y, capW, capH);
            Bitmap raw = new Bitmap(capW, capH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(raw))
            {
                g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(capW, capH), CopyPixelOperation.SourceCopy);
            }
            return raw;
        }

        public ScanCaptureResult CaptureAndReadNearCursor(int cursorX, int cursorY, string saveDebugPngPath)
        {
            ScanCaptureResult res = new ScanCaptureResult();
            if (_engine == null) return res;

            Rectangle rect;
            using (Bitmap raw = CaptureRegionNearCursor(cursorX, cursorY, out rect))
            {
                res.CaptureRect = rect;
                if (!string.IsNullOrEmpty(saveDebugPngPath))
                {
                    try { raw.Save(saveDebugPngPath, ImageFormat.Png); } catch { }
                }

                double relCursorX = cursorX - rect.Left;
                double relCursorY = cursorY - rect.Top;

                res.RawPassSegments = RecognizeSegmentsFromBitmap(raw, false, relCursorX, relCursorY);
                res.ContrastPassSegments = RecognizeSegmentsFromBitmap(raw, true, relCursorX, relCursorY);
            }
            return res;
        }

        public List<OcrTextSegment> RecognizeSegmentsFromBitmap(Bitmap raw, bool applyContrastInvert, double relCursorX, double relCursorY)
        {
            List<OcrTextSegment> segments = new List<OcrTextSegment>();
            if (_engine == null || raw == null) return segments;

            int sw = raw.Width * 2;
            int sh = raw.Height * 2;

            using (Bitmap scaled = new Bitmap(sw, sh, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(raw, 0, 0, sw, sh);
                }

                if (applyContrastInvert)
                {
                    PreprocessForTarkovTooltip(scaled);
                }

                using (SoftwareBitmap sb = CreateSoftwareBitmap(scaled))
                {
                    OcrResult result = WaitAsync(_engine.RecognizeAsync(sb));
                    if (result != null && result.Lines != null)
                    {
                        foreach (OcrLine line in result.Lines)
                        {
                            if (line == null || string.IsNullOrWhiteSpace(line.Text)) continue;
                            ExtractSpatialClusters(line, relCursorX * 2.0, relCursorY * 2.0, segments);
                        }
                    }
                }
            }

            // Sort segments closest to the cursor first so Tarkov's active hover tooltip always wins over neighboring tiles!
            segments.Sort(delegate(OcrTextSegment a, OcrTextSegment b)
            {
                return a.DistanceToCursor.CompareTo(b.DistanceToCursor);
            });

            return segments;
        }

        // Split an OCR line into separate horizontal clusters whenever there is a large gap between words
        // (e.g. multiple side-by-side stash items on the same row: "Bolts       Bolts       Wires").
        private static void ExtractSpatialClusters(OcrLine line, double cursorScaledX, double cursorScaledY, List<OcrTextSegment> output)
        {
            if (line.Words == null || line.Words.Count == 0)
            {
                output.Add(new OcrTextSegment { Text = line.Text.Trim(), DistanceToCursor = 9999.0 });
                return;
            }

            List<OcrWord> currentCluster = new List<OcrWord>();
            double prevRight = 0;
            double avgHeight = 18.0;

            for (int i = 0; i < line.Words.Count; i++)
            {
                OcrWord w = line.Words[i];
                if (w == null || string.IsNullOrWhiteSpace(w.Text)) continue;

                Rect r = w.BoundingRect;
                if (currentCluster.Count == 0)
                {
                    currentCluster.Add(w);
                    prevRight = r.X + r.Width;
                    avgHeight = Math.Max(12.0, r.Height);
                }
                else
                {
                    double gap = r.X - prevRight;
                    // Normal space between words is ~0.3-1.2x height; separate stash items have a wider gap (>2.0x height)
                    if (gap > avgHeight * 2.0)
                    {
                        AddClusterSegment(currentCluster, cursorScaledX, cursorScaledY, output);
                        currentCluster.Clear();
                    }
                    currentCluster.Add(w);
                    prevRight = Math.Max(prevRight, r.X + r.Width);
                    avgHeight = (avgHeight + Math.Max(12.0, r.Height)) * 0.5;
                }
            }

            if (currentCluster.Count > 0)
            {
                AddClusterSegment(currentCluster, cursorScaledX, cursorScaledY, output);
            }

            // Also add full raw line if it had multiple clusters, with slight distance penalty, in case a single item name had wide spacing
            if (line.Words.Count > 1)
            {
                double lineDist = DistanceToRect(
                    line.Words[0].BoundingRect.X,
                    line.Words[0].BoundingRect.Y,
                    line.Words[line.Words.Count - 1].BoundingRect.X + line.Words[line.Words.Count - 1].BoundingRect.Width,
                    line.Words[0].BoundingRect.Y + line.Words[0].BoundingRect.Height,
                    cursorScaledX,
                    cursorScaledY);
                output.Add(new OcrTextSegment { Text = line.Text.Trim(), DistanceToCursor = (lineDist * 0.5) + 4.0 });
            }
        }

        private static void AddClusterSegment(List<OcrWord> cluster, double cursorScaledX, double cursorScaledY, List<OcrTextSegment> output)
        {
            StringBuilder sb = new StringBuilder();
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;

            for (int i = 0; i < cluster.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(cluster[i].Text);

                Rect r = cluster[i].BoundingRect;
                if (r.X < minX) minX = r.X;
                if (r.Y < minY) minY = r.Y;
                if (r.X + r.Width > maxX) maxX = r.X + r.Width;
                if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
            }

            string text = sb.ToString().Trim();
            if (text.Length == 0) return;

            double dist = DistanceToRect(minX, minY, maxX, maxY, cursorScaledX, cursorScaledY) * 0.5;
            output.Add(new OcrTextSegment { Text = text, DistanceToCursor = dist });
        }

        private static double DistanceToRect(double minX, double minY, double maxX, double maxY, double px, double py)
        {
            double dx = 0;
            if (px < minX) dx = minX - px;
            else if (px > maxX) dx = px - maxX;

            double dy = 0;
            if (py < minY) dy = minY - py;
            else if (py > maxY) dy = py - maxY;

            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static void PreprocessForTarkovTooltip(Bitmap bmp)
        {
            Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * bmp.Height;
                byte[] pixels = new byte[byteCount];
                Marshal.Copy(data.Scan0, pixels, 0, byteCount);

                for (int i = 0; i < byteCount; i += 4)
                {
                    int b = pixels[i];
                    int g = pixels[i + 1];
                    int r = pixels[i + 2];

                    int lum = (r * 77 + g * 150 + b * 29) >> 8;

                    int outVal;
                    if (lum <= 72)
                    {
                        outVal = 255;
                    }
                    else if (lum >= 145)
                    {
                        outVal = 0;
                    }
                    else
                    {
                        outVal = 255 - ((lum - 72) * 255 / 73);
                    }

                    byte v = (byte)outVal;
                    pixels[i] = v;
                    pixels[i + 1] = v;
                    pixels[i + 2] = v;
                    pixels[i + 3] = 255;
                }

                Marshal.Copy(pixels, 0, data.Scan0, byteCount);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static SoftwareBitmap CreateSoftwareBitmap(Bitmap bmp)
        {
            BitmapData data = bmp.LockBits(
                new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(data.Stride) * bmp.Height;
                byte[] buffer = new byte[bytes];
                Marshal.Copy(data.Scan0, buffer, 0, bytes);

                using (DataWriter writer = new DataWriter())
                {
                    writer.WriteBytes(buffer);
                    IBuffer ibuf = writer.DetachBuffer();
                    return SoftwareBitmap.CreateCopyFromBuffer(
                        ibuf,
                        BitmapPixelFormat.Bgra8,
                        bmp.Width,
                        bmp.Height,
                        BitmapAlphaMode.Premultiplied);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static T WaitAsync<T>(IAsyncOperation<T> op)
        {
            using (ManualResetEventSlim ev = new ManualResetEventSlim(false))
            {
                op.Completed = delegate(IAsyncOperation<T> info, AsyncStatus status) { ev.Set(); };
                if (op.Status == AsyncStatus.Started)
                {
                    ev.Wait(1500);
                }
                if (op.Status == AsyncStatus.Completed)
                {
                    return op.GetResults();
                }
                return default(T);
            }
        }

        public void Dispose()
        {
        }
    }
}
