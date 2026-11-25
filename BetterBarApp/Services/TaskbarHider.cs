using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterBarApp.Services;

/// <summary>
/// Maintains native Explorer taskbar suppression while BBL is running.
/// ManagedShell still owns the shared AppBar integration, but its class-only
/// lookup is not authoritative: BBL's tray host also uses Shell_TrayWnd.
/// </summary>
public static class TaskbarHider
{
    private const string PrimaryClass = "Shell_TrayWnd";
    private const string SecondaryClass = "Shell_SecondaryTrayWnd";
    private const uint AutoHide = 1;
    private const uint AbmGetState = 4;
    private const uint AbmSetState = 10;
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectShow = 0x8002;
    private const uint WinEventSkipOwnProcess = 2; // out-of-context delivery is zero
    private const uint SwpNoSize = 1, SwpNoMove = 2, SwpNoZOrder = 4,
        SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80;

    private static readonly object VisibilityLock = new();
    private static readonly uint OwnPid = (uint)Environment.ProcessId;
    private static readonly WinEventProc EventCallback = OnWindowEvent;
    private static volatile bool _hiding;
    private static uint? _savedState;
    private static IntPtr _eventHook;
    private static System.Threading.Timer? _watchdog;
    private static int _verificationBusy;
    private static long _lastVerification;
    private static long _nextWarning;

    // Pure ownership policy: the class alone is insufficient, because the
    // notification-area host creates a window with the primary taskbar class.
    public static bool IsNativeTaskbar(string className, uint ownerPid, uint shellPid, uint ownPid) =>
        shellPid != 0 && ownerPid == shellPid && ownerPid != ownPid &&
        (className == PrimaryClass || className == SecondaryClass);

    public static void HideAll()
    {
        lock (VisibilityLock)
        {
            if (_hiding) return;
            // The shared AppBar manager must see the hide preference before panels register.
            _ = ShellService.AppBarManager;
            uint shellPid = ShellPid();
            IntPtr primary = FindPrimary(shellPid);
            _savedState = primary == IntPtr.Zero ? null : ReadState(primary);
            ShellService.ExplorerHelper.HideExplorerTaskbar = true;
            _hiding = true;
            // Hook from the WPF thread (which pumps out-of-context WinEvents).
            _eventHook = SetWinEventHook(EventObjectCreate, EventObjectShow, IntPtr.Zero,
                EventCallback, 0, 0, WinEventSkipOwnProcess);
            if (_eventHook == IntPtr.Zero)
                Warn("WinEvent hook unavailable; periodic verification remains active.");
            // Synchronously suppress before initial AppBar positioning; subsequent checks
            // are performed on workers, independent of WPF render/dispatcher load.
            VerifyNative();
            _watchdog = new System.Threading.Timer(_ => QueueVerification(), null, 500, 500);
        }
    }

