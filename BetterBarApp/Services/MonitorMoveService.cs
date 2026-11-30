using System.Drawing;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace BetterBarApp.Services;

/// <summary>Nonactivating native caption companions for exposed standard titlebars.
/// Standard captions remain event-driven. Only live Chromium PiP targets
/// use a small independent hover timer. No injection or foreign subclassing.</summary>
public static class MonitorMoveService
{
    private const uint ForegroundEvent = 3, DestroyEvent = 0x8001, HideEvent = 0x8003, LocationEvent = 0x800B;
    private const uint NoActivate = 0x10, NoZOrder = 4, Async = 0x4000, Show = 0x40;
    private static readonly WinEventProc EventProc = OnEvent;
    private static IntPtr _foregroundHook, _objectHook, _minimizeHook;
    private static readonly Dictionary<IntPtr, CaptionButton> Buttons = new();
    private static readonly Dictionary<IntPtr, CaptionButton> PipButtons = new();
    private static readonly Dictionary<IntPtr, PipTarget> PipTargets = new();
    private sealed class PipTarget(uint pid)
    {
        internal readonly uint Pid=pid;
        internal readonly PipHoverState Hover=new();
    }
    private static DispatcherTimer? _pipHoverTimer;
    private static bool TryGetButton(IntPtr hwnd,out CaptionButton? button)
        => Buttons.TryGetValue(hwnd,out button) || PipButtons.TryGetValue(hwnd,out button);
    private static HashSet<IntPtr> CompanionHandles()
        => Buttons.Values.Concat(PipButtons.Values).Select(b=>b.Handle).ToHashSet();
    private static readonly Dictionary<IntPtr, CaptionSnapshot> Captions = new();
    private sealed record CaptionSnapshot(uint Pid, uint Style, uint ExStyle, uint Dpi, bool Maximized, Size FrameSize, Rectangle Relative);
    private static readonly Queue<string> Log = new();
    private static string? _lastDiagnostic;
    public static string Diagnostics => "Monitor move button: " + (_enabled ? "enabled" : "disabled") +
        "; companions=" + Buttons.Count + "; PiP targets="+PipTargets.Count+
        "; PiP companions="+PipButtons.Count+"\r\n" + string.Join("\r\n",Log);
    private static DispatcherTimer? _refresh, _move;
    private static bool _enabled;
    private static CaptionButton? _pressed;
    private static IntPtr _pressedTarget;
    private static uint _pressedPid;

    public static void Enable()
    {
        if (_enabled) return;
        try
        {
            _foregroundHook = SetWinEventHook(ForegroundEvent,ForegroundEvent,IntPtr.Zero,EventProc,0,0,0);
            _objectHook = SetWinEventHook(DestroyEvent,LocationEvent,IntPtr.Zero,EventProc,0,0,0x2);
            _minimizeHook = SetWinEventHook(0x16,0x17,IntPtr.Zero,EventProc,0,0,0x2);
            if (_foregroundHook == IntPtr.Zero || _objectHook == IntPtr.Zero)
            { Disable(); return; }
            _enabled = true;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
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
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        if (_objectHook != IntPtr.Zero) UnhookWinEvent(_objectHook);
        if (_minimizeHook != IntPtr.Zero) UnhookWinEvent(_minimizeHook);
        _foregroundHook = _objectHook = _minimizeHook = IntPtr.Zero;
        HideButtons();
        Captions.Clear();
        ClearPipTargets();
    }

    private static void DisplayChanged(object? sender, EventArgs e)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
            dispatcher.BeginInvoke(new Action(() => { HideButtons(); Captions.Clear(); ClearPipTargets(); QueueRefresh(); }));
    }

    internal static System.Windows.Media.Color ParseAppearanceColour(string value, string fallback)
    {
        try
        {
            if (System.Windows.Media.ColorConverter.ConvertFromString(value) is System.Windows.Media.Color color) return color;
        }
        catch { }
        return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(fallback)!;
    }

