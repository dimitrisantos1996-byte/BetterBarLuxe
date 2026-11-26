using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace BetterBarApp.Services;

/// <summary>One native, non-activating caption companion for the active standard
/// window. No injection, foreign subclassing, keyboard hooks or idle polling.</summary>
public static class MonitorMoveService
{
    private const uint ForegroundEvent = 3, DestroyEvent = 0x8001, HideEvent = 0x8003, LocationEvent = 0x800B;
    private const uint NoActivate = 0x10, NoZOrder = 4, Async = 0x4000, Show = 0x40;
    private static readonly WinEventProc EventProc = OnEvent;
    private static IntPtr _foregroundHook, _objectHook, _target, _observed;
    private static readonly Queue<string> Log = new();
    private static string? _lastDiagnostic;
    public static string Diagnostics => "Monitor move button: " + (_enabled ? "enabled" : "disabled") + "\r\n" + string.Join("\r\n",Log);
    private static uint _targetPid;
    private static CaptionButton? _button;
    private static DispatcherTimer? _refresh, _move;
    private static Rectangle _shownBounds;
    private static bool _enabled;
    private static IntPtr _pressedTarget;
    private static uint _pressedPid;

    public static void Enable()
    {
        if (_enabled) return;
        try
        {
            _button = new CaptionButton();
            _foregroundHook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, EventProc, 0, 0, 0);
            _objectHook = SetWinEventHook(DestroyEvent, LocationEvent, IntPtr.Zero, EventProc, 0, 0, 0x2);
            if (_foregroundHook == IntPtr.Zero || _objectHook == IntPtr.Zero)
            { Disable(); return; }
            _enabled = true;
            ThemeService.PaletteChanged += ThemeChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
            ThemeChanged();
            _observed = GetForegroundWindow();
            QueueRefresh();
        }
        catch { Disable(); }
    }

    public static void Disable()
    {
        _enabled = false;
        CancelPress();
        _refresh?.Stop(); _refresh = null;
        _move?.Stop(); _move = null;
        ThemeService.PaletteChanged -= ThemeChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_objectHook != IntPtr.Zero) UnhookWinEvent(_objectHook);
        _foregroundHook = _objectHook = _target = _observed = IntPtr.Zero;
        _targetPid = 0;
        _shownBounds = Rectangle.Empty;
        _button?.DestroyHandle(); _button = null;
    }

    private static void DisplayChanged(object? sender, EventArgs e)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
            dispatcher.BeginInvoke(new Action(() => { HideButton(); QueueRefresh(); }));
    }

    private static void ThemeChanged()
    {
        if (_button == null) return;
        var brush = System.Windows.Application.Current?.TryFindResource("Accent") as System.Windows.Media.SolidColorBrush;
        var color = brush?.Color ?? System.Windows.Media.Colors.DodgerBlue;
        _button.Accent = Color.FromArgb(color.R,color.G,color.B);
        InvalidateRect(_button.Handle, IntPtr.Zero, false);
    }

    private static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (!_enabled || hwnd == IntPtr.Zero || (evt != ForegroundEvent && (obj != 0 || child != 0))) return;
        try
        {
            if (evt == ForegroundEvent)
            {
                _observed = GetForegroundWindow();
                // Ignore redundant foreground notifications for the same target.
                // Hiding the companion between mouse down and up loses the click.
                if (_observed != _target && _observed != _button?.Handle)
                {
                    CancelPress();
                    HideButton();
                }
                QueueRefresh();
            }
            else if (hwnd == _target || hwnd == _observed)
            {
                if (evt is DestroyEvent or HideEvent) HideButton();
                if (evt is DestroyEvent or HideEvent or LocationEvent) QueueRefresh();
            }
        }
        catch { HideButton(); }
    }

    private static void QueueRefresh()
    {
        if (!_enabled || _move != null || _pressedTarget != IntPtr.Zero) return;
        // Coalesce location events without a steady-state polling timer.
        if (_refresh != null) return;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) };
        _refresh = timer;
        int attempt = 0;
        timer.Tick += (_, _) =>
        {
            if (!_enabled || _move != null || _pressedTarget != IntPtr.Zero) { timer.Stop(); _refresh = null; return; }
            RefreshButton();
            // Some apps publish their caption geometry after the focus/maximise event.
            // Two bounded follow-up checks, even when the first attempt succeeded.
            if (++attempt >= 3) { timer.Stop(); _refresh = null; }
            else timer.Interval = TimeSpan.FromMilliseconds(attempt == 1 ? 90 : 180);
        };
        timer.Start();
    }

    private static void HideButton()
    {
        CancelPress();
        if (_button != null && _button.Handle != IntPtr.Zero) ShowWindow(_button.Handle, 0);
        _target = IntPtr.Zero; _targetPid = 0; _shownBounds = Rectangle.Empty;
    }

    private static void RefreshButton()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            _observed = hwnd;
            if (_button == null || Forms.Screen.AllScreens.Length < 2)
            { HideButton(); return; }
            if (!TryTarget(hwnd, out uint pid, out var window, out var caption))
            { HideButton(); return; }
            var screen = Forms.Screen.FromHandle(hwnd);
            uint dpi = GetDpiForWindow(hwnd);
            // Caption bounds can include the invisible maximised resize border.
            // Use the actual visible frame and monitor intersection for placement.
            var frame = DwmGetRect(hwnd,9,out var visible,16) == 0 &&
                visible.Rectangle.Width > 0 && visible.Rectangle.Height > 0 ? visible.Rectangle : window;
            var available = Rectangle.Intersect(frame,screen.Bounds);
            int size = Math.Clamp((int)Math.Round(22 * (dpi == 0 ? 96 : dpi) / 96.0), 18, 64);
            var bounds = MonitorMovePolicy.ButtonBounds(caption,available,size);
            if (bounds.IsEmpty)
            { Record($"placement rejected: hwnd={hwnd:X}; device={screen.DeviceName}; frame={frame}; caption={caption}; dpi={dpi}"); HideButton(); return; }
            if (_target == hwnd && _targetPid == pid && _shownBounds == bounds) return;
            _target = hwnd; _targetPid = pid; _shownBounds = bounds;
            // Never activate or change the foreign window's z-order. The tiny
            // companion exists only while its target owns foreground focus.
            if (!SetWindowPos(_button.Handle, new IntPtr(-1), bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|Show))
            { HideButton(); return; }
            InvalidateRect(_button.Handle, IntPtr.Zero, false);
            Record($"shown: hwnd={hwnd:X}; device={screen.DeviceName}; max={IsZoomed(hwnd)}; frame={frame}; caption={caption}; bounds={bounds}; dpi={dpi}");
        }
        catch (Exception ex) { Record("refresh failed: " + ex.GetType().Name); HideButton(); }
    }

    private static void Record(string line)
    {
        if (line == _lastDiagnostic) return;
        _lastDiagnostic = line;
        if (Log.Count >= 48) Log.Dequeue();
        Log.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " " + line);
    }

    private static bool TryTarget(IntPtr hwnd, out uint pid, out Rectangle window, out Rectangle caption)
    {
        pid = 0; window = caption = Rectangle.Empty;
        if (hwnd == IntPtr.Zero || GetAncestor(hwnd,2) != hwnd || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
        GetWindowThreadProcessId(hwnd,out pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return false;
        uint style = unchecked((uint)GetWindowLong(hwnd,-16)), ex = unchecked((uint)GetWindowLong(hwnd,-20));
        if ((style & 0x00C00000u) != 0x00C00000u || (style & 0x00080000u) == 0 ||
            (style & 0x00050000u) == 0 || (ex & 0x08000080u) != 0 || GetWindow(hwnd,4) != IntPtr.Zero)
        { Record($"ineligible caption: hwnd={hwnd:X}; style={style:X8}; ex={ex:X8}"); return false; }
        if (DwmGetInt(hwnd,14,out int cloak,4) == 0 && cloak != 0) return false;
        if (!GetWindowRect(hwnd,out var r)) return false;
        window = r.Rectangle;
        var screen = Forms.Screen.FromHandle(hwnd);
        var frame = DwmGetRect(hwnd,9,out var f,16) == 0 &&
            f.Rectangle.Width > 0 && f.Rectangle.Height > 0 ? f.Rectangle : window;
        var available = Rectangle.Intersect(frame,screen.Bounds);
        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = 96;
        int size = Math.Clamp((int)Math.Round(22*dpi/96.0),18,64);
        if (DwmGetRect(hwnd,5,out var cap,16) == 0)
        {
            var relative = cap.Rectangle;
            if (relative.Width >= 20 && relative.Height >= 12 &&
                relative.Height <= Math.Max(160,160*dpi/96) &&
                relative.Left >= 0 && relative.Top >= 0 &&
                relative.Right <= window.Width && relative.Bottom <= window.Height)
            {
                caption = relative; caption.Offset(window.Location);
                if (!MonitorMovePolicy.ButtonBounds(caption,available,size).IsEmpty) return true;
            }
        }
        // Standard-titlebar fallback. GetTitleBarInfo supplies a screen-space
        // titlebar and visibility states. Reserve conservative button space;
        // do not guess for windows with invisible/nonstandard captions.
        var info = new TitleBarInfo { Size = (uint)Marshal.SizeOf<TitleBarInfo>() };
        if (GetTitleBarInfo(hwnd,ref info) && (info.State0 & 0x18000u) == 0 &&
            (info.State5 & 0x18000u) == 0 && (ex & 0x00400000u) == 0)
        {
            var title = Rectangle.Intersect(info.Bounds.Rectangle,available);
            int count = 1 + ((style & 0x00030000u) != 0 ? 2 : 0) + ((ex & 0x400u) != 0 ? 1 : 0);
            int reserved = count * Math.Max(GetSystemMetricsForDpi(30,dpi),(int)Math.Ceiling(48*dpi/96.0));
            if (title.Height >= 12 && title.Width > reserved+size+8)
            {
                caption = new Rectangle(title.Right-reserved,title.Top,reserved,title.Height);
                if (!MonitorMovePolicy.ButtonBounds(caption,available,size).IsEmpty)
                { Record($"standard caption fallback: hwnd={hwnd:X}; device={screen.DeviceName}; title={title}"); return true; }
            }
        }
        Record($"caption unavailable: hwnd={hwnd:X}; device={screen.DeviceName}; max={IsZoomed(hwnd)}; window={window}; visibleFrame={frame}; title={info.Bounds.Rectangle}; titleState={info.State0:X}; dpi={dpi}");
        return false;
    }

    private static void CancelPress()
    {
        _pressedTarget = IntPtr.Zero;
        _pressedPid = 0;
        if (_button != null && GetCapture() == _button.Handle) ReleaseCapture();
    }

    private static void Press()
    {
        if (!_enabled || _move != null || _target == IntPtr.Zero || _button == null) return;
        if (GetForegroundWindow() != _target)
        { Record("mouse down rejected: target no longer foreground"); return; }
        _pressedTarget = _target;
        _pressedPid = _targetPid;
        SetCapture(_button.Handle);
        Record($"mouse down: hwnd={_pressedTarget:X}; pid={_pressedPid}");
    }

    private static void Release()
    {
        var hwnd = _pressedTarget;
        uint pid = _pressedPid;
        bool inside = GetCursorPos(out var cursor) && _shownBounds.Contains(cursor.X,cursor.Y);
        CancelPress();
        Record($"mouse up: hwnd={hwnd:X}; inside={inside}");
        if (!inside || hwnd == IntPtr.Zero) { QueueRefresh(); return; }
        // Leave the native mouse message before requesting foreign window changes.
        System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Input,
            new Action(() => Click(hwnd,pid)));
    }

    private static void Click(IntPtr hwnd,uint pid)
    {
        if (!_enabled || _move != null) return;
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(hwnd,out var currentPid);
        // Identity was validated on display and on mouse down. Do not repeat
        // caption geometry eligibility at click time: it may change while the
        // window is transitioning. Still require the original active live HWND.
        if (hwnd == IntPtr.Zero || hwnd != foreground || currentPid != pid ||
            !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd) || !GetWindowRect(hwnd,out var rect))
        { Record($"click rejected: hwnd={hwnd:X}; foreground={foreground:X}; pid={currentPid}; expected={pid}"); HideButton(); QueueRefresh(); return; }
        var original = rect.Rectangle;
        var screens = Forms.Screen.AllScreens.OrderByDescending(s => s.Primary)
            .ThenBy(s => s.Bounds.Top).ThenBy(s => s.Bounds.Left).ThenBy(s => s.DeviceName,StringComparer.Ordinal).ToArray();
        var source = Forms.Screen.FromHandle(hwnd);
        int index = Array.FindIndex(screens,s => string.Equals(s.DeviceName,source.DeviceName,StringComparison.OrdinalIgnoreCase));
        if (screens.Length < 2 || index < 0) { Record("click rejected: destination not available"); QueueRefresh(); return; }
        var destination = screens[(index+1)%screens.Length];
        bool maximized = IsZoomed(hwnd);
        Record($"click: hwnd={hwnd:X}; from={source.DeviceName}; to={destination.DeviceName}; max={maximized}; rect={original}");
        HideButton();
        // For a restored window request the move immediately and observe the
        // outcome. Maximised windows use restore/move/remaximise phases.
        int phase = maximized ? 0 : 1;
        if (maximized)
        {
            bool restored = ShowWindowAsync(hwnd,9);
            Record($"restore requested={restored}; error={(restored ? 0 : Marshal.GetLastWin32Error())}");
            if (!restored) { QueueRefresh(); return; }
        }
        else if (!MoveRect(hwnd,MonitorMovePolicy.Scale(original,source.WorkingArea,destination.WorkingArea)))
        { QueueRefresh(); return; }
        long started = Environment.TickCount64;
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(35) };
        _move = timer;
        timer.Tick += (_, _) =>
        {
            try
            {
                GetWindowThreadProcessId(hwnd,out uint livePid);
                if (!_enabled || livePid != pid || !IsWindow(hwnd) || IsIconic(hwnd) || GetForegroundWindow() != hwnd)
                { Record("move cancelled: target closed, minimised or lost foreground"); Finish(); return; }
                if (Environment.TickCount64-started > 1500)
                {
                    // If relocation failed, restore the original maximised state.
                    Record($"move timed out: phase={phase}; device={Forms.Screen.FromHandle(hwnd).DeviceName}; max={IsZoomed(hwnd)}");
                    if (maximized && !IsZoomed(hwnd)) ShowWindowAsync(hwnd,3);
                    Finish(); return;
                }
                if (phase == 0 && !IsZoomed(hwnd) && GetWindowRect(hwnd,out var restored))
                {
                    if (!MoveRect(hwnd,MonitorMovePolicy.Scale(restored.Rectangle,source.WorkingArea,destination.WorkingArea)))
                    { ShowWindowAsync(hwnd,3); Finish(); return; }
                    phase = 1;
                }
                else if (phase == 1 && string.Equals(Forms.Screen.FromHandle(hwnd).DeviceName,destination.DeviceName,StringComparison.OrdinalIgnoreCase))
                {
                    if (!maximized) { Record("move confirmed on destination"); Finish(); return; }
                    bool accepted = ShowWindowAsync(hwnd,3);
                    Record($"maximise requested={accepted}; error={(accepted ? 0 : Marshal.GetLastWin32Error())}");
                    phase = 2;
                }
                else if (phase == 2 && IsZoomed(hwnd)) { Record("maximised move confirmed"); Finish(); }
            }
            catch (Exception ex) { Record("move error: " + ex.GetType().Name); Finish(); }
        };
        timer.Start();
        void Finish()
        {
            timer.Stop();
            if (ReferenceEquals(_move,timer)) _move = null;
            QueueRefresh();
        }
    }

    private static bool MoveRect(IntPtr hwnd, Rectangle r)
    {
        bool accepted = SetWindowPos(hwnd,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,NoZOrder|NoActivate|Async);
        int error = accepted ? 0 : Marshal.GetLastWin32Error();
        Record($"move requested: hwnd={hwnd:X}; rect={r}; accepted={accepted}; error={error}");
        return accepted;
    }

    private sealed class CaptionButton : Forms.NativeWindow
    {
        internal Color Accent = Color.DodgerBlue;
        internal CaptionButton()
        {
            CreateHandle(new Forms.CreateParams
            {
                Caption = "BBL: Move to next monitor",
                Style = unchecked((int)0x80000000u),
                ExStyle = 0x08000088, // NOACTIVATE | TOOLWINDOW | TOPMOST
                Width = 24, Height = 24
            });
        }
        protected override void WndProc(ref Forms.Message m)
        {
            switch (m.Msg)
            {
                case 0x21: m.Result = new IntPtr(3); return; // MA_NOACTIVATE
                case 0x84: m.Result = new IntPtr(1); return; // HTCLIENT
                case 0x201: Press(); m.Result = IntPtr.Zero; return;
                case 0x202: Release(); m.Result = IntPtr.Zero; return;
                case 0x215: // WM_CAPTURECHANGED
                    if (_pressedTarget != IntPtr.Zero && m.LParam != Handle)
                    { _pressedTarget = IntPtr.Zero; _pressedPid = 0; QueueRefresh(); }
                    m.Result = IntPtr.Zero; return;
                case 0x14: m.Result = new IntPtr(1); return;
                case 0xF: // WM_PAINT
                    IntPtr dc = BeginPaint(Handle,out var paint);
                    try
                    {
                        if (dc != IntPtr.Zero && GetClientRect(Handle,out var r))
                        {
                            using var g = Graphics.FromHdc(dc);
                            g.Clear(Accent);
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            float w = r.Right, h = r.Bottom;
                            var ink = (0.299*Accent.R+0.587*Accent.G+0.114*Accent.B)>155 ? Color.Black : Color.White;
                            using var pen = new Pen(ink,Math.Max(1.25f,w/15f));
                            g.DrawRectangle(pen,w*.17f,h*.23f,w*.49f,h*.54f);
                            g.DrawLine(pen,w*.42f,h*.5f,w*.84f,h*.5f);
                            g.DrawLine(pen,w*.69f,h*.34f,w*.84f,h*.5f);
                            g.DrawLine(pen,w*.69f,h*.66f,w*.84f,h*.5f);
                        }
                    }
                    finally { EndPaint(Handle,ref paint); }
                    m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect
    {
        public int Left,Top,Right,Bottom;
        public readonly Rectangle Rectangle => System.Drawing.Rectangle.FromLTRB(Left,Top,Right,Bottom);
    }
    [StructLayout(LayoutKind.Sequential)] private struct TitleBarInfo
    {
        public uint Size;
        public NativeRect Bounds;
        public uint State0,State1,State2,State3,State4,State5;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PaintStruct
    {
        public IntPtr Hdc;
        public int Erase;
        public NativeRect Paint;
        public int Restore,IncUpdate;
        public int R0,R1,R2,R3,R4,R5,R6,R7;
    }
    private delegate void WinEventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEventProc proc,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd,uint cmd);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out NativeRect r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd,out NativeRect r);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetTitleBarInfo(IntPtr hwnd,ref TitleBarInfo info);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index,uint dpi);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd,int cmd);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hwnd,IntPtr rect,bool erase);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd,out PaintStruct paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd,ref PaintStruct paint);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetInt(IntPtr hwnd,uint attribute,out int value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int DwmGetRect(IntPtr hwnd,uint attribute,out NativeRect value,int size);
}

