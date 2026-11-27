using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using BetterBarApp.Windows;
using Forms = System.Windows.Forms;
using Rect = System.Drawing.Rectangle;

namespace BetterBarApp.Services;

/// <summary>Observes shell Start activation; never moves the shell or intercepts input.</summary>
internal static class StartCompanionService
{
    private static readonly EventProc Callback = ForegroundChanged;
    private static IntPtr _hook, _shell;
    private static StartMenuWindow? _menu;
    private static DispatcherTimer? _timer;
    private static int _attempts;
    private static bool _enabled;

    internal static void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        Start11KeyboardObserver.SetCompanion(OnGesture);
        _hook = SetWinEventHook(3, 3, IntPtr.Zero, Callback, 0, 0, 0);
    }

    internal static void Disable()
    {
        _enabled = false;
        Start11KeyboardObserver.SetCompanion(null);
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        Close();
    }

    private static void OnGesture(Start11KeyIntent intent)
    {
        if (!_enabled) return;
        if (intent == Start11KeyIntent.Shortcut) { Close(); return; }
        if (_menu != null) { Close(); return; }
        Probe();
    }

    private static void ForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (!_enabled || obj != 0 || child != 0) return;
        try
        {
            if (_menu != null && hwnd == new WindowInteropHelper(_menu).Handle) return;
            if (hwnd == _shell && _menu != null) return;
            if (_menu != null) Close();
            if (!Start11KeyboardObserver.CorrectionBlocked && IsStart(hwnd)) Probe();
        }
        catch { Close(); }
    }

    private static void Probe()
    {
        _timer?.Stop();
        _attempts = 0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _timer.Tick += Tick;
        _timer.Start();
    }

    private static void Tick(object? sender, EventArgs e)
    {
        try
        {
            if (!_enabled || Start11KeyboardObserver.CorrectionBlocked) { Close(); return; }
            if (_menu != null)
            {
                var fg = GetForegroundWindow();
                if (fg == new WindowInteropHelper(_menu).Handle) return;
                if (fg != _shell || !IsWindowVisible(_shell)) Close();
                return;
            }
            var hwnd = GetForegroundWindow();
            if (IsStart(hwnd) && GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top)
            {
                Show(hwnd, Rect.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
                return;
            }
            if (++_attempts >= 12) Close();
        }
        catch { Close(); }
    }

    private static bool IsStart(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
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

    private static void Show(IntPtr hwnd, Rect shell)
    {
        var screen = Forms.Screen.FromRectangle(shell);
        var button = PanelManager.LivePanels()
            .Where(w => Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle).DeviceName == screen.DeviceName)
            .Select(w => w.FindStartButton()).FirstOrDefault(b => b != null)
            ?? PanelManager.FindPrimaryStartButton();
        var menu = button?.CreateCompanion();
        if (menu == null) { Close(); return; }
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(button!).DpiScaleX;
        if (dpi <= 0) dpi = 1;
        var work = screen.WorkingArea;
        var gap = 8;
        int right = work.Right - shell.Right - gap, left = shell.Left - work.Left - gap;
        bool useRight = right >= left;
        int space = Math.Max(right, left);
        // Do not cover the native Start menu on narrow displays.
        if (space < 360 * dpi) { menu.Close(); Close(); return; }
        menu.Width = Math.Min(menu.Width, space / dpi);
        menu.Height = Math.Min(menu.Height, work.Height / dpi);
        menu.Left = (useRight ? shell.Right + gap : shell.Left - gap - menu.Width * dpi) / dpi;
        menu.Top = Math.Clamp(shell.Bottom - menu.Height * dpi, work.Top, Math.Max(work.Top, work.Bottom - menu.Height * dpi)) / dpi;
        menu.ShowActivated = false;
        _shell = hwnd;
        _menu = menu;
        menu.Closed += (_, _) => { if (_menu == menu) { _menu = null; _shell = IntPtr.Zero; _timer?.Stop(); } };
        menu.Show();
        if (_timer != null) _timer.Interval = TimeSpan.FromMilliseconds(150);
    }

    private static void Close()
    {
        _timer?.Stop(); _timer = null;
        var menu = _menu;
        _menu = null; _shell = IntPtr.Zero;
        if (menu != null) menu.Close();
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    private delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,EventProc callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder name,int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
}
