using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using BetterBarApp.Models;
using BetterBarApp.Windows;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace BetterBarApp.Services;

/// <summary>Optional positioning of the calibrated native Windows Quick Settings flyout.
/// No global event/keyboard hooks, no changes to input, and no persistent polling.
/// Only an explicit BBL speaker-button opening starts a bounded foreground probe.</summary>
public static class QuickSettingsPositioning
{
    private const uint GaRoot = 2;
    private const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10, Async = 0x4000;
    private static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static DispatcherTimer? _capture, _pending;
    private static WindowInfo? _candidate;
    private static readonly Queue<string> Log = new();
    private static string? _status;
    // Per-session original host geometries, never overwritten by BBL's own resize.
    private static readonly Dictionary<string, Size> NativeSizes = new(StringComparer.OrdinalIgnoreCase);
    private static IntPtr _lastResizedHwnd;
    private static uint _lastResizedPid;
    private static Size _lastRequestedSize;
    private static bool Calibrated => !string.IsNullOrWhiteSpace(AppPrefs.QuickSettingsClass) &&
        !string.IsNullOrWhiteSpace(AppPrefs.QuickSettingsExecutable);

    public static string Status => _status ?? (Calibrated
        ? "Calibrated: " + AppPrefs.QuickSettingsClass + ". Click a BBL speaker button to test."
        : "Not calibrated. Windows controls flyout placement.");
    public static string? CandidateDescription => _candidate is { } c ? $"{c.Class} | {c.Executable}" : null;
    public static string Diagnostics => "Quick Settings positioning: " + Status + "\r\n" + string.Join("\r\n", Log);

