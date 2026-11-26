using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BetterBarApp.Services;

/// <summary>
/// Experimental, non-activating native composition hint for invisible Start11 menus.
/// Not a supported DWM/Start11 contract. Owns only BBL's tiny native windows.
/// All HWND creation/destruction occurs on the WPF dispatcher thread.
/// </summary>
public static class Start11CompatibilityOverlay
{
    private const uint WsPopup = 0x80000000;
    private const uint SsBlackRect = 0x00000004;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x00000002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const byte Alpha = 1;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly Start11OverlaySet Windows = new(Create, Destroy);
    private static Dispatcher? _dispatcher;
    private static bool _enabled;
    private static bool _subscribed;

    public static void Enable()
    {
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        dispatcher.VerifyAccess();
        _dispatcher = dispatcher;
        if (!_enabled)
        {
            _enabled = true;
            try
            {
                SystemEvents.DisplaySettingsChanged += DisplaysChanged;
                _subscribed = true;
            }
            catch (Exception ex) { Trace.TraceWarning("Start11 overlay display notification: " + ex.Message); }
        }
        Refresh();
    }

    public static void Disable()
    {
        _dispatcher?.VerifyAccess();
        _enabled = false;
        if (_subscribed)
        {
            SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
            _subscribed = false;
        }
        Windows.Clear();
        _dispatcher = null;
    }

    private static void DisplaysChanged(object? sender, EventArgs e)
    {
        // SystemEvents may arrive on a separate thread. A queued callback after
        // disabling must not recreate windows.
        var dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Refresh));
    }

    private static void Refresh()
    {
        if (!_enabled) return;
        try
        {
            Windows.Reconcile(System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds));
        }
        catch (Exception ex) { Trace.TraceWarning("Start11 overlay refresh: " + ex.Message); }
    }

    private static IntPtr Create(Rectangle bounds)
    {
        // STATIC/SS_BLACKRECT paints a real black pixel using the built-in Win32
        // class. Apply alpha before showing so there is no opaque startup flash.
        var hwnd = CreateWindowExW(
            WsExTopmost | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate,
            "STATIC", "", WsPopup | SsBlackRect,
            bounds.X, bounds.Y, bounds.Width, bounds.Height,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            Warn("CreateWindowExW");
            return IntPtr.Zero;
        }
        if (!SetLayeredWindowAttributes(hwnd, 0, Alpha, LwaAlpha))
        {
            Warn("SetLayeredWindowAttributes");
            Destroy(hwnd);
            return IntPtr.Zero;
        }
        if (!SetWindowPos(hwnd, HwndTopmost, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SwpNoActivate | SwpShowWindow))
        {
            Warn("SetWindowPos");
            Destroy(hwnd);
            return IntPtr.Zero;
        }
        UpdateWindow(hwnd);
        return hwnd;
    }

    private static void Destroy(IntPtr hwnd)
    {
        if (!DestroyWindow(hwnd)) Warn("DestroyWindow");
    }

    private static void Warn(string operation) =>
        Trace.TraceWarning($"Start11 overlay {operation} failed: {Marshal.GetLastWin32Error()}");

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
        IntPtr instance, IntPtr param);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
        int width, int height, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);
}

/// <summary>Pure monitor/handle lifecycle, injectable for non-interactive CI tests.</summary>
internal sealed class Start11OverlaySet(Func<Rectangle, IntPtr> create, Action<IntPtr> destroy)
{
    private readonly Dictionary<Rectangle, IntPtr> _windows = new();

    internal void Reconcile(IEnumerable<Rectangle> monitors)
    {
        var targets = monitors.Where(r => r.Width > 0 && r.Height > 0)
            .Select(r => new Rectangle(r.Left, r.Top, 1, 1)).ToHashSet();
        foreach (var stale in _windows.Keys.Where(r => !targets.Contains(r)).ToArray())
        {
            destroy(_windows[stale]);
            _windows.Remove(stale);
        }
        foreach (var target in targets)
        {
            if (_windows.ContainsKey(target)) continue;
            var hwnd = create(target);
            if (hwnd != IntPtr.Zero) _windows.Add(target, hwnd);
        }
    }

    internal void Clear()
    {
        foreach (var hwnd in _windows.Values) destroy(hwnd);
        _windows.Clear();
    }
}
