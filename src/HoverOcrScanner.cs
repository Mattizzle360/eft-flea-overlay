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
        public long PixelHash;
        public bool Unchanged; // Same pixels as the previous scan, so OCR was skipped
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

        public Bitmap CaptureRegionAroundPoint(int centerX, int centerY, int capW, int capH, out Rectangle captureRect)
        {
            Rectangle screenBounds = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(centerX, centerY)).Bounds;

            int x = centerX - (capW / 2);
            int y = centerY - (capH / 2);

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

        private static long HashPixels(Bitmap bmp)
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                long[] px = new long[Math.Abs(data.Stride) * bmp.Height / 8];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                long h = 1469598103934665603L;
                unchecked
                {
                    for (int i = 0; i < px.Length; i++)
                    {
                        h = (h ^ px[i]) * 1099511628211L;
                        h ^= (long)((ulong)h >> 32);
                    }
                }
                return h == 0 ? 1 : h;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        // Pass previousHash = 0 to always run OCR.
        public ScanCaptureResult CaptureAndReadNearCursor(int cursorX, int cursorY, string saveDebugPngPath, long previousHash)
        {
            ScanCaptureResult res = new ScanCaptureResult();
            if (_engine == null) return res;

            Rectangle rect;
            using (Bitmap raw = CaptureRegionAroundPoint(cursorX, cursorY, 860, 220, out rect))
            {
                res.CaptureRect = rect;
                if (!string.IsNullOrEmpty(saveDebugPngPath))
                {
                    try { raw.Save(saveDebugPngPath, ImageFormat.Png); } catch { }
                }

                res.PixelHash = HashPixels(raw);
                if (previousHash != 0 && res.PixelHash == previousHash)
                {
                    res.Unchanged = true;
                    return res;
                }

                double relCursorX = cursorX - rect.Left;
                double relCursorY = cursorY - rect.Top;

                // Pass 1: 2x upscaled raw RGB (fast, great for standard tooltips)
                res.RawPassSegments = RecognizeSegmentsFromBitmap(raw, false, 2, relCursorX, relCursorY);

                // Pass 2: 3x upscaled Tarkov contrast boost on a tighter 620x170 crop around cursor
                // (makes tiny 9-12px condensed Tarkov Bender fonts and dim tooltips much sharper!)
                int cropW = Math.Min(620, raw.Width);
                int cropH = Math.Min(170, raw.Height);
                int cropX = Math.Max(0, Math.Min(raw.Width - cropW, (int)Math.Round(relCursorX) - cropW / 2));
                int cropY = Math.Max(0, Math.Min(raw.Height - cropH, (int)Math.Round(relCursorY) - cropH / 2));

                using (Bitmap focused = raw.Clone(new Rectangle(cropX, cropY, cropW, cropH), PixelFormat.Format32bppArgb))
                {
                    res.ContrastPassSegments = RecognizeSegmentsFromBitmap(focused, true, 3, relCursorX - cropX, relCursorY - cropY);
                }
            }
            return res;
        }

        // Captures a wide region around the cursor (covering Tarkov's open Weapon Inspect window + mod grid)
        // for F10 custom modded gun Mechanic price totaling.
        public ScanCaptureResult CaptureAndReadInspectWindow(int cursorX, int cursorY, string saveDebugPngPath)
        {
            ScanCaptureResult res = new ScanCaptureResult();
            if (_engine == null) return res;

            Rectangle screenBounds = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursorX, cursorY)).Bounds;
            int capW = Math.Min(1400, screenBounds.Width);
            int capH = Math.Min(920, screenBounds.Height);

            Rectangle rect;
            using (Bitmap raw = CaptureRegionAroundPoint(cursorX, cursorY, capW, capH, out rect))
            {
                res.CaptureRect = rect;
                if (!string.IsNullOrEmpty(saveDebugPngPath))
                {
                    try { raw.Save(saveDebugPngPath, ImageFormat.Png); } catch { }
                }

                double relCursorX = cursorX - rect.Left;
                double relCursorY = cursorY - rect.Top;

                res.RawPassSegments = RecognizeSegmentsFromBitmap(raw, false, 2, relCursorX, relCursorY);
                res.ContrastPassSegments = RecognizeSegmentsFromBitmap(raw, true, 2, relCursorX, relCursorY);
            }
            return res;
        }

        public List<OcrTextSegment> RecognizeSegmentsFromBitmap(Bitmap raw, bool applyContrastInvert, int scaleFactor, double relCursorX, double relCursorY)
        {
            List<OcrTextSegment> segments = new List<OcrTextSegment>();
            if (_engine == null || raw == null) return segments;

            int sf = Math.Max(1, Math.Min(3, scaleFactor));
            int sw = raw.Width * sf;
            int sh = raw.Height * sf;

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
                            ExtractSpatialClusters(line, sf, relCursorX * sf, relCursorY * sf, segments);
                        }
                    }
                }
            }

            segments.Sort(delegate(OcrTextSegment a, OcrTextSegment b)
            {
                return a.DistanceToCursor.CompareTo(b.DistanceToCursor);
            });

            return segments;
        }

        private static void ExtractSpatialClusters(OcrLine line, int scaleFactor, double cursorScaledX, double cursorScaledY, List<OcrTextSegment> output)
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
                    if (gap > avgHeight * 2.0)
                    {
                        AddClusterSegment(currentCluster, scaleFactor, cursorScaledX, cursorScaledY, output);
                        currentCluster.Clear();
                    }
                    currentCluster.Add(w);
                    prevRight = Math.Max(prevRight, r.X + r.Width);
                    avgHeight = (avgHeight + Math.Max(12.0, r.Height)) * 0.5;
                }
            }

            if (currentCluster.Count > 0)
            {
                AddClusterSegment(currentCluster, scaleFactor, cursorScaledX, cursorScaledY, output);
            }

            if (line.Words.Count > 1)
            {
                double lineDist = DistanceToRect(
                    line.Words[0].BoundingRect.X,
                    line.Words[0].BoundingRect.Y,
                    line.Words[line.Words.Count - 1].BoundingRect.X + line.Words[line.Words.Count - 1].BoundingRect.Width,
                    line.Words[0].BoundingRect.Y + line.Words[0].BoundingRect.Height,
                    cursorScaledX,
                    cursorScaledY);
                output.Add(new OcrTextSegment { Text = line.Text.Trim(), DistanceToCursor = (lineDist / scaleFactor) + 4.0 });
            }
        }

        private static void AddClusterSegment(List<OcrWord> cluster, int scaleFactor, double cursorScaledX, double cursorScaledY, List<OcrTextSegment> output)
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

            double dist = DistanceToRect(minX, minY, maxX, maxY, cursorScaledX, cursorScaledY) / scaleFactor;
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
                    if (lum <= 68)
                    {
                        outVal = 255;
                    }
                    else if (lum >= 140)
                    {
                        outVal = 0;
                    }
                    else
                    {
                        outVal = 255 - ((lum - 68) * 255 / 72);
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