    public static void Capture(Action complete)
    {
        CancelPending();
        _capture?.Stop();
        _candidate = null;
        _status = "Open Windows Quick Settings now (Win+A); leave open for 5 seconds.";
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(5) };
        _capture = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop(); _capture = null;
            if (Inspect(ForegroundRoot()) is { } i)
            {
                Record("capture", i);
                if (Eligible(i))
                {
                    _candidate = i;
                    _status = "Captured " + i.Class + ". Dismiss Quick Settings and confirm.";
                }
                else _status = "Window not eligible: " + i.Class + ". Copy diagnostics; nothing will be moved.";
            }
            else _status = "Could not inspect foreground window. Try again with Quick Settings open.";
            complete();
        };
        timer.Start();
    }

    public static void ApproveCapture()
    {
        if (_candidate is not { } i || !Eligible(i)) return;
        AppPrefs.QuickSettingsClass = i.Class;
        AppPrefs.QuickSettingsExecutable = i.Executable;
        AppPrefs.Save();
        _candidate = null;
        _status = null;
    }

    public static void ResetCalibration()
    {
        Shutdown();
        AppPrefs.QuickSettingsClass = null;
        AppPrefs.QuickSettingsExecutable = null;
        AppPrefs.Save();
        _status = null;
    }

    public static void Shutdown()
    {
        CancelPending();
        _capture?.Stop(); _capture = null;
        _candidate = null;
        NativeSizes.Clear();
        _lastResizedHwnd = IntPtr.Zero;
        _lastResizedPid = 0;
        _lastRequestedSize = Size.Empty;
    }

    internal static void CancelPending()
    {
        _pending?.Stop(); _pending = null;
    }

    internal static void Begin(FrameworkElement source, Action onMiss)
    {
        CancelPending();
        if (!Calibrated || _capture != null || !source.IsLoaded || !source.IsVisible ||
            Window.GetWindow(source) is not PanelWindow host || !host.IsLoaded || !host.IsVisible) return;
        try
        {
            var button = PhysicalRect(source);
            var bar = PhysicalRect(host);
            var screen = System.Windows.Forms.Screen.FromRectangle(button);
            if (button.Width <= 0 || button.Height <= 0 || bar.Width <= 0 || bar.Height <= 0 ||
                !screen.Bounds.IntersectsWith(button)) return;
            var work = screen.WorkingArea;
            var edge = host.Panel.Position;
            uint targetDpi = (uint)Math.Round(System.Windows.Media.VisualTreeHelper.GetDpi(host).DpiScaleX * 96);
            var original = ForegroundRoot();
            // Win+A toggles, so an already focused flyout is a close request, not an open.
            if (Matches(Inspect(original)))
            { AddLog("button request while Quick Settings already focused; leaving native toggle alone"); return; }
            AddLog($"button opening: device={screen.DeviceName}; button={button}; bar={bar}; work={work}; edge={edge}; foregroundClass={ClassOf(original)}");
            IntPtr matched = IntPtr.Zero;
            uint matchedPid = 0;
            long started = Environment.TickCount64, first = 0;
            string? lastClass = null;
            bool settled = false;
            Size requestedSize = Size.Empty;
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(35) };
            _pending = timer;
            timer.Tick += (_, _) =>
            {
                try
                {
                    if (!ReferenceEquals(_pending, timer) || !Calibrated || !source.IsLoaded)
                    { Stop(); return; }
                    if (Environment.TickCount64 - started > 1000)
                    {
                        if (matched == IntPtr.Zero)
                        {
                            _status = "No calibrated foreground flyout appeared after speaker click.";
                            AddLog("opening timed out; clearing logical toggle");
                            onMiss();
                        }
                        else AddLog("verification timed out");
                        Stop(); return;
                    }
                    var hwnd = ForegroundRoot();
                    var cls = ClassOf(hwnd);
                    if (cls != lastClass) { AddLog("foreground class=" + cls); lastClass = cls; }
                    if (matched != IntPtr.Zero)
                    {
                        // Never move a closed, replaced or unfocused flyout during settling.
                        if (hwnd != matched || !IsWindowVisible(hwnd))
                        { AddLog("flyout lost focus or visibility; stopping correction"); onMiss(); Stop(); return; }
                        if (settled)
                        {
                            if (Environment.TickCount64 - first < 320) return;
                            if (Inspect(hwnd) is { } verified && verified.Pid == matchedPid && Matches(verified))
                                Record("after", verified);
                            else AddLog("final identity/visibility check failed");
                            Stop(); return;
                        }
                        if (Environment.TickCount64 - first < 120) return;
                        if (Inspect(hwnd) is { } after && after.Pid == matchedPid && Matches(after))
                        {
                            Record("settle", after);
                            Move(hwnd, after, button, bar, work, edge, requestedSize);
                            settled = true;
                        }
                        else { AddLog("settle identity/visibility check failed"); onMiss(); Stop(); }
                        return;
                    }
                    // Avoid process inspection for all unrelated foreground windows.
                    // Windows can briefly focus a shell intermediary, especially on
                    // another monitor. Wait for the exact calibrated foreground flyout
                    // until the deadline; never move a nonmatching window.
                    if (!string.Equals(cls, AppPrefs.QuickSettingsClass, StringComparison.Ordinal)) return;
                    if (Inspect(hwnd) is not { } info || !Matches(info)) return;
                    matched = hwnd; matchedPid = info.Pid; first = Environment.TickCount64;
                    Record("before", info);
                    uint sourceDpi = GetDpiForWindow(hwnd);
                    var sourceScreen = System.Windows.Forms.Screen.FromRectangle(info.Bounds);
                    bool crossMonitor = !string.Equals(sourceScreen.DeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase);
                    bool carriedResize = _lastResizedHwnd == hwnd && _lastResizedPid == info.Pid &&
                        _lastRequestedSize == info.Bounds.Size;
                    // Keep the first unmodified native-sized host for each monitor.
                    // A compacted secondary window must not become the primary baseline.
                    if (!carriedResize && QuickSettingsPolicy.IsFullHeightHost(info.Bounds.Size, sourceScreen.WorkingArea.Size))
                        NativeSizes.TryAdd(sourceScreen.DeviceName, info.Bounds.Size);
                    NativeSizes.TryGetValue(screen.DeviceName, out var nativeSize);
                    requestedSize = QuickSettingsPolicy.FitHostSize(info.Class, info.Bounds.Size, work.Size,
                        sourceDpi, targetDpi, crossMonitor, nativeSize, screen.Primary);
                    AddLog($"size plan: original={info.Bounds.Size}; sourceDpi={sourceDpi}; targetDpi={targetDpi}; crossMonitor={crossMonitor}; carriedResize={carriedResize}; nativeReference={nativeSize}; requested={requestedSize}");
                    Move(hwnd, info, button, bar, work, edge, requestedSize);
                }
                catch (Exception ex) { AddLog("positioning error: " + ex.GetType().Name); Stop(); }
            };
            timer.Start();
            void Stop()
            {
                timer.Stop();
                if (ReferenceEquals(_pending, timer)) _pending = null;
            }
        }
        catch (Exception ex) { AddLog("anchor error: " + ex.GetType().Name); }
    }

    private static void Move(IntPtr hwnd, WindowInfo info, Rectangle button, Rectangle bar, Rectangle work, PanelPosition edge, Size requestedSize)
    {
        // Recheck exact class/path/PID and foreground immediately before sending a move.
        if (ForegroundRoot() != hwnd || Inspect(hwnd) is not { } live || live.Pid != info.Pid || !Matches(live)) return;
        var size = requestedSize.IsEmpty ? live.Bounds.Size : requestedSize;
        var target = QuickSettingsPolicy.Position(size, button, bar, work, edge);
        bool needsMove = live.Bounds.Location != target;
        bool needsResize = live.Bounds.Size != size;
        bool accepted = (!needsMove && !needsResize) || SetWindowPos(hwnd, IntPtr.Zero, target.X, target.Y,
            size.Width, size.Height, (needsResize ? 0u : NoSize) | NoZOrder | NoActivate | Async);
        int error = accepted ? 0 : Marshal.GetLastWin32Error();
        if (accepted && needsResize)
        {
            _lastResizedHwnd = hwnd;
            _lastResizedPid = live.Pid;
            _lastRequestedSize = size;
        }
        _status = $"Matched {live.Class}; position/size request accepted={accepted}.";
        AddLog($"target={target.X},{target.Y}; size={size}; fromDevice={System.Windows.Forms.Screen.FromRectangle(live.Bounds).DeviceName}; needsMove={needsMove}; needsResize={needsResize}; accepted={accepted}; error={error}");
    }

    private static Rectangle PhysicalRect(FrameworkElement element)
    {
        var a = element.PointToScreen(new System.Windows.Point(0, 0));
        var b = element.PointToScreen(new System.Windows.Point(element.ActualWidth, element.ActualHeight));
        return Rectangle.FromLTRB((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
    }

    private sealed record WindowInfo(string Class, string Executable, uint Pid, Rectangle Bounds, bool Visible, int Cloaked);
    private static bool Eligible(WindowInfo i) => i.Visible && i.Cloaked <= 0 &&
        QuickSettingsPolicy.Eligible(i.Class, i.Executable, i.Bounds, WindowsRoot);
    private static bool Matches(WindowInfo? i) => i != null && Eligible(i) &&
        string.Equals(i.Class, AppPrefs.QuickSettingsClass, StringComparison.Ordinal) &&
        string.Equals(i.Executable, AppPrefs.QuickSettingsExecutable, StringComparison.OrdinalIgnoreCase);

    private static WindowInfo? Inspect(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || GetAncestor(hwnd, GaRoot) != hwnd || !GetWindowRect(hwnd, out var r)) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            var exe = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(exe)) return null;
            int hr = DwmGetWindowAttribute(hwnd, 14, out int cloak, sizeof(int));
            return new(ClassOf(hwnd), exe, pid, Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),
                IsWindowVisible(hwnd) && !IsIconic(hwnd), hr == 0 ? cloak : -1);
        }
        catch { return null; }
    }
    private static IntPtr ForegroundRoot()
    {
        var hwnd = GetForegroundWindow();
        return hwnd == IntPtr.Zero ? hwnd : GetAncestor(hwnd, GaRoot);
    }
    private static string ClassOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        var buffer = new StringBuilder(256);
        GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }
    private static void Record(string phase, WindowInfo i) =>
        AddLog($"{phase}: class={i.Class}; exe={i.Executable}; pid={i.Pid}; rect={i.Bounds}; visible={i.Visible}; cloaked={i.Cloaked}");
    private static void AddLog(string line)
    {
        if (Log.Count >= 48) Log.Dequeue();
        Log.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " " + line);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder buffer,int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd,uint attribute,out int value,int size);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
}

