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
    // Pixel storage is owned by Workspace and valid until its next capture.
    // PanelWindow consumes it synchronously on the dispatcher before requesting another frame.
    public sealed record Frame(byte[] Pixels, int PixelWidth, int PixelHeight,
        int Left, int Top, int Width, int Height, ulong Fingerprint);

    private static long _captures, _uploads, _unchanged, _fallbacks;
    public static (long Captures, long Uploads, long Unchanged, long Fallbacks) Counters =>
        (Interlocked.Read(ref _captures), Interlocked.Read(ref _uploads),
         Interlocked.Read(ref _unchanged), Interlocked.Read(ref _fallbacks));

    public static void RecordPresentation(bool changed)
    {
        if (changed) Interlocked.Increment(ref _uploads);
        else Interlocked.Increment(ref _unchanged);
    }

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
        private byte[]? _pixels, _small;
        private bool _preferFullCapture, _disposed;

        public Frame? Capture(IntPtr hwnd, int padding = 40)
        {
            lock (_gate)
                return _disposed ? null : CaptureCore(hwnd, padding, ref _bitmap, ref _pixels, ref _small, ref _preferFullCapture);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _bitmap?.Dispose();
                _bitmap = null;
                _pixels = _small = null;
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

    private static Frame? CaptureCore(IntPtr hwnd, int padding, ref System.Drawing.Bitmap? scratch,
        ref byte[]? pixels, ref byte[]? small, ref bool preferFullCapture)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT rect)) return null;
        var monitor = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        int left = Math.Max(monitor.Left, rect.Left - padding);
        int top = Math.Max(monitor.Top, rect.Top - padding);
        int right = Math.Min(monitor.Right, rect.Right + padding);
        int bottom = Math.Min(monitor.Bottom, rect.Bottom + padding);
        int width = right - left, height = bottom - top;
        if (width < 2 || height < 2 || (long)width * height > 3_000_000) return null;

        bool reduced = AppPrefs.RenderingMode != BblRenderingMode.Hardware;
        int w = CaptureDimension(width, reduced), h = CaptureDimension(height, reduced);
        try
        {
            bool direct = reduced && !preferFullCapture;
            // In reduced mode the screen is scaled directly into a smaller GDI surface.
            // If the driver cannot capture that way, retain the proven CopyFromScreen path.
            bool valid = direct && Grab(ref scratch, ref pixels, left, top, width, height, w, h, true);
            if (!valid)
            {
                if (!Grab(ref scratch, ref pixels, left, top, width, height, width, height, false))
                    return null;
                if (direct)
                {
                    preferFullCapture = true;
                    Interlocked.Increment(ref _fallbacks);
                }
                if (reduced)
                {
                    int count = checked(w * h * 4);
                    if (small == null || small.Length != count) small = new byte[count];
                    DownsampleInto(pixels!, width, height, width * 4, small);
                }
            }
            byte[] output = reduced && !valid ? small! : pixels!;
            Interlocked.Increment(ref _captures);
            return new Frame(output, w, h, left, top, width, height, Fingerprint(output));
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (ExternalException) { return null; }
        catch (ArgumentException) { return null; }
        catch (OutOfMemoryException) { return null; }
    }

    private static bool Grab(ref System.Drawing.Bitmap? scratch, ref byte[]? pixels,
        int left, int top, int sourceWidth, int sourceHeight, int width, int height, bool scaled)
    {
        if (scratch == null || scratch.Width != width || scratch.Height != height)
        {
            scratch?.Dispose();
            scratch = null;
            scratch = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        }
        using (var graphics = System.Drawing.Graphics.FromImage(scratch))
        {
            if (scaled)
            {
                IntPtr screen = GetDC(IntPtr.Zero);
                if (screen == IntPtr.Zero) return false;
                try
                {
                    IntPtr target = graphics.GetHdc();
                    try
                    {
                        SetStretchBltMode(target, 4); // HALFTONE
                        SetBrushOrgEx(target, 0, 0, IntPtr.Zero);
                        if (!StretchBlt(target, 0, 0, width, height, screen, left, top,
                            sourceWidth, sourceHeight, 0x00CC0020)) return false; // SRCCOPY
                    }
                    finally { graphics.ReleaseHdc(target); }
                }
                finally { ReleaseDC(IntPtr.Zero, screen); }
            }
            else
                graphics.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height),
                    System.Drawing.CopyPixelOperation.SourceCopy);
        }

        var bits = scratch.LockBits(new System.Drawing.Rectangle(0, 0, width, height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            if (bits.Stride < width * 4) return false;
            int count = checked(width * height * 4);
            if (pixels == null || pixels.Length != count) pixels = new byte[count];
            if (bits.Stride == width * 4) Marshal.Copy(bits.Scan0, pixels, 0, count);
            else for (int y = 0; y < height; y++)
                Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), pixels, y * width * 4, width * 4);
            return !LooksLikeFailedBlackCapture(pixels, width, height, width * 4);
        }
        finally { scratch.UnlockBits(bits); }
    }

    // FNV-1a over visible channels; GDI's undefined alpha must not trigger uploads.
    public static ulong Fingerprint(byte[] pixels)
    {
        ulong hash = 14695981039346656037UL;
        unchecked
        {
            for (int i = 0; i + 3 < pixels.Length; i += 4)
            {
                hash = (hash ^ pixels[i]) * 1099511628211UL;
                hash = (hash ^ pixels[i + 1]) * 1099511628211UL;
                hash = (hash ^ pixels[i + 2]) * 1099511628211UL;
            }
        }
        return hash;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int x, int y, int width, int height,
        IntPtr src, int sx, int sy, int sw, int sh, uint rop);

    // Area-average each 2x2 block, including the final odd row/column.
    public static byte[] Downsample(byte[] pixels, int width, int height, int stride)
    {
        int w = CaptureDimension(width, true), h = CaptureDimension(height, true);
        var output = new byte[checked(w * h * 4)];
        DownsampleInto(pixels, width, height, stride, output);
        return output;
    }

    private static void DownsampleInto(byte[] pixels, int width, int height, int stride, byte[] output)
    {
        int w = CaptureDimension(width, true), h = CaptureDimension(height, true);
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
