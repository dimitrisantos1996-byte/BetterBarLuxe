using System.Runtime.InteropServices;
using System.Buffers;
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
    public sealed class Workspace : IDisposable
    {
        private readonly object _gate = new();
        private System.Drawing.Bitmap? _bitmap;
        private bool _disposed;

        public Frame? Capture(IntPtr hwnd, int padding = 40)
        {
            lock (_gate)
                return _disposed ? null : CaptureCore(hwnd, padding, ref _bitmap);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _bitmap?.Dispose();
                _bitmap = null;
            }
        }
    }

    public static Frame? Capture(IntPtr hwnd, int padding = 40)
    {
        using var workspace = new Workspace();
        return workspace.Capture(hwnd, padding);
    }

    public static int CaptureDimension(int physical, bool reduced) =>
        reduced ? Math.Max(1, (physical + 1) / 2) : physical;

    private static Frame? CaptureCore(IntPtr hwnd, int padding, ref System.Drawing.Bitmap? scratch)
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
            if (scratch == null || scratch.Width != width || scratch.Height != height)
            {
                scratch?.Dispose();
                scratch = null;
                scratch = new System.Drawing.Bitmap(width, height,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            }
            var bmp = scratch;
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
                int bytes = checked(stride * height);
                var pixels = ArrayPool<byte>.Shared.Rent(bytes);
                try
                {
                    Marshal.Copy(bits.Scan0, pixels, 0, bytes);
                    if (LooksLikeFailedBlackCapture(pixels, width, height, stride))
                        return null;
                    // Preserve physical bounds for DPI/layout; reduce only the image data.
                    bool reduced = AppPrefs.RenderingMode != BblRenderingMode.Hardware;
                    int w = CaptureDimension(width, reduced), h = CaptureDimension(height, reduced);
                    BitmapSource source;
                    if (reduced)
                    {
                        var small = Downsample(pixels, width, height, stride);
                        source = CreateOpaqueDesktopBitmap(small, w, h, w * 4);
                    }
                    else
                    {
                        source = CreateOpaqueDesktopBitmap(pixels, width, height, stride);
                    }
                    return new Frame(source, left, top, width, height);
                }
                finally { ArrayPool<byte>.Shared.Return(pixels, clearArray: true); }
            }
            finally { bmp.UnlockBits(bits); }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (ExternalException) { return null; }
        catch (ArgumentException) { return null; }
        catch (OutOfMemoryException) { return null; }
    }

    // Area-average each 2x2 block, including the final odd row/column.
    public static byte[] Downsample(byte[] pixels, int width, int height, int stride)
    {
        int w = CaptureDimension(width, true), h = CaptureDimension(height, true);
        var output = new byte[checked(w * h * 4)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int rows = Math.Min(2, height - y * 2);
                int cols = Math.Min(2, width - x * 2);
                int dst = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int dy = 0; dy < rows; dy++)
                        for (int dx = 0; dx < cols; dx++)
                            sum += pixels[(y * 2 + dy) * stride + (x * 2 + dx) * 4 + c];
                    output[dst + c] = (byte)(sum / (rows * cols));
                }
                output[dst + 3] = 255;
            }
        return output;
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
