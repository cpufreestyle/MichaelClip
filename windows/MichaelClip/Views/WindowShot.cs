using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MichaelClip.Views;

// Renders a window to a PNG for the --shot checks.
//
// WPF's own RenderTargetBitmap is used on purpose: PrintWindow cannot capture
// Button content under WPF (the earlier handover recorded buttons vanishing
// from external screenshots), so the only reliable acceptance image is one the
// app produces itself.
internal static class WindowShot
{
    public static bool Save(Window window, string path)
    {
        try
        {
            window.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(window);
            var w = Math.Max(1, (int)Math.Round(window.ActualWidth * dpi.DpiScaleX));
            var h = Math.Max(1, (int)Math.Round(window.ActualHeight * dpi.DpiScaleY));

            var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
                PixelFormats.Pbgra32);
            rtb.Render(window);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var stream = System.IO.File.Create(path);
            encoder.Save(stream);

            Sync.Log.Info($"shot saved {path} ({w}x{h})");
            return true;
        }
        catch (Exception ex)
        {
            Sync.Log.Warn($"shot failed: {ex.Message}");
            return false;
        }
    }
}