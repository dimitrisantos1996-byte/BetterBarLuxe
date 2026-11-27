using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace BetterBarApp.Services;

/// <summary>Read-only Start visibility tracking. Does not hook keys, activate windows or open any menu.</summary>
internal static class StartBarVisibility
{
    private static readonly EventProc Callback = WindowEvent;
    private static IntPtr _foregroundHook, _visibilityHook, _start;
    private static DispatcherTimer? _timer;
    private static bool _enabled;
    internal static bool IsOpen { get; private set; }

    internal static void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        _foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, Callback, 0, 0, 0);
        _visibilityHook = SetWinEventHook(0x8002, 0x8003, IntPtr.Zero, Callback, 0, 0, 0);
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += (_, _) => Refresh();
        Refresh();
        _timer.Start();
    }

    internal static void Disable()
    {
        _enabled = false;
        _timer?.Stop(); _timer = null;
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_visibilityHook != IntPtr.Zero) UnhookWinEvent(_visibilityHook);
        _foregroundHook = _visibilityHook = _start = IntPtr.Zero;
        SetOpen(false);
    }

    private static void WindowEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (!_enabled || obj != 0 || child != 0 || hwnd == IntPtr.Zero) return;
        if (evt == 3 || hwnd == _start || (evt == 0x8002 && GetAncestor(hwnd, 2) == hwnd))
            Refresh();
    }

    private static void Refresh()
    {
        if (!_enabled) return;
        try
        {
            // Keep the hold if the menu stays visible while focus briefly moves to BBL.
            if (_start != IntPtr.Zero && !Visible(_start)) _start = IntPtr.Zero;
            var foreground = GetAncestor(GetForegroundWindow(), 2);
            if (foreground != IntPtr.Zero && foreground != _start && IsStart(foreground))
                _start = foreground;
            SetOpen(_start != IntPtr.Zero);
        }
        catch { _start = IntPtr.Zero; SetOpen(false); }
    }

    private static void SetOpen(bool value)
    {
        if (IsOpen == value) return;
        IsOpen = value;
        foreach (var panel in PanelManager.LivePanels())
            if (panel.Panel.AutoHide) panel.RefreshAutoHideState();
    }

    private static bool Visible(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out var r) || r.Right-r.Left < 80 || r.Bottom-r.Top < 80)
            return false;
        return DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    private static bool IsStart(IntPtr hwnd)
    {
        if (!Visible(hwnd)) return false;
        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        GetWindowThreadProcessId(hwnd, out uint pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            var name = process.ProcessName;
            var type = cls.ToString();
            if (name.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase))
                return type == "Windows.UI.Core.CoreWindow" || type.Contains("Start", StringComparison.OrdinalIgnoreCase);
            if (type == AppPrefs.Start11MenuClass && !string.IsNullOrWhiteSpace(AppPrefs.Start11MenuExecutable))
                return string.Equals(name, System.IO.Path.GetFileNameWithoutExtension(AppPrefs.Start11MenuExecutable), StringComparison.OrdinalIgnoreCase);
            return (name.Contains("Start11", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Start22", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) &&
                   (type.Contains("Start", StringComparison.OrdinalIgnoreCase) || type.Contains("Stardock", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    private delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,EventProc callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder name,int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
}