internal static class QuickSettingsPolicy
{
    internal static bool Eligible(string cls, string exe, Rectangle bounds, string windows)
    {
        if (bounds.Width < 100 || bounds.Height < 100 || string.IsNullOrWhiteSpace(exe) ||
            string.IsNullOrWhiteSpace(windows)) return false;
        try
        {
            string full = Path.GetFullPath(exe);
            string name = Path.GetFileName(full);
            string root = Path.GetFullPath(windows);
            bool system32 = string.Equals(Path.GetDirectoryName(full),Path.Combine(root,"System32"),StringComparison.OrdinalIgnoreCase);
            bool systemApp = full.StartsWith(Path.Combine(root,"SystemApps") + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
            if (!system32 && !systemApp) return false;
            // Same known native host/class pairs as NativeStartMenu's close path.
            return (cls == "ControlCenterWindow" && name.Equals("ShellHost.exe",StringComparison.OrdinalIgnoreCase)) ||
                   (cls == "Windows.UI.Core.CoreWindow" && systemApp && name.Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    // Scale once from the source window's DPI to the clicked monitor, then fit
    // each dimension independently. Keep the primary-monitor geometry unchanged
    // when it already fits; a cross-monitor host may be full-height rather than
    // the actual visible Quick Settings XAML surface.
    internal static Size FitSize(Size original, Size available, uint sourceDpi, uint targetDpi, bool crossMonitor)
    {
        double ratio = crossMonitor && sourceDpi > 0 && targetDpi > 0 ? (double)targetDpi/sourceDpi : 1;
        return new Size(Math.Clamp((int)Math.Round(original.Width*ratio),1,Math.Max(1,available.Width)),
            Math.Clamp((int)Math.Round(original.Height*ratio),1,Math.Max(1,available.Height)));
    }

    internal static bool IsFullHeightHost(Size size, Size work) =>
        work.Height > 0 && size.Height >= work.Height * 0.80 && size.Height <= work.Height &&
        size.Width > 0 && size.Width <= work.Width;

    internal static Size FitHostSize(string cls, Size original, Size work, uint sourceDpi,
        uint targetDpi, bool crossMonitor, Size nativeReference, bool targetPrimary)
    {
        if (cls != "ControlCenterWindow")
            return FitSize(original, work, sourceDpi, targetDpi, crossMonitor);
        if (!nativeReference.IsEmpty && IsFullHeightHost(nativeReference, work))
            return nativeReference;
        var fitted = FitSize(original, work, sourceDpi, targetDpi, crossMonitor);
        // The modern ControlCenterWindow on the owner's system is a tall
        // transparent host, not just the visible tile card. A previous monitor's
        // clipped height cannot be reused when returning to the larger primary.
        // Do not change the working smaller-monitor sizing or legacy flyouts.
        if (targetPrimary && fitted.Height < work.Height * 0.80)
            return new Size(fitted.Width, Math.Max(1, work.Height));
        return fitted;
    }

    internal static Point Position(Size menu, Rectangle button, Rectangle bar, Rectangle work, PanelPosition edge)
    {
        // Centre the flyout along the clicked button, adjacent to the whole bar.
        int x = edge switch { PanelPosition.Left => bar.Right, PanelPosition.Right => bar.Left-menu.Width,
            _ => button.Left + (button.Width-menu.Width)/2 };
        int y = edge switch { PanelPosition.Top => bar.Bottom, PanelPosition.Bottom => bar.Top-menu.Height,
            _ => button.Top + (button.Height-menu.Height)/2 };
        return new(Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-menu.Width)),
            Math.Clamp(y,work.Top,Math.Max(work.Top,work.Bottom-menu.Height)));
    }
}
