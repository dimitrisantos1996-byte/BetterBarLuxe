using System.Drawing;
using System.Runtime.InteropServices;
using BetterBarApp.Models;

namespace BetterBarApp.Services;

/// <summary>Check the real per-monitor work area in physical pixels; never use
/// global SPI_SETWORKAREA or constrain an application's manually placed window.</summary>
public static class AppBarWorkArea
{
    // Matches the callback message used by ManagedShell's AppBarManager.
    private static readonly uint AppBarCallback = RegisterWindowMessage("AppBarMessage");
    public static int TaskbarCreatedMessage { get; } = (int)RegisterWindowMessage("TaskbarCreated");

    public static bool IsReserved(IntPtr hwnd, PanelPosition edge)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var bar)) return false;
        var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
        return BoundaryRespected(info.Monitor.ToRectangle(), info.Work.ToRectangle(),
            bar.ToRectangle(), edge);
    }

    /// <summary>Check the inward edge of the actual HWND, not merely the amount
    /// of space reserved anywhere on this edge. Other AppBars may stack here.</summary>
    public static bool BoundaryRespected(Rectangle monitor, Rectangle work, Rectangle bar,
                                         PanelPosition edge)
    {
        var visible = Rectangle.Intersect(monitor, bar);
        if (visible.Width <= 0 || visible.Height <= 0 || work.Width <= 0 || work.Height <= 0)
            return false;
        // Native pixels: allow one pixel for rounding at mixed monitor DPI.
        const int tolerance = 1;
        return edge switch
        {
            PanelPosition.Bottom => work.Bottom < monitor.Bottom &&
                                    work.Bottom <= visible.Top + tolerance,
            PanelPosition.Top => work.Top > monitor.Top &&
                                 work.Top >= visible.Bottom - tolerance,
            PanelPosition.Left => work.Left > monitor.Left &&
                                  work.Left >= visible.Right - tolerance,
            PanelPosition.Right => work.Right < monitor.Right &&
                                   work.Right <= visible.Left + tolerance,
            _ => false,
        };
    }

    public static void TryRestoreRegistration(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || AppBarCallback == 0) return;
        var data = new AppBarData
        {
            Size = (uint)Marshal.SizeOf<AppBarData>(),
            Window = hwnd,
            Callback = AppBarCallback,
        };
        SHAppBarMessage(0, ref data); // ABM_NEW, existing registration is left intact.
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size;
        public IntPtr Window;
        public uint Callback, Edge;
        public Rect Bounds;
        public IntPtr Param;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
}
