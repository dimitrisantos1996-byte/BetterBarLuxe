using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Windows;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace BetterBarApp.Services;

/// <summary>Opt-in, calibrated Start11 positioning. Never intercepts input or manipulates arbitrary shell windows.</summary>
public static class Start11MenuIntegration
{
    private const uint EventForeground = 3, GaRoot = 2;
    private const uint SwpNoSize = 1, SwpNoZOrder = 4, SwpNoActivate = 0x10, SwpAsync = 0x4000;
    private const uint RdwInvalidate = 1, RdwAllChildren = 0x80;
    private static readonly WinEventProc Callback = ForegroundChanged;
    private static readonly List<WeakReference<StartButtonControl>> Buttons = new();
    private static readonly Queue<string> Log = new();
    private static IntPtr _hook;
    private static bool _enabled;
    private static DispatcherTimer? _captureTimer, _moveTimer, _verifyTimer;
    private static WindowInfo? _candidate;
    private static WeakReference<StartButtonControl>? _clicked;
    private static long _clickAt;
    private static string _status = "Not calibrated. Capture the actual Start11 menu first.";
    private static IntPtr _lastForeground;

    public static string Status => _status;
    public static string? CandidateDescription => _candidate is { } c ? $"{c.Class} | {c.Executable}" : null;
    public static string Diagnostics => "Start11 integration: " + _status + "\r\n" + string.Join("\r\n", Log);
    private static bool Calibrated => !string.IsNullOrWhiteSpace(AppPrefs.Start11MenuClass) &&
        !string.IsNullOrWhiteSpace(AppPrefs.Start11MenuExecutable);

    internal static void Register(StartButtonControl button)
    {
        Unregister(button);
        Buttons.Add(new(button));
    }
    internal static void Unregister(StartButtonControl button) =>
        Buttons.RemoveAll(w => !w.TryGetTarget(out var b) || ReferenceEquals(b, button));

    internal static void NoteClick(StartButtonControl button)
    {
        if (!_enabled || !Calibrated) return;
        _clicked = new(button);
        _clickAt = Environment.TickCount64;
    }

    public static void Enable()
    {
        _enabled = true;
        if (Calibrated)
        {
            Start11CompatibilityOverlay.Disable();
            if (_hook == IntPtr.Zero)
                _hook = SetWinEventHook(EventForeground, EventForeground, IntPtr.Zero, Callback, 0, 0, 0);
            if (_hook == IntPtr.Zero)
            {
                _status = "Foreground hook unavailable; pixel fallback active.";
                Start11CompatibilityOverlay.Enable();
            }
            else _status = $"Calibrated: {AppPrefs.Start11MenuClass}. Open Start11 to test.";
        }
        else
        {
            _status = "Not calibrated. Pixel fallback active.";
            Start11CompatibilityOverlay.Enable();
        }
    }

    public static void Disable()
    {
        _enabled = false;
        _captureTimer?.Stop(); _captureTimer = null;
        _moveTimer?.Stop(); _moveTimer = null;
        _verifyTimer?.Stop(); _verifyTimer = null;
        _candidate = null; _clicked = null; _lastForeground = IntPtr.Zero;
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        Start11CompatibilityOverlay.Disable();
        _status = "Compatibility disabled.";
    }

