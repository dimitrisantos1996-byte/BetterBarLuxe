using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace BetterBarApp.Services;

/// <summary>One-shot placement of genuinely new, standard, foreground application windows.
/// No injection, input interception, periodic desktop enumeration or relocation of existing windows.</summary>
internal static class CursorWindowPlacement
{
    private const uint Create = 0x8000, Destroy = 0x8001, Foreground = 3;
    private static readonly WinEventProc Callback = OnEvent;
    private static IntPtr _objects, _focus;
    private static DispatcherTimer? _timer;
    private static int _attempted,_accepted,_skipped;
    public static string Diagnostics => $"Cursor placement: {(_objects!=IntPtr.Zero ? "enabled" : "disabled")} · attempted {_attempted} · accepted {_accepted} · skipped {_skipped}";
    private static readonly Dictionary<IntPtr, Candidate> Pending = new();
    private sealed record Candidate(uint Pid, string Device, long Expires, long Created);

    public static void Enable()
    {
        if (_objects != IntPtr.Zero) return;
        try
        {
            _objects = SetWinEventHook(Create,Destroy,IntPtr.Zero,Callback,0,0,2);
            _focus = SetWinEventHook(Foreground,Foreground,IntPtr.Zero,Callback,0,0,2);
            if (_objects == IntPtr.Zero || _focus == IntPtr.Zero) Disable();
        }
        catch { Disable(); }
    }
    public static void Disable()
    {
        if (_objects != IntPtr.Zero) UnhookWinEvent(_objects);
        if (_focus != IntPtr.Zero) UnhookWinEvent(_focus);
        _objects = _focus = IntPtr.Zero;
        _timer?.Stop(); _timer = null;
        Pending.Clear();
    }