    private static void ApplyAppearance(CaptionButton button)
    {
        var icon = ParseAppearanceColour(AppPrefs.MonitorMoveIconColour,AppPrefs.DefaultMonitorMoveIconColour);
        var background = ParseAppearanceColour(AppPrefs.MonitorMoveBackground,AppPrefs.DefaultMonitorMoveBackground);
        button.Ink = Color.FromArgb(255,icon.R,icon.G,icon.B);
        button.Background = Color.FromArgb(background.A,background.R,background.G,background.B);
        button.InvalidateSurface();
    }

    public static void RefreshAppearance()
    {
        foreach (var button in Buttons.Values.Concat(PipButtons.Values)) ApplyAppearance(button);
        QueueRefresh();
    }

    private static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (!_enabled || hwnd == IntPtr.Zero || (evt != ForegroundEvent && (obj != 0 || child != 0))) return;
        try
        {
            if (evt == ForegroundEvent)
            {
                QueueRefresh();
                return;
            }
            if (evt is DestroyEvent or HideEvent or 0x16)
            {
                RemoveButton(hwnd);
                Captions.Remove(hwnd);
                if(PipTargets.Remove(hwnd)) UpdatePipTimer();
                QueueRefresh();
            }
            else if ((evt is 0x8002 or 0x8004 or LocationEvent or 0x17) &&
                GetAncestor(hwnd,2) == hwnd)
                QueueRefresh();
        }
        catch (Exception ex) { Record("event failed: " + ex.GetType().Name); }
    }

    private static void QueueRefresh()
    {
        if (!_enabled || _move != null || _pressed != null || _refresh != null) return;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(35) };
        _refresh = timer;
        int attempt = 0;
        timer.Tick += (_, _) =>
        {
            if (!_enabled || _move != null || _pressed != null) { timer.Stop(); _refresh = null; return; }
            RefreshButtons();
            if (++attempt >= 3) { timer.Stop(); _refresh = null; }
            else timer.Interval = TimeSpan.FromMilliseconds(attempt == 1 ? 90 : 180);
        };
        timer.Start();
    }

    private static void RemoveFrom(Dictionary<IntPtr,CaptionButton> collection,IntPtr hwnd)
    {
        if (!collection.Remove(hwnd,out var button)) return;
        if (ReferenceEquals(_pressed,button)) CancelPress();
        button.DestroyHandle();
    }

    private static void RemoveButton(IntPtr hwnd)
    {
        RemoveFrom(Buttons,hwnd);
        RemoveFrom(PipButtons,hwnd);
    }

    private static void HideButtons()
    {
        CancelPress();
        foreach (var hwnd in Buttons.Keys.ToArray()) RemoveFrom(Buttons,hwnd);
        foreach (var hwnd in PipButtons.Keys.ToArray()) RemoveFrom(PipButtons,hwnd);
    }

    private static bool VisibleFrame(IntPtr hwnd,out Rectangle frame)
    {
        frame = Rectangle.Empty;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) ||
            (DwmGetInt(hwnd,14,out int cloak,4)==0 && cloak!=0)) return false;
        if (!GetWindowRect(hwnd,out var rect)) return false;
        frame = DwmGetRect(hwnd,9,out var visible,16)==0 &&
            visible.Rectangle.Width>0 && visible.Rectangle.Height>0 ? visible.Rectangle : rect.Rectangle;
        return frame.Width>0 && frame.Height>0;
    }

    private static void RefreshButtons()
    {
        // Discovery and hover errors cannot abort the standard caption pass.
        try { DiscoverPipTargets(); }
        catch(Exception ex) { Record("PiP discovery failed: "+ex.GetType().Name); ClearPipTargets(); }
        try
        {
            if (Forms.Screen.AllScreens.Length < 2) { HideButtons(); ClearPipTargets(); return; }
            // Walk the actual Z order explicitly rather than assuming enumeration
            // order. Windows composes covered surfaces; bounding rectangles are
            // NOT opacity masks (transparent shell overlays can cover a display).
            var windows = new List<IntPtr>();
            var visited = new HashSet<IntPtr>();
            for (var hwnd=GetTopWindow(IntPtr.Zero); hwnd!=IntPtr.Zero && visited.Add(hwnd); hwnd=GetWindow(hwnd,2))
                windows.Add(hwnd);
            var own = CompanionHandles();
            var seen = new HashSet<IntPtr>();
            var liveWindows = new HashSet<IntPtr>();
            IntPtr previousNormal = IntPtr.Zero, previousTopmost = IntPtr.Zero;
            foreach (var hwnd in windows)
            {
                if (own.Contains(hwnd)) continue;
                bool topmost = (unchecked((uint)GetWindowLong(hwnd,-20)) & 8u)!=0;
                var predecessor = topmost ? previousTopmost : previousNormal;
                if (topmost) previousTopmost = hwnd;
                else previousNormal = hwnd;
                if (!VisibleFrame(hwnd,out var frame)) continue;
                liveWindows.Add(hwnd);
                if (PipTargets.ContainsKey(hwnd)) continue;
                if (TryTarget(hwnd,out var pid,out _,out var caption))
                {
                    var screen = Forms.Screen.FromHandle(hwnd);
                    uint dpi = GetDpiForWindow(hwnd);
                    int size = Math.Clamp((int)Math.Round(22*(dpi==0?96:dpi)/96.0),18,64);
                    var bounds = MonitorMovePolicy.ButtonBounds(caption,Rectangle.Intersect(frame,screen.Bounds),size);
                    if (!bounds.IsEmpty)
                    {
                        if (Buttons.TryGetValue(hwnd,out var button) && button.TargetPid!=pid)
                        { RemoveFrom(Buttons,hwnd); button=null; }
                        if (button == null)
                        {
                            button = new CaptionButton { Target=hwnd, TargetPid=pid };
                            ApplyAppearance(button);
                            Buttons[hwnd]=button;
                        }
                        if (button.Render(bounds))
                        {
                            // Stay immediately above the target in its own Z band,
                            // not globally topmost. A later window can cover it normally.
                            IntPtr insert = predecessor != IntPtr.Zero ? predecessor : new IntPtr(topmost?-1:0);
                            if (button.Bounds!=bounds || button.Predecessor!=insert ||
                                ((unchecked((uint)GetWindowLong(button.Handle,-20))&8u)!=0)!=topmost || !IsWindowVisible(button.Handle) ||
                                PreviousRealWindow(button.Handle,own)!=predecessor)
                            {
                                // Read actual Z band rather than trusting the previous request.
                                bool actualTopmost=(unchecked((uint)GetWindowLong(button.Handle,-20))&8u)!=0;
                                if (!topmost && actualTopmost)
                                    SetWindowPos(button.Handle,new IntPtr(-2),0,0,0,0,NoActivate|3);
                                if (!SetWindowPos(button.Handle,insert,bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|Show))
                                { Record($"stacking failed: hwnd={hwnd:X}; insert={insert:X}; error={Marshal.GetLastWin32Error()}"); RemoveFrom(Buttons,hwnd); continue; }
                                button.Bounds=bounds; button.Predecessor=insert; button.Topmost=topmost;
                                Record($"shown: hwnd={hwnd:X}; device={screen.DeviceName}; bounds={bounds}; max={IsZoomed(hwnd)}");
                            }
                            own.Add(button.Handle);
                            seen.Add(hwnd);
                        }
                    }
                }
            }
            foreach (var hwnd in Buttons.Keys.Where(h=>!seen.Contains(h)).ToArray()) RemoveFrom(Buttons,hwnd);
            foreach (var hwnd in Captions.Keys.Where(h=>!liveWindows.Contains(h)).ToArray()) Captions.Remove(hwnd);
        }
        catch (Exception ex)
        {
            Record("refresh failed: "+ex.GetType().Name);
            foreach(var hwnd in Buttons.Keys.ToArray()) RemoveFrom(Buttons,hwnd);
        }
        PollPipHover();
    }

    // A PiP window has the explicit native video caption and belongs to
    // a known Chromium executable. Do not classify the ordinary browser
    // window by class, aspect ratio or topmost state alone.
    private static bool TryPipTarget(IntPtr hwnd,out uint pid)
    {
        pid=0;
        if(GetAncestor(hwnd,2)!=hwnd || !VisibleFrame(hwnd,out _)) return false;
        var title=new StringBuilder(256);
        if(GetWindowText(hwnd,title,title.Capacity)==0 ||
            !MediaIntegrations.IsFloatingVideoTitle(title.ToString())) return false;
        GetWindowThreadProcessId(hwnd,out pid);
        if(pid==0||pid==(uint)Environment.ProcessId) return false;
        try
        {
            using var process=Process.GetProcessById((int)pid);
            return MonitorMovePolicy.IsChromiumPipProcess(process.ProcessName);
        }
        catch { return false; }
    }

    private static void DiscoverPipTargets()
    {
        if(!_enabled || Forms.Screen.AllScreens.Length<2) { ClearPipTargets(); return; }
        var seen=new HashSet<IntPtr>();
        var visited=new HashSet<IntPtr>();
        for(var hwnd=GetTopWindow(IntPtr.Zero);hwnd!=IntPtr.Zero&&visited.Add(hwnd);hwnd=GetWindow(hwnd,2))
        {
            if(!TryPipTarget(hwnd,out uint pid)) continue;
            seen.Add(hwnd);
            if(!PipTargets.TryGetValue(hwnd,out var target)||target.Pid!=pid)
            {
                RemoveFrom(PipButtons,hwnd);
                PipTargets[hwnd]=new PipTarget(pid);
                Record($"PiP detected: hwnd={hwnd:X}; pid={pid}");
            }
        }
        foreach(var hwnd in PipTargets.Keys.Where(h=>!seen.Contains(h)).ToArray())
        {
            PipTargets.Remove(hwnd);
            RemoveFrom(PipButtons,hwnd);
        }
        UpdatePipTimer();
    }

    private static void ClearPipTargets()
    {
        PipTargets.Clear();
        foreach(var hwnd in PipButtons.Keys.ToArray()) RemoveFrom(PipButtons,hwnd);
        UpdatePipTimer();
    }

    private static void UpdatePipTimer()
    {
        if(!_enabled||PipTargets.Count==0)
        {
            _pipHoverTimer?.Stop(); _pipHoverTimer=null; return;
        }
        if(_pipHoverTimer!=null) return;
        _pipHoverTimer=new DispatcherTimer(DispatcherPriority.Background)
            { Interval=TimeSpan.FromMilliseconds(50) };
        _pipHoverTimer.Tick+=(_,_)=>PollPipHover();
        _pipHoverTimer.Start();
    }

    private static void PollPipHover()
    {
        if(!_enabled||_move!=null||_pressed!=null||!GetCursorPos(out var cursor)) return;
        long now=Environment.TickCount64;
        foreach(var (hwnd,target) in PipTargets.ToArray())
        {
            try
            {
                GetWindowThreadProcessId(hwnd,out uint pid);
                if(pid!=target.Pid||!VisibleFrame(hwnd,out var frame))
                {
                    PipTargets.Remove(hwnd); RemoveFrom(PipButtons,hwnd); continue;
                }
                // WindowFromPoint can hit a composition/theming overlay
                // instead of the video. Use the actual video bounds. Z-order
                // still allows any covering real window to obscure the button.
                target.Hover.Update(frame.Contains(cursor),cursor,now);
                if(!target.Hover.Visible)
                {
                    if(PipButtons.TryGetValue(hwnd,out var hidden)&&IsWindowVisible(hidden.Handle))
                        ShowWindow(hidden.Handle,0);
                    continue;
                }
                RenderPipButton(hwnd,target.Pid,frame);
            }
            catch(Exception ex)
            {
                Record("PiP companion failed: "+ex.GetType().Name);
                RemoveFrom(PipButtons,hwnd);
            }
        }
        UpdatePipTimer();
    }

    private static void RenderPipButton(IntPtr hwnd,uint pid,Rectangle frame)
    {
        var screen=Forms.Screen.FromHandle(hwnd);
        var bounds=MonitorMovePolicy.PipButtonBounds(frame,Rectangle.Intersect(frame,screen.Bounds),GetDpiForWindow(hwnd));
        if(bounds.IsEmpty) { RemoveFrom(PipButtons,hwnd); return; }
        if(!PipButtons.TryGetValue(hwnd,out var button))
        {
            button=new CaptionButton { Target=hwnd,TargetPid=pid,IsPip=true };
            ApplyAppearance(button);
            PipButtons[hwnd]=button;
        }
        if(!button.Render(bounds)) return;
        bool topmost=(unchecked((uint)GetWindowLong(hwnd,-20))&8u)!=0;
        bool actualTopmost=(unchecked((uint)GetWindowLong(button.Handle,-20))&8u)!=0;
        if(actualTopmost!=topmost)
        {
            // Explicitly set the companion's own band, never the browser's.
            if(!SetWindowPos(button.Handle,new IntPtr(topmost?-1:-2),0,0,0,0,NoActivate|3))
                return;
        }
        var own=CompanionHandles();
        var predecessor=PreviousRealWindow(hwnd,own);
        IntPtr insert=predecessor!=IntPtr.Zero?predecessor:new IntPtr(topmost?-1:0);
        if(button.Bounds==bounds&&button.Predecessor==insert&&IsWindowVisible(button.Handle)&&
            PreviousRealWindow(button.Handle,own)==predecessor) return;
        if(!SetWindowPos(button.Handle,insert,bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|Show))
        {
            Record("PiP stacking failed: "+Marshal.GetLastWin32Error());
            RemoveFrom(PipButtons,hwnd); return;
        }
        button.Bounds=bounds; button.Predecessor=insert; button.Topmost=topmost;
        Record($"PiP button shown: hwnd={hwnd:X}; bounds={bounds}");
    }

    private static IntPtr PreviousRealWindow(IntPtr hwnd,HashSet<IntPtr> companions)
    {
        bool topmost=(unchecked((uint)GetWindowLong(hwnd,-20))&8u)!=0;
        for (int i=0;i<256;i++)
        {
            hwnd=GetWindow(hwnd,3); // GW_HWNDPREV
            if (hwnd==IntPtr.Zero) return hwnd;
            if (companions.Contains(hwnd)) continue;
            return ((unchecked((uint)GetWindowLong(hwnd,-20))&8u)!=0)==topmost ? hwnd : IntPtr.Zero;
        }
        return IntPtr.Zero;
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
        { if (hwnd==GetForegroundWindow()) Record($"ineligible caption: hwnd={hwnd:X}; style={style:X8}; ex={ex:X8}"); return false; }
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
                if (!MonitorMovePolicy.ButtonBounds(caption,available,size).IsEmpty)
                { RememberCaption(hwnd,pid,style,ex,dpi,frame,caption); return true; }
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
                { RememberCaption(hwnd,pid,style,ex,dpi,frame,caption); if (hwnd==GetForegroundWindow()) Record($"standard caption fallback: hwnd={hwnd:X}; device={screen.DeviceName}; title={title}"); return true; }
            }
        }
        // DWM may temporarily stop reporting useful caption bounds when focus
        // changes. Reuse only an already observed caption for this exact live
        // window, same DPI, styles, frame size and maximised state.
        if (hwnd!=GetForegroundWindow() && Captions.TryGetValue(hwnd,out var cached) &&
            cached.Pid==pid && cached.Style==style && cached.ExStyle==ex && cached.Dpi==dpi &&
            cached.Maximized==IsZoomed(hwnd) && cached.FrameSize==frame.Size)
        {
            caption=cached.Relative; caption.Offset(frame.Location);
            if (!MonitorMovePolicy.ButtonBounds(caption,available,size).IsEmpty)
            { Record($"retained inactive caption: hwnd={hwnd:X}; device={screen.DeviceName}"); return true; }
        }
        if (hwnd==GetForegroundWindow() || Buttons.ContainsKey(hwnd)) Record($"caption unavailable: hwnd={hwnd:X}; device={screen.DeviceName}; max={IsZoomed(hwnd)}; window={window}; visibleFrame={frame}; title={info.Bounds.Rectangle}; titleState={info.State0:X}; dpi={dpi}");
        return false;
    }

    private static void RememberCaption(IntPtr hwnd,uint pid,uint style,uint ex,uint dpi,Rectangle frame,Rectangle caption)
    {
        caption.Offset(-frame.X,-frame.Y);
        Captions[hwnd]=new CaptionSnapshot(pid,style,ex,dpi,IsZoomed(hwnd),frame.Size,caption);
    }

    private static void CancelPress()
    {
        var pressed = _pressed;
        _pressed = null; _pressedTarget = IntPtr.Zero; _pressedPid = 0;
        if (pressed != null && GetCapture() == pressed.Handle) ReleaseCapture();
    }

    private static void Press(CaptionButton button)
    {
        if (!_enabled || _move != null || !TryGetButton(button.Target,out var live) ||
            !ReferenceEquals(live,button) || !IsWindowVisible(button.Handle)) return;
        CancelPress();
        _pressed = button;
        _pressedTarget = button.Target;
        _pressedPid = button.TargetPid;
        SetCapture(button.Handle);
        Record($"mouse down: hwnd={_pressedTarget:X}; pid={_pressedPid}");
    }

    private static void Release(CaptionButton button)
    {
        if (!ReferenceEquals(_pressed,button)) return;
        var hwnd = _pressedTarget;
        uint pid = _pressedPid;
        bool inside = GetCursorPos(out var cursor) && button.Bounds.Contains(cursor.X,cursor.Y) &&
            WindowFromPoint(cursor)==button.Handle;
        CancelPress();
        Record($"mouse up: hwnd={hwnd:X}; inside={inside}");
        if (!inside || hwnd==IntPtr.Zero) { QueueRefresh(); return; }
        System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Input,
            new Action(() => Click(hwnd,pid)));
    }

    private static void Click(IntPtr hwnd,uint pid)
    {
        if (!_enabled || _move != null) return;
        GetWindowThreadProcessId(hwnd,out var currentPid);
        // A click on an exposed inactive titlebar deliberately targets that
        // exact window, not whichever application happens to own focus.
        if (hwnd == IntPtr.Zero || currentPid != pid || !TryGetButton(hwnd,out var button) ||
            button==null || button.TargetPid!=pid || !IsWindow(hwnd) || !IsWindowVisible(hwnd) ||
            IsIconic(hwnd) || !GetWindowRect(hwnd,out var rect))
        { Record($"click rejected: hwnd={hwnd:X}; pid={currentPid}; expected={pid}"); QueueRefresh(); return; }
        var original = rect.Rectangle;
        var screens = Forms.Screen.AllScreens.OrderByDescending(s => s.Primary)
            .ThenBy(s => s.Bounds.Top).ThenBy(s => s.Bounds.Left).ThenBy(s => s.DeviceName,StringComparer.Ordinal).ToArray();
        var source = Forms.Screen.FromHandle(hwnd);
        int index = Array.FindIndex(screens,s => string.Equals(s.DeviceName,source.DeviceName,StringComparison.OrdinalIgnoreCase));
        if (screens.Length < 2 || index < 0) { Record("click rejected: destination not available"); QueueRefresh(); return; }
        var destination = screens[(index+1)%screens.Length];
        bool maximized = IsZoomed(hwnd);
        Record($"click: hwnd={hwnd:X}; from={source.DeviceName}; to={destination.DeviceName}; max={maximized}; rect={original}");
        RemoveButton(hwnd);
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
                if (!_enabled || livePid != pid || !IsWindow(hwnd) || IsIconic(hwnd))
                { Record("move cancelled: target closed or minimised"); Finish(); return; }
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
        internal IntPtr Target, Predecessor;
        internal uint TargetPid;
        internal Rectangle Bounds;
        internal bool Topmost, IsPip;
        internal Color Ink = Color.FromArgb(176,154,175);
        internal Color Background = Color.Transparent;
        private Size _surfaceSize;
        internal void InvalidateSurface() => _surfaceSize = Size.Empty;
        internal CaptionButton()
        {
            CreateHandle(new Forms.CreateParams
            {
                Caption = "BBL: Move to next monitor",
                Style = unchecked((int)0x80000000u),
                ExStyle = 0x08080080, // NOACTIVATE | LAYERED | TOOLWINDOW; Z band follows target
                Width = 24, Height = 24
            });
        }
        internal bool Render(Rectangle bounds)
        {
            // Only redraw on size or appearance changes; SetWindowPos handles moves.
            if (_surfaceSize == bounds.Size) return true;
            int w = bounds.Width, h = bounds.Height;
            if (w <= 0 || h <= 0) return false;
            using var bitmap = new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                // Alpha zero in layered windows is click-through. A one-alpha
                // black hit surface looks transparent while retaining the whole button.
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.Clear(Background.A == 0 ? Color.FromArgb(1,0,0,0) : Background);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                // Optical alignment: raise the glyph about 3 DIPs without
                // changing the already-working hit rectangle.
                if(!IsPip) g.TranslateTransform(0,-h*0.12f);
                using var pen = new Pen(Ink,Math.Max(1.25f,w/15f));
                g.DrawRectangle(pen,w*.17f,h*.23f,w*.49f,h*.54f);
                g.DrawLine(pen,w*.42f,h*.5f,w*.84f,h*.5f);
                g.DrawLine(pen,w*.69f,h*.34f,w*.84f,h*.5f);
                g.DrawLine(pen,w*.69f,h*.66f,w*.84f,h*.5f);
            }
            IntPtr screenDc = GetDC(IntPtr.Zero), memoryDc = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                if (screenDc == IntPtr.Zero) return false;
                memoryDc = CreateCompatibleDC(screenDc);
                if (memoryDc == IntPtr.Zero) return false;
                var header = new BitmapInfoHeader { Size=40, Width=w, Height=-h, Planes=1, BitCount=32 };
                dib = CreateDIBSection(memoryDc,ref header,0,out var pixels,IntPtr.Zero,0);
                if (dib == IntPtr.Zero || pixels == IntPtr.Zero) return false;
                old = SelectObject(memoryDc,dib);
                if (old == IntPtr.Zero || old == new IntPtr(-1)) return false;
                var data = bitmap.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    var row = new byte[w*4];
                    for (int y=0;y<h;y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                        // Ensure every pixel remains hit-testable, including AA edges.
                        for (int i=3;i<row.Length;i+=4) if (row[i]==0) { row[i-3]=row[i-2]=row[i-1]=0; row[i]=1; }
                        Marshal.Copy(row,0,IntPtr.Add(pixels,y*w*4),row.Length);
                    }
                }
                finally { bitmap.UnlockBits(data); }
                var position = bounds.Location;
                var size = bounds.Size;
                var origin = Point.Empty;
                var blend = new BlendFunction { SourceConstantAlpha=255, AlphaFormat=1 };
                bool ok = UpdateLayeredWindow(Handle,screenDc,ref position,ref size,memoryDc,ref origin,0,ref blend,2);
                if (ok) _surfaceSize = size;
                else Record("UpdateLayeredWindow failed: "+Marshal.GetLastWin32Error());
                return ok;
            }
            finally
            {
                if (old != IntPtr.Zero && old != new IntPtr(-1)) SelectObject(memoryDc,old);
                if (dib != IntPtr.Zero) DeleteObject(dib);
                if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero,screenDc);
            }
        }

        protected override void WndProc(ref Forms.Message m)
        {
            switch (m.Msg)
            {
                case 0x21: m.Result = new IntPtr(3); return; // MA_NOACTIVATE
                case 0x84: m.Result = new IntPtr(1); return; // HTCLIENT
                case 0x201: Press(this); m.Result = IntPtr.Zero; return;
                case 0x202: Release(this); m.Result = IntPtr.Zero; return;
                case 0x215: // WM_CAPTURECHANGED
                    if (ReferenceEquals(_pressed,this) && m.LParam != Handle)
                    { _pressed = null; _pressedTarget = IntPtr.Zero; _pressedPid = 0; QueueRefresh(); }
                    m.Result = IntPtr.Zero; return;
                case 0x14: m.Result = new IntPtr(1); return;
                case 0xF: // WM_PAINT — pixels supplied by UpdateLayeredWindow
                    BeginPaint(Handle,out var paint);
                    EndPaint(Handle,ref paint);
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
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width,Height;
        public ushort Planes,BitCount;
        public uint Compression,SizeImage;
        public int XPelsPerMeter,YPelsPerMeter;
        public uint ClrUsed,ClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BlendFunction
    {
        public byte BlendOp,BlendFlags,SourceConstantAlpha,AlphaFormat;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfoHeader info,uint usage,out IntPtr pixels,IntPtr section,uint offset);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dest,ref Point position,ref Size size,IntPtr source,ref Point origin,uint key,ref BlendFunction blend,uint flags);
    [DllImport("user32.dll",EntryPoint="GetWindowTextW",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd,StringBuilder title,int max);
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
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

// Pure hover policy, independent of desktop hooks and native windows.
internal sealed class PipHoverState
{
    private bool _over;
    private Point _lastPoint;
    private long _lastActivity;
    internal bool Visible { get; private set; }
    internal bool Update(bool over,Point cursor,long now)
    {
        bool previous=Visible;
        if(!over) { _over=false; Visible=false; }
        else
        {
            if(!_over || cursor!=_lastPoint) _lastActivity=now;
            _over=true;
            Visible=now-_lastActivity<4000;
        }
        _lastPoint=cursor;
        return previous!=Visible;
    }
}

internal static class MonitorMovePolicy
{
    internal static bool IsChromiumPipProcess(string processName)
        => processName.ToLowerInvariant() is "chrome" or "xenon" or "msedge" or "brave" or "vivaldi" or "opera" or "chromium";

    internal static Rectangle PipButtonBounds(Rectangle frame,Rectangle visible,uint dpi)
    {
        // Chromium draws three controls in the upper-right video overlay.
        // Reserve their row rather than using the native DWM caption metrics.
        int Dip(int value)=>(int)Math.Round(value*(dpi==0?96:dpi)/96.0);
        int size=Math.Clamp(Dip(22),18,64);
        var bounds=new Rectangle(frame.Right-Dip(104)-size,frame.Top+Dip(9),size,size);
        // On unusually narrow windows, leave the origin/title region alone.
        return bounds.Left>=frame.Left+Dip(72) && visible.Contains(bounds)?bounds:Rectangle.Empty;
    }

    internal static Rectangle ButtonBounds(Rectangle caption, Rectangle visible, int preferredSize)
    {
        var row = Rectangle.Intersect(caption,visible);
        if (row.Width < 12 || row.Height < 12) return Rectangle.Empty;
        int size = Math.Max(1,Math.Min(preferredSize,row.Height)-2); // two physical pixels smaller on each axis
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