    public static void Capture(Action completed)
    {
        if (!_enabled) { _status = "Enable Start11 compatibility first."; return; }
        _captureTimer?.Stop();
        _candidate = null;
        _status = "Open Start11 now and leave it open for 5 seconds.";
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(5) };
        _captureTimer = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop(); _captureTimer = null;
            if (!_enabled) return;
            var info = Inspect(Root(GetForegroundWindow()));
            if (info is { } i)
            {
                Record("capture", i);
                if (Start11MenuPolicy.Eligible(i.Class, i.Executable, i.Style, i.Bounds, i.ExStyle, i.ShellOwner))
                {
                    _candidate = i;
                    _status = "Captured " + i.Class + ". Close Start11, then confirm the captured menu.";
                }
                else _status = "Window not eligible: " + i.Class + ". Copy diagnostics; no window will be moved.";
            }
            else _status = "Could not inspect foreground window. Try capture again.";
            completed();
        };
        timer.Start();
    }

    public static void ApproveCapture()
    {
        if (!_enabled || _candidate is not { } i ||
            !Start11MenuPolicy.Eligible(i.Class, i.Executable, i.Style, i.Bounds, i.ExStyle, i.ShellOwner)) return;
        AppPrefs.Start11MenuClass = i.Class;
        AppPrefs.Start11MenuExecutable = i.Executable;
        AppPrefs.Save();
        _candidate = null;
        Enable();
    }

    public static void ResetCalibration()
    {
        Disable();
        AppPrefs.Start11MenuClass = null;
        AppPrefs.Start11MenuExecutable = null;
        AppPrefs.Save();
        if (AppPrefs.Start11CompatibilityPatch) Enable();
    }

    private static void ForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (!_enabled || !Calibrated) return;
        hwnd = Root(hwnd);
        if (hwnd == _lastForeground) return;
        _lastForeground = hwnd;
        _moveTimer?.Stop(); _moveTimer = null;
        // Check the class before looking up process metadata. Ignore every other app.
        if (hwnd == IntPtr.Zero || !string.Equals(ClassOf(hwnd), AppPrefs.Start11MenuClass, StringComparison.Ordinal)) return;
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };
        _moveTimer = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop(); _moveTimer = null;
            if (_enabled && Root(GetForegroundWindow()) == hwnd) TryMove(hwnd);
        };
        timer.Start();
    }

    private static void TryMove(IntPtr hwnd)
    {
        try
        {
            var info = Inspect(hwnd);
            if (info is not { } i || !Start11MenuPolicy.Eligible(i.Class, i.Executable, i.Style, i.Bounds, i.ExStyle, i.ShellOwner) ||
                !string.Equals(i.Class, AppPrefs.Start11MenuClass, StringComparison.Ordinal) ||
                !string.Equals(i.Executable, AppPrefs.Start11MenuExecutable, StringComparison.OrdinalIgnoreCase)) return;
            Record("before", i);
            var screen = System.Windows.Forms.Screen.FromRectangle(i.Bounds);
            Anchor? anchor = null;
            if (Environment.TickCount64 - _clickAt <= 1500 && _clicked?.TryGetTarget(out var clicked) == true)
                anchor = GetAnchor(clicked);
            _clicked = null;
            if (anchor == null)
            {
                foreach (var reference in Buttons.ToArray())
                    if (reference.TryGetTarget(out var button) && GetAnchor(button) is { } a &&
                        string.Equals(a.Device, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
                    { anchor = a; break; }
            }
            if (anchor is not { } target) { _status = "Menu matched; no usable BBL Start button on its monitor."; return; }
            var pos = Start11MenuPolicy.Position(i.Bounds.Size, target.Button, target.Bar, target.Work, target.Edge);
            // Revalidate the exact foreground root and process identity immediately before moving.
            var latest = Inspect(hwnd);
            if (Root(GetForegroundWindow()) != hwnd || latest is not { } live || live.Pid != i.Pid ||
                live.Class != i.Class || !string.Equals(live.Executable, i.Executable, StringComparison.OrdinalIgnoreCase) ||
                !Start11MenuPolicy.Eligible(live.Class, live.Executable, live.Style, live.Bounds, live.ExStyle, live.ShellOwner)) return;
            bool moved = (i.Bounds.Location == pos) ||
                SetWindowPos(hwnd, IntPtr.Zero, pos.X, pos.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpAsync);
            int error = moved ? 0 : Marshal.GetLastWin32Error();
            bool redraw = RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren);
            _status = $"Menu matched on {target.Device}; move accepted={moved}, repaint requested={redraw}.";
            AddLog($"target={pos.X},{pos.Y}; moveAccepted={moved}; error={error}; redrawRequested={redraw}");
            // Observe the actual result after the async request, without retrying or forcing visibility.
            _verifyTimer?.Stop();
            var verify = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _verifyTimer = verify;
            verify.Tick += (_, _) =>
            {
                verify.Stop(); _verifyTimer = null;
                if (_enabled && Root(GetForegroundWindow()) == hwnd && Inspect(hwnd) is { } after &&
                    after.Pid == i.Pid && after.Class == i.Class &&
                    string.Equals(after.Executable, i.Executable, StringComparison.OrdinalIgnoreCase))
                    Record("after", after);
            };
            verify.Start();
        }
        catch (Exception ex) { AddLog("positioning error: " + ex.GetType().Name); }
    }

    private sealed record Anchor(Rectangle Button, Rectangle Bar, Rectangle Work, PanelPosition Edge, string Device);
    private static Anchor? GetAnchor(StartButtonControl button)
    {
        if (!button.IsNativeStart || !button.IsLoaded || !button.IsVisible ||
            Window.GetWindow(button) is not PanelWindow host || !host.IsLoaded || !host.IsVisible) return null;
        try
        {
            var b = PhysicalRect(button);
            var bar = PhysicalRect(host);
            if (b.Width <= 0 || b.Height <= 0 || bar.Width <= 0 || bar.Height <= 0) return null;
            var screen = System.Windows.Forms.Screen.FromRectangle(bar);
            if (!screen.Bounds.IntersectsWith(b)) return null;
            return new(b, bar, screen.WorkingArea, host.Panel.Position, screen.DeviceName);
        }
        catch { return null; }
    }
    private static Rectangle PhysicalRect(FrameworkElement element)
    {
        var a = element.PointToScreen(new System.Windows.Point(0, 0));
        var b = element.PointToScreen(new System.Windows.Point(element.ActualWidth, element.ActualHeight));
        return Rectangle.FromLTRB((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
    }

    private sealed record WindowInfo(string Class, string Executable, uint Pid, uint Style, uint ExStyle,
        Rectangle Bounds, bool Visible, int Cloaked, IntPtr Previous, bool ShellOwner);
    private static WindowInfo? Inspect(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            var exe = p.MainModule?.FileName;
            if (string.IsNullOrEmpty(exe)) return null;
            int hr = DwmGetWindowAttribute(hwnd, 14, out int cloak, sizeof(int));
            GetWindowThreadProcessId(GetShellWindow(), out uint shellPid);
            return new(ClassOf(hwnd), exe, pid, unchecked((uint)GetWindowLong(hwnd, -16)),
                unchecked((uint)GetWindowLong(hwnd, -20)), Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),
                IsWindowVisible(hwnd), hr == 0 ? cloak : -1, GetWindow(hwnd, 3), pid == shellPid);
        }
        catch { return null; }
    }
    private static void Record(string kind, WindowInfo i) =>
        AddLog($"{kind}: class={i.Class}; exe={i.Executable}; pid={i.Pid}; rect={i.Bounds}; visible={i.Visible}; cloaked={i.Cloaked}; style={i.Style:X8}; exStyle={i.ExStyle:X8}; previousZ={i.Previous.ToInt64():X}; shellOwner={i.ShellOwner}");
    private static void AddLog(string s)
    {
        if (Log.Count >= 32) Log.Dequeue();
        Log.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " " + s);
    }
    private static IntPtr Root(IntPtr hwnd) => hwnd == IntPtr.Zero ? hwnd : GetAncestor(hwnd, GaRoot);
    private static string ClassOf(IntPtr hwnd) { var s = new StringBuilder(256); GetClassName(hwnd,s,s.Capacity); return s.ToString(); }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate void WinEventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEventProc proc,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd,uint cmd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder buffer,int max);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd,uint attribute,out int value,int size);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hwnd,IntPtr rect,IntPtr region,uint flags);
}

