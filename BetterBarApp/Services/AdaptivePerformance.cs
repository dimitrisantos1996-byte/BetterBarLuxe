using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using BetterBarApp.Windows;
using Forms = System.Windows.Forms;

namespace BetterBarApp.Services;

/// <summary>One shared, short-lived foreground snapshot for all panels. No new
/// process, timer or hooks; only queried by existing capture/render callbacks.</summary>
internal static class AdaptivePerformance
{
    private static long _nextQuery;
    private static Rectangle? _foregroundFrame;

    internal static bool Covers(Rectangle frame, Rectangle monitor)
    {
        const int tolerance = 2;
        return monitor.Width > 0 && monitor.Height > 0 &&
            frame.Left <= monitor.Left + tolerance && frame.Top <= monitor.Top + tolerance &&
            frame.Right >= monitor.Right - tolerance && frame.Bottom >= monitor.Bottom - tolerance;
    }

    public static bool IsReducedFor(DependencyObject visual)
    {
        if (!AppPrefs.AdaptiveFullscreenPerformance || GetFrame() == null) return false;
        return Window.GetWindow(visual) is PanelWindow panel && panel.IsPerformanceReduced;
    }

    public static bool IsFullscreenOn(int monitorNumber)
    {
        if (!AppPrefs.AdaptiveFullscreenPerformance) return false;
        var frame = GetFrame();
        var screen = ScreenService.ForNumber(monitorNumber);
        return frame.HasValue && screen != null && Covers(frame.Value,screen.Bounds);
    }

    private static Rectangle? GetFrame()
    {
        long now = Environment.TickCount64;
        if (now < _nextQuery) return _foregroundFrame;
        _nextQuery = now + 250;
        _foregroundFrame = null;
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return null;
            GetWindowThreadProcessId(hwnd,out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId || hwnd == GetShellWindow() || hwnd == GetDesktopWindow()) return null;
            if (DwmGetInt(hwnd,14,out int cloak,4)==0 && cloak!=0) return null;
            if (DwmGetRect(hwnd,9,out var bounds,16)!=0 && !GetWindowRect(hwnd,out bounds)) return null;
            var frame = Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom);
            // Ordinary maximised captioned windows are not fullscreen video/gaming.
            int style = GetWindowLong(hwnd,-16);
            if (IsZoomed(hwnd) && (style & 0x00C00000) == 0x00C00000) return null;
            if (!Forms.Screen.AllScreens.Any(screen => Covers(frame, screen.Bounds))) return null;
            _foregroundFrame = frame;
        }
        catch { }
        return _foregroundFrame;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out RECT rect);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetRect(IntPtr hwnd,int attr,out RECT value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetInt(IntPtr hwnd,int attr,out int value,int size);
}
