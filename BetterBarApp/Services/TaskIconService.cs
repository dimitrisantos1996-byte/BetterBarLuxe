using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterBarApp.Services;

/// <summary>
/// Resolves a running Win32 window's actual EXE so task buttons can request
/// the same high-resolution Shell artwork that LauncherControl already uses.
/// ManagedShell's ApplicationWindow.Icon is often a 16px task-switcher bitmap.
/// We retain it as the immediate/per-window fallback and never upscale it
/// when a higher-resolution shell icon can be obtained.
/// </summary>
public static class TaskIconService
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    /// <summary>Request >=64 physical pixels for crisp downscaling,
    /// accounting for per-monitor DPI. Bounded to protect Shell icon memory.</summary>
    public static int PreferredPixels(double displayDip, double dpiScale)
    {
        if (!double.IsFinite(displayDip) || !double.IsFinite(dpiScale) ||
            displayDip <= 0 || dpiScale <= 0)
            return 64;
        return (int)Math.Clamp(Math.Ceiling(displayDip * dpiScale * 2.0), 64, 128);
    }

    /// <summary>True when a raster icon has insufficient source pixels.
    /// Vector artwork is already resolution-independent and is left intact.</summary>
    public static bool NeedsUpgrade(ImageSource? current, int pixels)
    {
        if (current == null) return true;
        if (current is not BitmapSource bitmap) return false;
        return HasInsufficientPixels(bitmap.PixelWidth, bitmap.PixelHeight, pixels);
    }

    public static bool HasInsufficientPixels(int width, int height, int targetPixels) =>
        width < Math.Max(1, targetPixels) || height < Math.Max(1, targetPixels);

    public static string? TryResolveExecutablePath(IntPtr hwnd) => ResolveExecutablePath(hwnd, false);

    // Matching is distinct from icon selection: ordinary browser EXEs are valid identities.
    internal static string? TryResolveExecutablePathForMatching(IntPtr hwnd) => ResolveExecutablePath(hwnd, true);

    private static string? ResolveExecutablePath(IntPtr hwnd, bool forMatching)
    {
        if (hwnd == IntPtr.Zero) return null;
        IntPtr handle = IntPtr.Zero;
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return null;
            handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return null;
            var name = new StringBuilder(32768);
            int length = name.Capacity;
            if (!QueryFullProcessImageName(handle, 0, name, ref length) ||
                length <= 0) return null;
            var path = name.ToString();
            if (forMatching) return ShortcutRunningPolicy.NormalizeExecutable(path);
            if (!File.Exists(path) || IsGenericHost(path)) return null;
            return path;
        }
        catch
        {
            return null; // Protected/elevated/system windows retain their own icon.
        }
        finally
        {
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }
    }

    /// <summary>Do not replace genuine UWP/PWA per-window artwork with the
    /// generic AppFrameHost or browser executable's logo.</summary>
    public static bool IsGenericHost(string path)
    {
        string fileName = Path.GetFileName(path);
        return fileName.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("RuntimeBroker.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("WWAHost.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("firefox.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