internal static class MonitorMovePolicy
{
    internal static Rectangle ButtonBounds(Rectangle caption, Rectangle visible, int preferredSize)
    {
        var row = Rectangle.Intersect(caption,visible);
        if (row.Width < 12 || row.Height < 12) return Rectangle.Empty;
        int size = Math.Min(preferredSize,row.Height);
        int gap = Math.Max(2,size/8);
        var bounds = new Rectangle(caption.Left-size-gap,row.Top+(row.Height-size)/2,size,size);
        return visible.Contains(bounds) && !caption.IntersectsWith(bounds) ? bounds : Rectangle.Empty;
    }

    internal static Rectangle Scale(Rectangle window,Rectangle source,Rectangle destination)
    {
        if (source.Width<=0 || source.Height<=0 || destination.Width<=0 || destination.Height<=0)
            return window;
        double sx=(double)destination.Width/source.Width, sy=(double)destination.Height/source.Height;
        int width=Math.Clamp((int)Math.Round(window.Width*sx),1,destination.Width);
        int height=Math.Clamp((int)Math.Round(window.Height*sy),1,destination.Height);
        int x=Math.Clamp(destination.Left+(int)Math.Round((window.Left-source.Left)*sx),destination.Left,destination.Right-width);
        int y=Math.Clamp(destination.Top+(int)Math.Round((window.Top-source.Top)*sy),destination.Top,destination.Bottom-height);
        return new Rectangle(x,y,width,height);
    }
}
