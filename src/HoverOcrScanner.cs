using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace TarkovOverlay
{
    public class ScanCaptureResult
    {
        public Rectangle CaptureRect;
        public List<string> RawPassLines = new List<string>();
        public List<string> ContrastPassLines = new List<string>();

        public List<string> GetAllLines()
        {
            List<string> merged = new List<string>(RawPassLines.Count + ContrastPassLines.Count);
            merged.AddRange(RawPassLines);
            merged.AddRange(ContrastPassLines);
            return merged;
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
            Rectangle screenBounds = System.Windows.Forms.Screen.FromPoint(new Point(cursorX, cursorY)).Bounds;

            // Generous 640x220 capture box covering above, below, right, and left of cursor on 1080p/1440p/4K
            int capW = 640;
            int capH = 220;

            int x = cursorX - 140;
            int y = cursorY - 95;

            if (cursorX + 460 > screenBounds.Right)
            {
                x = cursorX - capW + 60;
            }
            if (cursorY + 125 > screenBounds.Bottom)
            {
                y = cursorY - capH + 45;
            }

            if (x < screenBounds.Left) x = screenBounds.Left;
            if (y < screenBounds.Top) y = screenBounds.Top;
            if (x + capW > screenBounds.Right) capW = Math.Max(40, screenBounds.Right - x);
            if (y + capH > screenBounds.Bottom) capH = Math.Max(30, screenBounds.Bottom - y);

            captureRect = new Rectangle(x, y, capW, capH);
            Bitmap raw = new Bitmap(capW, capH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(raw))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(capW, capH), CopyPixelOperation.SourceCopy);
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

                // Pass 1: 2x upscaled original image (Windows OCR reads clean anti-aliased light-on-dark natively)
                res.RawPassLines = RecognizeLinesFromBitmap(raw, false);

                // Pass 2: 2x upscaled contrast-boosted dark-on-white (catches dim khaki/gray Tarkov Bender tooltip text)
                res.ContrastPassLines = RecognizeLinesFromBitmap(raw, true);
            }
            return res;
        }

        public List<string> RecognizeLinesFromBitmap(Bitmap raw, bool applyContrastInvert)
        {
            List<string> lines = new List<string>();
            if (_engine == null || raw == null) return lines;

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
                            if (line != null && !string.IsNullOrWhiteSpace(line.Text))
                            {
                                lines.Add(line.Text.Trim());
                            }
                        }
                    }
                }
            }

            return lines;
        }

        // Tuned specifically for Escape from Tarkov's muted tan/gray/white tooltip text (#9C988A .. #EAEAEA)
        // on dark translucent tooltip boxes (#0E1013 .. #26292E).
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
                        outVal = 255; // Dark background -> crisp white
                    }
                    else if (lum >= 145)
                    {
                        outVal = 0;   // Muted tan/gray/white Tarkov text -> crisp black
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