internal static class Start11MenuPolicy
{
    internal static bool Eligible(string cls, string exe, uint style, Rectangle bounds, uint exStyle = 0, bool shellOwner = false)
    {
        if (string.IsNullOrWhiteSpace(cls) || string.IsNullOrWhiteSpace(exe) ||
            bounds.Width < 100 || bounds.Height < 100 || (style & 0x80000000u) == 0 ||
            (style & 0x40000000u) != 0 || (style & 0x00C00000u) == 0x00C00000u) return false;
        // No generic taskbars, Explorer folders, desktop, system dialogs or stock Start host.
        if (new[] { "Shell_TrayWnd","Shell_SecondaryTrayWnd","Progman","WorkerW","CabinetWClass",
            "ExploreWClass","#32770","Windows.UI.Core.CoreWindow","ApplicationFrameWindow",
            "XamlExplorerHostIslandWindow","Windows.UI.Composition.DesktopWindowContentBridge" }
            .Contains(cls,StringComparer.OrdinalIgnoreCase)) return false;
        var file = Path.GetFileName(exe);
        bool explorer = string.Equals(exe, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase);
        // Owner-captured Start11 on Windows 11: the legacy Start host is DV2ControlHost.
        // Require its observed visible popup / layered topmost tool-window fingerprint,
        // the real Explorer image and current desktop shell PID. Calibration remains mandatory.
        if (string.Equals(cls, "DV2ControlHost", StringComparison.OrdinalIgnoreCase))
            return explorer && shellOwner && (style & 0x10000000u) != 0 &&
                (exStyle & 0x00080088u) == 0x00080088u;
        bool stardock = exe.Contains("Stardock",StringComparison.OrdinalIgnoreCase) &&
            exe.Contains("Start11",StringComparison.OrdinalIgnoreCase) &&
            file.StartsWith("Start",StringComparison.OrdinalIgnoreCase) &&
            !file.Contains("Config",StringComparison.OrdinalIgnoreCase) &&
            !file.Contains("Service",StringComparison.OrdinalIgnoreCase);
        // Explorer-hosted windows additionally need a distinctive Start-related class.
        return stardock || (explorer && (cls.Contains("Start",StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Stardock",StringComparison.OrdinalIgnoreCase)));
    }

    internal static Point Position(Size menu, Rectangle button, Rectangle bar, Rectangle work, PanelPosition edge)
    {
        int x = edge switch { PanelPosition.Left => bar.Right, PanelPosition.Right => bar.Left-menu.Width, _ => button.Left };
        int y = edge switch { PanelPosition.Top => bar.Bottom, PanelPosition.Bottom => bar.Top-menu.Height, _ => button.Top };
        return new(Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-menu.Width)),
            Math.Clamp(y,work.Top,Math.Max(work.Top,work.Bottom-menu.Height)));
    }
}
