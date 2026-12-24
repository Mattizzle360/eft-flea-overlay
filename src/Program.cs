using System;
using System.Threading;
using System.Windows;

namespace TarkovOverlay
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Ensure physical pixel coordinates match across GetCursorPos, CopyFromScreen, and Screen.Bounds
            try
            {
                if (!NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                {
                    NativeMethods.SetProcessDPIAware();
                }
            }
            catch
            {
                try { NativeMethods.SetProcessDPIAware(); } catch { }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "EFT_Flea_Cursor_Overlay_SingleInstance_v2", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "EFT Flea Cursor Overlay is already running.\n\nLook for the gold ₽ icon in your system tray (or press F8 to pause/resume).",
                        "EFT Flea Cursor Overlay",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                try
                {
                    Application app = new Application();
                    app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    OverlayWindow window = new OverlayWindow();
                    app.Run(window);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "Failed to start EFT Flea Cursor Overlay:\n\n" + ex.Message,
                        "EFT Flea Cursor Overlay Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }
    }
}
