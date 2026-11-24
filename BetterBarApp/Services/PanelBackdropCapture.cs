using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Media;

namespace BetterBarApp.Services;

/// <summary>
/// Captures the actual screen pixels behind BBL for a WPF BlurEffect.
/// Replaces the native Acrylic HWND which could appear black/solid even when
/// Windows reported success. No screenshot is saved, transmitted or persisted.
/// The bar itself must be excluded from capture, or temporarily hidden for a
/// single static snapshot on older WPF/Windows combinations.
/// </summary>
public static class PanelBackdropCapture
{
    public sealed record Frame(BitmapSource Image, int Left, int Top, int Width, int Height);

    public static string Status { get; private set; } = "Blur is off";
    public static event Action? StatusChanged;

    public static void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke();
    }

    public static bool TryExcludeWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            // Modern Windows excludes the whole window from the compositor's
            // screenshot instead of leaving a black rectangle.
            // WPF layered windows on older Windows builds may refuse this.
            if (!SetWindowDisplayAffinity(hwnd, 0x00000011)) return false;
            if (GetWindowDisplayAffinity(hwnd, out uint actual) &&
                actual == 0x00000011) return true;
            // Some compositors report a successful Set but silently decline
            // the affinity. Do not leave the taskbar hidden in recordings.
            SetWindowDisplayAffinity(hwnd, 0);
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }

    /// <summary>Display affinity can be reset by a graphics-compositor or
    /// display-mode transition while the HWND itself survives. Check it
    /// periodically so a live bar never captures its own previous frame.</summary>
    public static bool IsExclusionActive(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            return GetWindowDisplayAffinity(hwnd, out uint affinity) &&
                affinity == 0x00000011;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }

    public static void RestoreWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            // We only ever manage BBL's own HWND, so clearing on shutdown is
            // safe even if a previous GetWindowDisplayAffinity call failed.
            SetWindowDisplayAffinity(hwnd, 0);
        }
        catch { }
    }

    /// <summary>Capture physical screen pixels with padding so the Gaussian
    /// blur remains smooth at the taskbar edges. Multi-monitor physical
    /// coordinates (including negative X/Y) are intentionally preserved.</summary>
    public static Frame? Capture(IntPtr hwnd, int padding = 40)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT rect))
            return null;

        var monitor = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        int left = Math.Max(monitor.Left, rect.Left - padding);
        int top = Math.Max(monitor.Top, rect.Top - padding);
        int right = Math.Min(monitor.Right, rect.Right + padding);
        int bottom = Math.Min(monitor.Bottom, rect.Bottom + padding);
        int width = right - left, height = bottom - top;
        if (width < 2 || height < 2 || (long)width * height > 3_000_000)
            return null;

        try
        {
            // GDI captures the *real screen*. With WDA_EXCLUDEFROMCAPTURE,
            // DWM composites the desktop without BBL in this screenshot.
            using var bmp = new System.Drawing.Bitmap(width, height,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(left, top, 0, 0,
                    new System.Drawing.Size(width, height),
                    System.Drawing.CopyPixelOperation.SourceCopy);
            }
            var full = new System.Drawing.Rectangle(0, 0, width, height);
            var bits = bmp.LockBits(full,
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = bits.Stride;
                if (stride <= 0) return null;
                var pixels = new byte[checked(stride * height)];
                Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
                if (LooksLikeFailedBlackCapture(pixels, width, height, stride))
                    return null;
                // GDI BitBlt/CopyFromScreen only guarantees the RGB channels.
                // The high byte may be zero or stale, especially after DWM
                // starts or changes its layered surfaces. Treat desktop pixels
                // as opaque, not BGRA; otherwise WPF can draw a valid grab as
                // entirely transparent while recovery thinks it succeeded.
                var source = CreateOpaqueDesktopBitmap(pixels, width, height, stride);
                return new Frame(source, left, top, width, height);
            }
            finally { bmp.UnlockBits(bits); }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (ExternalException) { return null; }
        catch (ArgumentException) { return null; }
        catch (OutOfMemoryException) { return null; }
    }

    public static BitmapSource CreateOpaqueDesktopBitmap(byte[] pixels,
        int width, int height, int stride)
    {
        var source = BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgr32, null, pixels, stride);
        source.Freeze();
        return source;
    }

    /// <summary>Reject only an almost perfectly flat black capture. A window
    /// accidentally captured as black should never be drawn as BBL's backdrop.
    /// Real dark wallpapers containing details are permitted.</summary>
    public static bool LooksLikeFailedBlackCapture(
        byte[] pixels, int width, int height, int stride)
    {
        if (width <= 0 || height <= 0 || stride < width * 4 ||
            pixels.Length < (long)stride * height) return true;

        long sum = 0;
        int high = 0;
        int count = 0;
        for (int y = 0; y < height; y += Math.Max(1, height / 16))
            for (int x = 0; x < width; x += Math.Max(1, width / 32))
            {
                int i = y * stride + x * 4;
                int brightness = (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3;
                sum += brightness;
                high = Math.Max(high, brightness);
                count++;
            }
        return count > 0 && sum / count < 9 && high < 17;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    [DllImport("dwmapi.dll")]
    public static extern int DwmFlush();
}