    public static void ShowAll()
    {
        lock (VisibilityLock)
        {
            if (!_hiding) return;
            _hiding = false;
            _watchdog?.Dispose();
            _watchdog = null;
            if (_eventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_eventHook);
                _eventHook = IntPtr.Zero;
            }

            try { ShellService.ExplorerHelper.HideExplorerTaskbar = false; }
            finally
            {
                // The helper may have selected the BBL tray host or retained a stale
                // startup preference. Restore the actual Explorer windows and our snapshot.
                uint shellPid = ShellPid();
                IntPtr primary = FindPrimary(shellPid);
                try
                {
                    foreach (IntPtr hwnd in NativeWindows(shellPid))
                        SetVisibility(hwnd, shellPid, show: true);
                    if (primary != IntPtr.Zero && _savedState is uint state)
                        WriteState(primary, state);
                }
                finally { _savedState = null; }
            }
        }
    }

    // Existing panel pointer notifications are a supplemental recovery path,
    // not a 50 Hz polling loop. WinEvents can bypass this input throttle.
    public static void Reassert()
    {
        if (Environment.TickCount64 - Interlocked.Read(ref _lastVerification) >= 250)
            QueueVerification();
    }

    private static void OnWindowEvent(IntPtr hook, uint eventType, IntPtr hwnd,
        int objectId, int childId, uint eventThread, uint eventTime)
    {
        if (!_hiding || hwnd == IntPtr.Zero || objectId != 0 || childId != 0 ||
            (eventType != EventObjectCreate && eventType != EventObjectShow)) return;

        // Never enqueue work for our own tray, children or arbitrary applications.
        uint shellPid = ShellPid();
        if (OwnsNativeWindow(hwnd, shellPid))
            QueueVerification();
    }

    private static void QueueVerification()
    {
        if (!_hiding || Interlocked.CompareExchange(ref _verificationBusy, 1, 0) != 0) return;
        if (!ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (VisibilityLock)
                {
                    if (_hiding) VerifyNative();
                }
            }
            catch (Exception ex) { Warn(ex.Message); }
            finally { Interlocked.Exchange(ref _verificationBusy, 0); }
        }))
            Interlocked.Exchange(ref _verificationBusy, 0);
    }

    private static void VerifyNative()
    {
        Interlocked.Exchange(ref _lastVerification, Environment.TickCount64);
        uint shellPid = ShellPid();
        IntPtr primary = FindPrimary(shellPid);
        // Re-discover windows on every check: Explorer can restart or recreate
        // a taskbar even when its PID is unchanged. No stale HWND is retained.
        if (primary != IntPtr.Zero)
        {
            uint state = ReadState(primary);
            _savedState ??= state;
            // Auto-hide releases Explorer's work-area reservation. Reapply it
            // only if lost; simply hiding a window does not release that area.
            if ((state & AutoHide) == 0 && OwnsNativeWindow(primary, shellPid))
                WriteState(primary, AutoHide);
        }

        foreach (IntPtr hwnd in NativeWindows(shellPid))
            SetVisibility(hwnd, shellPid, show: false);
    }

    private static uint ShellPid()
    {
        IntPtr shell = GetShellWindow();
        return shell != IntPtr.Zero && GetWindowThreadProcessId(shell, out uint pid) != 0 ? pid : 0;
    }

    private static IntPtr FindPrimary(uint shellPid)
    {
        foreach (IntPtr hwnd in WindowsOfClass(PrimaryClass, shellPid))
            return hwnd;
        return IntPtr.Zero;
    }

    private static IEnumerable<IntPtr> NativeWindows(uint shellPid)
    {
        foreach (IntPtr hwnd in WindowsOfClass(PrimaryClass, shellPid)) yield return hwnd;
        foreach (IntPtr hwnd in WindowsOfClass(SecondaryClass, shellPid)) yield return hwnd;
    }

    private static IEnumerable<IntPtr> WindowsOfClass(string className, uint shellPid)
    {
        if (shellPid == 0 || shellPid == OwnPid) yield break;
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, className, null)) != IntPtr.Zero)
        {
            if (GetWindowThreadProcessId(hwnd, out uint ownerPid) != 0 &&
                IsNativeTaskbar(className, ownerPid, shellPid, OwnPid))
                yield return hwnd;
        }
    }

    private static bool OwnsNativeWindow(IntPtr hwnd, uint shellPid)
    {
        if (shellPid == 0 || GetWindowThreadProcessId(hwnd, out uint ownerPid) == 0 ||
            ownerPid != shellPid || ownerPid == OwnPid) return false;
        var name = new StringBuilder(64);
        return GetClassName(hwnd, name, name.Capacity) != 0 &&
            IsNativeTaskbar(name.ToString(), ownerPid, shellPid, OwnPid);
    }

    private static void SetVisibility(IntPtr hwnd, uint shellPid, bool show)
    {
        if (IsWindowVisible(hwnd) == show || !OwnsNativeWindow(hwnd, shellPid)) return;
        // Synchronous hide/show is serialized with shutdown. Do not move, activate,
        // resize or change the z-order of another application's window.
        if (!SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate |
            (show ? SwpShowWindow : SwpHideWindow)))
            Warn($"SetWindowPos failed ({Marshal.GetLastWin32Error()}); will retry while enabled.");
        else if (IsWindowVisible(hwnd) != show)
            Warn("Explorer taskbar visibility did not match the requested state.");
    }

    private static uint ReadState(IntPtr hwnd)
    {
        var data = AppBarData.ForWindow(hwnd);
        return (uint)SHAppBarMessage(AbmGetState, ref data).ToUInt64();
    }

    private static void WriteState(IntPtr hwnd, uint state)
    {
        var data = AppBarData.ForWindow(hwnd);
        data.Param = new IntPtr((long)state);
        SHAppBarMessage(AbmSetState, ref data);
    }

    private static void Warn(string message)
    {
        long now = Environment.TickCount64;
        long next = Interlocked.Read(ref _nextWarning);
        if (now >= next && Interlocked.CompareExchange(ref _nextWarning, now + 10000, next) == next)
            Trace.TraceWarning("BBL TaskbarHider: " + message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size;
        public IntPtr Window;
        public uint Callback;
        public uint Edge;
        public int Left, Top, Right, Bottom;
        public IntPtr Param;
        public static AppBarData ForWindow(IntPtr hwnd) =>
            new() { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = hwnd };
    }

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd,
        int objectId, int childId, uint eventThread, uint eventTime);

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int capacity);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
        WinEventProc callback, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
}