    private static void OnEvent(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time)
    {
        if (_objects == IntPtr.Zero || hwnd == IntPtr.Zero || obj != 0 || child != 0) return;
        try
        {
            if (evt == Destroy) { Pending.Remove(hwnd); return; }
            if (evt == Create)
            {
                if (GetAncestor(hwnd,2) != hwnd || (GetWindowLong(hwnd,-16) & 0x40000000) != 0) return;
                GetWindowThreadProcessId(hwnd,out uint pid);
                if (pid == 0 || pid == (uint)Environment.ProcessId || Forms.Screen.AllScreens.Length < 2) return;
                long now = Environment.TickCount64;
                if (Pending.Count >= 128) Pending.Remove(Pending.MinBy(pair => pair.Value.Created).Key);
                Pending[hwnd] = new Candidate(pid,Forms.Screen.FromPoint(Forms.Cursor.Position).DeviceName,now+8000,now);
            }
            if (Pending.Count != 0 && _timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(150) };
                _timer.Tick += (_,_) => Check();
                _timer.Start();
            }
        }
        catch { }
    }

    private static void Check()
    {
        try
        {
            long now = Environment.TickCount64;
            foreach (var item in Pending.Where(p => p.Value.Expires < now).ToArray()) Pending.Remove(item.Key);
            IntPtr hwnd = GetForegroundWindow();
            if (!Pending.TryGetValue(hwnd,out var candidate) || now-candidate.Created < 300) return;
            // Only attempt when fully visible and recognisably an ordinary app window.
            // Brief splash windows, owned dialogs, shell surfaces and protected apps are ignored.
            if (!IsWindowVisible(hwnd)) return;
            Pending.Remove(hwnd);
            if (!AppPrefs.OpenWindowsOnCursorMonitor || !Eligible(hwnd,candidate.Pid)) { ++_skipped; return; }
            var destination = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName.Equals(candidate.Device,StringComparison.OrdinalIgnoreCase));
            if (destination == null) return;
            var source = Forms.Screen.FromHandle(hwnd);
            if (source.DeviceName == destination.DeviceName) return;
            if (!GetWindowRect(hwnd,out var current)) return;
            var frame = current.Rectangle;
            if (DwmGetRect(hwnd,9,out var visible,16)==0) frame = visible.Rectangle;
            // Maximised captioned apps can fill a monitor with an auto-hidden taskbar;
            // genuine borderless fullscreen apps were already excluded by Eligible.
            if (!IsZoomed(hwnd) && AdaptivePerformance.Covers(frame,source.Bounds)) return;
            if (IsZoomed(hwnd))
            {
                var placement = new WINDOWPLACEMENT { Length=Marshal.SizeOf<WINDOWPLACEMENT>() };
                if (!GetWindowPlacement(hwnd,ref placement)) return;
                // For standard top-level windows WINDOWPLACEMENT uses workspace
                // coordinates. Translate via the monitor's work-area inset.
                var normal = placement.Normal.Rectangle;
                normal.Offset(source.WorkingArea.Left-source.Bounds.Left, source.WorkingArea.Top-source.Bounds.Top);
                var target = Place(normal,source.WorkingArea,destination.WorkingArea);
                target.Offset(destination.Bounds.Left-destination.WorkingArea.Left,destination.Bounds.Top-destination.WorkingArea.Top);
                placement.Normal = RECT.From(target);
                placement.ShowCmd = 3; // preserve maximised state
                ++_attempted;
                if(SetWindowPlacement(hwnd,ref placement)) ++_accepted;
            }
            else
            {
                var target = Place(current.Rectangle,source.WorkingArea,destination.WorkingArea);
                ++_attempted;
                if(SetWindowPos(hwnd,IntPtr.Zero,target.X,target.Y,target.Width,target.Height,0x4014)) ++_accepted;
            }
        }
        catch { }
        finally
        {
            if (Pending.Count == 0) { _timer?.Stop(); _timer=null; }
        }
    }

    private static bool Eligible(IntPtr hwnd,uint pid)
    {
        GetWindowThreadProcessId(hwnd,out uint actual);
        if (actual != pid || GetAncestor(hwnd,2) != hwnd || GetWindow(hwnd,4) != IntPtr.Zero || IsIconic(hwnd)) return false;
        int style = GetWindowLong(hwnd,-16), ex = GetWindowLong(hwnd,-20);
        if ((style & 0x00C00000) != 0x00C00000 || (style & 0x00080000)==0 ||
            (style & 0x00050000)==0 || (ex & 0x08000080)!=0) return false;
        if (DwmGetInt(hwnd,14,out int cloak,4)==0 && cloak!=0) return false;
        var cls = new StringBuilder(256);
        if (GetClassName(hwnd,cls,cls.Capacity)==0 || GetWindowTextLength(hwnd)==0) return false;
        string name = cls.ToString();
        if (name is "#32770" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return false;
        // Avoid relocating shell/system UI. Explorer folder windows are ordinary apps.
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)actual);
            string app = process.ProcessName.ToLowerInvariant();
            if (app == "explorer" && name != "CabinetWClass" && name != "ExploreWClass") return false;
            if (app is "shellexperiencehost" or "startmenuexperiencehost" or "searchhost" or "searchapp" or "lockapp" or "logonui" or "systemsettings" or "applicationframehost" or "taskmgr" or "dwm" or "winlogon" or "textinputhost" or "securityhealthsystray") return false;
        }
        catch { return false; }
        return true;
    }

    // Preserve physical window dimensions unless they exceed the destination's work area.
    // Translate relative position proportionally, then clamp fully on screen.
    internal static Rectangle Place(Rectangle window,Rectangle source,Rectangle destination)
    {
        if (window.Width<=0 || window.Height<=0 || source.Width<=0 || source.Height<=0 || destination.Width<=0 || destination.Height<=0) return window;
        int width=Math.Min(window.Width,destination.Width),height=Math.Min(window.Height,destination.Height);
        int x=destination.Left+(int)Math.Round((double)(window.Left-source.Left)*destination.Width/source.Width);
        int y=destination.Top+(int)Math.Round((double)(window.Top-source.Top)*destination.Height/source.Height);
        return new Rectangle(Math.Clamp(x,destination.Left,destination.Right-width),
            Math.Clamp(y,destination.Top,destination.Bottom-height),width,height);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT
    {
        public int Left,Top,Right,Bottom;
        public Rectangle Rectangle => Rectangle.FromLTRB(Left,Top,Right,Bottom);
        public static RECT From(Rectangle r) => new() { Left=r.Left,Top=r.Top,Right=r.Right,Bottom=r.Bottom };
    }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT
    { public int Length,Flags,ShowCmd; public POINT Min,Max; public RECT Normal; }
    private delegate void WinEventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr dll,WinEventProc proc,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,StringBuilder name,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd,ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd,ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetInt(IntPtr hwnd,int attr,out int value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetRect(IntPtr hwnd,int attr,out RECT value,int size);
}
