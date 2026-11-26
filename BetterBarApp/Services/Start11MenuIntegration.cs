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
    private const uint EventForeground = 3, EventShow = 0x8002, EventHide = 0x8003, GaRoot = 2;
    private const uint SwpNoSize = 1, SwpNoZOrder = 4, SwpNoActivate = 0x10, SwpAsync = 0x4000;
    private const uint RdwInvalidate = 1, RdwAllChildren = 0x80;
    private static readonly WinEventProc Callback = WindowEvent;
    private static readonly List<WeakReference<StartButtonControl>> Buttons = new();
    private static readonly Dictionary<string, Anchor> LastClickedAnchors = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> Log = new();
    private static IntPtr _hook, _visibilityHook;
    private static bool _enabled;
    private static DispatcherTimer? _captureTimer, _moveTimer, _verifyTimer;
    private static WindowInfo? _candidate;
    private static WeakReference<StartButtonControl>? _clicked;
    private static long _clickAt;
    private static string _status = "Not calibrated. Capture the actual Start11 menu first.";
    private static string? _lastAppDevice;
    private static DispatcherTimer? _keyboardProbe;
    private static long _keyboardIntentUntil, _shortcutUntil;
    private static bool _keyboardObserverAvailable;
    private static Opening? _opening;
    private static (IntPtr Menu, IntPtr InitialForeground)? _deferredWinShow;
    private static DispatcherTimer? _shortcutTrace;
    private static long _traceUntil;
    private static IntPtr _lastTraceForeground;
    private static bool _runTracking;
    private static IntPtr _runDialog;
    private static uint _runPid;
    private static long _runDeadline;
    private sealed class Opening(IntPtr hwnd, IntPtr initialForeground, bool showEvent, string? preferredDevice, StartButtonControl? clicked)
    {
        public IntPtr Hwnd { get; } = hwnd;
        public IntPtr InitialForeground { get; } = initialForeground;
        public bool ShowEvent { get; set; } = showEvent;
        public bool WasForeground { get; set; } = initialForeground == hwnd;
        public string? PreferredDevice { get; } = preferredDevice;
        public StartButtonControl? Clicked { get; } = clicked;
        public Anchor? Target { get; set; }
    }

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
        CancelRunRecovery();
        _clicked = new(button);
        if (GetAnchor(button) is { } anchor) LastClickedAnchors[anchor.Device] = anchor;
        _clickAt = Environment.TickCount64;
        _shortcutUntil = 0;
        _keyboardIntentUntil = 0;
    }

    public static void Enable()
    {
        _enabled = true;
        if (Calibrated)
        {
            Start11CompatibilityOverlay.Disable();
            if (_hook == IntPtr.Zero)
            {
                RememberAppMonitor(Root(GetForegroundWindow()));
                _hook = SetWinEventHook(EventForeground, EventForeground, IntPtr.Zero, Callback, 0, 0, 0);
            }
            if (_visibilityHook == IntPtr.Zero)
                _visibilityHook = SetWinEventHook(EventShow, EventHide, IntPtr.Zero, Callback, 0, 0, 0);
            _keyboardObserverAvailable = Start11KeyboardObserver.Start(OnKeyboardIntent);
            if (_hook == IntPtr.Zero)
            {
                _status = "Foreground hook unavailable; pixel fallback active.";
                Start11CompatibilityOverlay.Enable();
            }
            else _status = $"Calibrated: {AppPrefs.Start11MenuClass}. Open Start11 to test.";
            AddLog($"hooks: foreground={_hook != IntPtr.Zero}; show/hide={_visibilityHook != IntPtr.Zero}; passiveKeyboard={_keyboardObserverAvailable}");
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
        Start11KeyboardObserver.Stop();
        _keyboardObserverAvailable = false;
        _keyboardProbe?.Stop(); _keyboardProbe = null;
        _keyboardIntentUntil = _shortcutUntil = 0;
        _deferredWinShow = null;
        _shortcutTrace?.Stop(); _shortcutTrace = null;
        _traceUntil = 0; _lastTraceForeground = IntPtr.Zero;
        CancelRunRecovery();
        _captureTimer?.Stop(); _captureTimer = null;
        _moveTimer?.Stop(); _moveTimer = null;
        _verifyTimer?.Stop(); _verifyTimer = null;
        _candidate = null; _clicked = null; _opening = null; _lastAppDevice = null;
        LastClickedAnchors.Clear();
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        if (_visibilityHook != IntPtr.Zero) { UnhookWinEvent(_visibilityHook); _visibilityHook = IntPtr.Zero; }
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

    private static bool IsMenuClass(IntPtr hwnd) => hwnd != IntPtr.Zero &&
        string.Equals(ClassOf(hwnd), AppPrefs.Start11MenuClass, StringComparison.Ordinal);

    private static void RememberAppMonitor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || IsMenuClass(hwnd)) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        // Desktop and taskbar activation have no useful app anchor; use the pointer instead.
        if (pid == (uint)Environment.ProcessId || ClassOf(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            _lastAppDevice = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName;
        else if (pid != 0)
            _lastAppDevice = System.Windows.Forms.Screen.FromHandle(hwnd).DeviceName;
    }

    private static bool RecentClick => _clicked != null && Environment.TickCount64 - _clickAt <= 1500;
    private static bool ShortcutBlocked => Start11KeyboardObserver.CorrectionBlocked || Environment.TickCount64 < _shortcutUntil;
    private static bool KeyboardIntent => Environment.TickCount64 < _keyboardIntentUntil;

    private static void OnKeyboardIntent(Start11KeyIntent intent)
    {
        if (!_enabled || !Calibrated) return;
        if (intent is Start11KeyIntent.Shortcut or Start11KeyIntent.RunChord or Start11KeyIntent.RunReleased)
        {
            if (intent == Start11KeyIntent.RunChord)
            {
                CancelRunRecovery();
                _runTracking = true;
                _runDeadline = long.MaxValue; // until the physical Win key is released
                ObserveRunFocus(Root(GetForegroundWindow()));
            }
            else if (intent == Start11KeyIntent.RunReleased && _runTracking)
            {
                _runDeadline = Environment.TickCount64 + 650;
                ObserveRunFocus(Root(GetForegroundWindow()));
            }
            else CancelRunRecovery();
            _shortcutUntil = Environment.TickCount64 + 1200;
            _deferredWinShow = null;
            _keyboardIntentUntil = 0;
            _clicked = null;
            _keyboardProbe?.Stop(); _keyboardProbe = null;
            CancelOpening();
            AddLog($"{intent}: cancelled Start11 correction");
            BeginShortcutTrace();
            return;
        }
        CancelRunRecovery();
        if (Start11KeyboardObserver.CorrectionBlocked) return;
        _shortcutUntil = 0;
        _keyboardIntentUntil = Environment.TickCount64 + 650;
        var deferred = _deferredWinShow;
        _deferredWinShow = null;
        if (intent == Start11KeyIntent.WinTap && deferred is { } pending && IsWindowVisible(pending.Menu))
        {
            var foreground = Root(GetForegroundWindow());
            if (foreground == pending.Menu || foreground == pending.InitialForeground)
                WindowEvent(IntPtr.Zero, EventShow, pending.Menu, 0, 0, 0, 0);
        }
        AddLog("physical Start intent: " + intent);
        // Probe only for a real Start gesture. No synthetic input, foreground changes,
        // continuous polling, or search through arbitrary Explorer windows.
        _keyboardProbe?.Stop();
        int attempts = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _keyboardProbe = timer;
        timer.Tick += (_, _) =>
        {
            if (!_enabled || ShortcutBlocked || !KeyboardIntent || ++attempts > 6)
            {
                timer.Stop(); _keyboardProbe = null; return;
            }
            if (_opening != null)
            {
                timer.Stop(); _keyboardProbe = null; return;
            }
            var hwnd = Root(GetForegroundWindow());
            if (!IsMenuClass(hwnd)) return;
            if (Inspect(hwnd) is not { } i || !Matches(i)) return;
            AddLog("keyboard probe: matched foreground menu");
            WindowEvent(IntPtr.Zero, EventForeground, hwnd, 0, 0, 0, 0);
        };
        timer.Start();
    }

    private static void WindowEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        // WinEvent out-of-context callbacks run on the installing dispatcher thread.
        // Only top-level window show/hide notifications, never child accessibility events.
        if (!_enabled || !Calibrated || obj != 0 || child != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            if (evt == EventForeground)
            {
                if (Environment.TickCount64 < _traceUntil) TraceShortcutFocus("foreground event", Root(hwnd));
                ObserveRunFocus(Root(hwnd));
            }
            if (evt == EventHide)
            {
                if (_runDialog == hwnd) CancelRunRecovery();
                if (_deferredWinShow?.Menu == hwnd) _deferredWinShow = null;
                if (_opening?.Hwnd == hwnd)
                {
                    CancelOpening();
                    AddLog("menu hide; opening reset");
                }
                return;
            }
            if (evt == EventShow && Root(hwnd) != hwnd) return;
            hwnd = Root(hwnd);
            if (evt == EventForeground && !IsMenuClass(hwnd))
            {
                if (_opening is { } old && (old.WasForeground || old.InitialForeground != hwnd))
                    CancelOpening();
                RememberAppMonitor(hwnd);
                return;
            }
            if (!IsMenuClass(hwnd)) return;
            if (Start11KeyboardObserver.WinHeld)
            {
                // Windows/Start11 may expose an intermediate menu before the
                // second chord key arrives. Wait for a proven solo Win release.
                if (!Start11KeyboardObserver.ShortcutHeld && _deferredWinShow == null)
                    _deferredWinShow = (hwnd, Root(GetForegroundWindow()));
                AddLog("menu event deferred while physical Win is down");
                return;
            }
            if (ShortcutBlocked)
            { AddLog("menu event ignored during Win shortcut"); return; }
            // A non-foreground show can be an intermediate shell popup, not an actual
            // Start request. Only process it if a button click or physical Start gesture
            // establishes intent. Without the observer, require foreground activation.
            if (evt == EventShow && Root(GetForegroundWindow()) != hwnd && !RecentClick && !KeyboardIntent &&
                _opening?.Hwnd != hwnd)
            { AddLog("unrequested show ignored"); return; }
            var foreground = Root(GetForegroundWindow());
            if (_opening is { } current && current.Hwnd == hwnd)
            {
                if (evt == EventShow) current.ShowEvent = true;
                if (evt == EventForeground || foreground == hwnd) current.WasForeground = true;
                return;
            }
            CancelOpening();
            StartButtonControl? clicked = null;
            if (Environment.TickCount64 - _clickAt <= 1500)
                _clicked?.TryGetTarget(out clicked);
            _clicked = null;
            if (foreground != hwnd) RememberAppMonitor(foreground);
            var preferred = _lastAppDevice ?? System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName;
            var opening = new Opening(hwnd, foreground, evt == EventShow, preferred, clicked);
            if (evt == EventForeground) opening.WasForeground = true;
            _opening = opening;
            AddLog($"opening: event={(evt == EventShow ? "show" : "foreground")}; click={clicked != null}; preferred={preferred}");
            // Earlier than the previous 120ms delay; one bounded settling pass covers
            // late geometry, delayed activation and Start11 overwriting its initial placement.
            ScheduleAttempt(opening, 35, false);
        }
        catch (Exception ex) { AddLog("event error: " + ex.GetType().Name); }
    }

    // Bounded, read-only trace: window classes/PIDs only, no titles, input,
    // command text or focus changes. Helps distinguish BBL, Explorer and Start11.
    private static void BeginShortcutTrace()
    {
        _traceUntil = Environment.TickCount64 + 1500;
        _lastTraceForeground = IntPtr.Zero;
        TraceShortcutFocus("shortcut", Root(GetForegroundWindow()));
        _shortcutTrace?.Stop();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        _shortcutTrace = timer;
        timer.Tick += (_, _) =>
        {
            if (!_enabled || Environment.TickCount64 >= _traceUntil)
            {
                timer.Stop(); _shortcutTrace = null;
                return;
            }
            var foreground = Root(GetForegroundWindow());
            TraceShortcutFocus("sample", foreground);
            ObserveRunFocus(foreground);
        };
        timer.Start();
    }

    private static void TraceShortcutFocus(string reason, IntPtr foreground)
    {
        if (foreground == _lastTraceForeground) return;
        _lastTraceForeground = foreground;
        GetWindowThreadProcessId(foreground, out uint pid);
        AddLog($"shortcut focus ({reason}): hwnd={foreground.ToInt64():X}; class={ClassOf(foreground)}; pid={pid}; own={pid == (uint)Environment.ProcessId}; calibratedMenu={IsMenuClass(foreground)}");
    }

    private static void CancelRunRecovery()
    {
        _runTracking = false; _runDialog = IntPtr.Zero; _runPid = 0; _runDeadline = 0;
    }

    // The real Run dialog is a shell-owned #32770 with its distinctive command
    // entry control (12298). Read the class/ID only, never the command contents.
    private static bool IsRunDialog(IntPtr hwnd, out uint pid)
    {
        GetWindowThreadProcessId(hwnd, out pid);
        GetWindowThreadProcessId(GetShellWindow(), out uint shellPid);
        if (pid == 0 || pid != shellPid || !IsWindowVisible(hwnd) || ClassOf(hwnd) != "#32770") return false;
        var combo = GetDlgItem(hwnd, 12298);
        return combo != IntPtr.Zero && ClassOf(combo) is "ComboBox" or "ComboBoxEx32" or "Edit";
    }

    private static void ObserveRunFocus(IntPtr hwnd)
    {
        if (!_runTracking) return;
        if (Environment.TickCount64 >= _runDeadline) { CancelRunRecovery(); return; }
        if (_runDialog == IntPtr.Zero)
        {
            if (IsRunDialog(hwnd, out uint pid))
            {
                _runDialog = hwnd; _runPid = pid;
                AddLog("Win+R: verified Run dialog captured");
            }
            return;
        }
        if (hwnd == _runDialog) return;
        GetWindowThreadProcessId(hwnd, out uint foregroundPid);
        var cls = ClassOf(hwnd);
        // The trace shows the taskbar is an intermediate foreground window.
        // Do not restore from it: wait for the calibrated menu itself.
        if (foregroundPid == _runPid && cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return;
        if (!IsMenuClass(hwnd) || Inspect(hwnd) is not { } menu || !Matches(menu))
        { CancelRunRecovery(); return; }
        if (Start11KeyboardObserver.WinHeld) return;
        if (!Start11KeyboardObserver.RunReleaseReady)
        { CancelRunRecovery(); return; }
        var target = _runDialog;
        uint expectedPid = _runPid;
        CancelRunRecovery(); // one attempt only, never fight a later user action
        if (Root(GetForegroundWindow()) != hwnd || !IsRunDialog(target, out uint targetPid) ||
            targetPid != expectedPid || GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0) return;
        bool accepted = SetForegroundWindow(target);
        AddLog($"Win+R: restore captured Run foreground accepted={accepted}; nowRun={Root(GetForegroundWindow()) == target}");
    }

    private static void CancelOpening()
    {
        _moveTimer?.Stop(); _moveTimer = null;
        _verifyTimer?.Stop(); _verifyTimer = null;
        _opening = null;
    }

    private static void ScheduleAttempt(Opening opening, int delay, bool followUp)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(delay) };
        _moveTimer = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop(); _moveTimer = null;
            if (!_enabled || !ReferenceEquals(_opening, opening)) return;
            TryMove(opening, followUp);
            if (!followUp && ReferenceEquals(_opening, opening))
                ScheduleAttempt(opening, 120, true);
        };
        timer.Start();
    }

    private static bool MayMove(Opening opening)
    {
        if (!_enabled || !ReferenceEquals(_opening, opening) || !IsWindowVisible(opening.Hwnd) ||
            ShortcutBlocked) return false;
        var foreground = Root(GetForegroundWindow());
        if (foreground == opening.Hwnd) { opening.WasForeground = true; return true; }
        // A show-only opening can be real even if Start11 did not receive a foreground
        // event. Never act after focus has left the menu or switched to another app.
        return Start11MenuPolicy.CanUseShowEvent(opening.ShowEvent, opening.WasForeground,
            foreground == opening.InitialForeground);
    }

    private static bool Matches(WindowInfo i) =>
        i.Visible && Start11MenuPolicy.Eligible(i.Class, i.Executable, i.Style, i.Bounds, i.ExStyle, i.ShellOwner) &&
        string.Equals(i.Class, AppPrefs.Start11MenuClass, StringComparison.Ordinal) &&
        string.Equals(i.Executable, AppPrefs.Start11MenuExecutable, StringComparison.OrdinalIgnoreCase);

    private static void TryMove(Opening opening, bool followUp)
    {
        try
        {
            var hwnd = opening.Hwnd;
            if (!MayMove(opening)) { AddLog("attempt skipped: menu hidden or foreground changed"); return; }
            if (Inspect(hwnd) is not { } i || !Matches(i))
            { AddLog("attempt skipped: calibrated identity/style not ready"); return; }
            Record(followUp ? "settle" : "before", i);
            var screen = System.Windows.Forms.Screen.FromRectangle(i.Bounds);
            // Preserve the original clicked anchor for both attempts. For keyboard
            // openings prefer the previous active app monitor, not stale menu geometry.
            if (opening.Target == null)
            {
                var anchor = opening.Clicked is { } clicked ? GetAnchor(clicked) : null;
                if (anchor == null)
                {
                    // Query actual live panel children, not just the Loaded/Unloaded
                    // weak registry. Auto-hidden/rebuilt panels can invalidate that registry.
                    var panels = PanelManager.LivePanels();
                    var anchors = panels.SelectMany(w => w.FindNativeStartButtons())
                        .Concat(Buttons.ToArray().Select(w => w.TryGetTarget(out var b) ? b : null).OfType<StartButtonControl>())
                        .Distinct().Select(GetAnchor).OfType<Anchor>().ToList();
                    var exactCount = anchors.Count;
                    foreach (var panel in panels)
                    {
                        if (!panel.FindNativeStartButtons().Any()) continue;
                        var fallback = GetPanelAnchor(panel);
                        if (fallback != null && !anchors.Any(a => string.Equals(a.Device, fallback.Device, StringComparison.OrdinalIgnoreCase)))
                            anchors.Add(fallback);
                    }
                    var device = Start11MenuPolicy.ChooseDevice(anchors.Select(a => a.Device),
                        opening.PreferredDevice, screen.DeviceName,
                        System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName);
                    anchor = anchors.FirstOrDefault(a => string.Equals(a.Device, device, StringComparison.OrdinalIgnoreCase));
                    AddLog($"keyboard anchors: livePanels={panels.Length}; registered={Buttons.Count}; exact={exactCount}; total={anchors.Count}; selected={device ?? "none"}");
                }
                opening.Target = anchor;
            }
            if (opening.Target is not { } target)
            { _status = "Menu matched; no usable BBL Start button."; AddLog(_status); return; }
            // Revalidate immediately before moving; don't use the stale rectangle if
            // Start11 changed size during initialization.
            if (!MayMove(opening) || Inspect(hwnd) is not { } live || live.Pid != i.Pid || !Matches(live)) return;
            var pos = Start11MenuPolicy.Position(live.Bounds.Size, target.Button, target.Bar, target.Work, target.Edge);
            bool needsMove = live.Bounds.Location != pos;
            bool moved = !needsMove ||
                SetWindowPos(hwnd, IntPtr.Zero, pos.X, pos.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpAsync);
            int error = moved ? 0 : Marshal.GetLastWin32Error();
            // For keyboard/show-only openings a second invalidate can help a late
            // compositor update even when coordinates already match. Don't repaint a
            // successful settled button click unnecessarily.
            bool requestRedraw = MayMove(opening) && (!followUp || needsMove || opening.Clicked == null);
            bool redraw = requestRedraw && RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren);
            _status = $"Menu matched on {target.Device}; move accepted={moved}, repaint requested={redraw}.";
            AddLog($"target={pos.X},{pos.Y}; attempt={(followUp ? "settle" : "early")}; needsMove={needsMove}; moveAccepted={moved}; error={error}; redrawRequested={redraw}");
            if (!followUp) return;
            _verifyTimer?.Stop();
            var verify = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
            _verifyTimer = verify;
            verify.Tick += (_, _) =>
            {
                verify.Stop(); _verifyTimer = null;
                if (MayMove(opening) && Inspect(hwnd) is { } after && after.Pid == i.Pid && Matches(after))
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
    // Keyboard-only fallback when the actual Start control is offscreen/auto-hidden
    // or temporarily unmeasurable. Reconstruct the docked bar on its configured screen
    // and use a previous clicked anchor only if that geometry still belongs to this bar.
    private static Anchor? GetPanelAnchor(PanelWindow host)
    {
        try
        {
            if (!host.IsLoaded || !host.IsVisible || !host.Panel.IsEnabled) return null;
            var configured = ScreenService.ForNumber(host.Panel.MonitorNumber);
            var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, configured?.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (screen == null) return null;
            var edge = host.Panel.Position;
            var measured = PhysicalRect(host);
            if (measured.Width <= 0 || measured.Height <= 0) return null;
            var bar = Start11MenuPolicy.DockedBar(measured, screen.Bounds, edge);
            if (LastClickedAnchors.TryGetValue(screen.DeviceName, out var cached) &&
                cached.Edge == edge && cached.Bar == bar && screen.Bounds.IntersectsWith(cached.Button))
                return new(cached.Button, bar, screen.WorkingArea, edge, screen.DeviceName);
            var button = host.FindNativeStartButtons().FirstOrDefault();
            Rectangle b = bar;
            if (button != null)
            {
                var actual = PhysicalRect(button);
                if (actual.Width > 0 && actual.Height > 0)
                {
                    // Translate the control's main-axis position from the measured bar
                    // to its reconstructed on-screen position; never use offscreen coords.
                    int x = Math.Clamp(bar.Left + actual.Left - measured.Left, bar.Left, Math.Max(bar.Left, bar.Right - actual.Width));
                    int y = Math.Clamp(bar.Top + actual.Top - measured.Top, bar.Top, Math.Max(bar.Top, bar.Bottom - actual.Height));
                    b = new Rectangle(x, y, Math.Min(actual.Width, bar.Width), Math.Min(actual.Height, bar.Height));
                }
            }
            return new(b, bar, screen.WorkingArea, edge, screen.DeviceName);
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
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr hwnd,int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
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

    internal static bool CanUseShowEvent(bool sawShow, bool wasForeground, bool sameForeground) =>
        sawShow && !wasForeground && sameForeground;

    internal static string? ChooseDevice(IEnumerable<string> available, string? active, string? menu, string? cursor)
    {
        var devices = available.ToArray();
        foreach (var candidate in new[] { active, menu, cursor })
            if (candidate != null && devices.Any(d => string.Equals(d, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        return devices.FirstOrDefault();
    }

    internal static Rectangle DockedBar(Rectangle measured, Rectangle screen, PanelPosition edge)
    {
        int w = Math.Clamp(measured.Width, 1, screen.Width);
        int h = Math.Clamp(measured.Height, 1, screen.Height);
        int x = edge switch { PanelPosition.Left => screen.Left, PanelPosition.Right => screen.Right-w,
            _ => Math.Clamp(measured.Left,screen.Left,screen.Right-w) };
        int y = edge switch { PanelPosition.Top => screen.Top, PanelPosition.Bottom => screen.Bottom-h,
            _ => Math.Clamp(measured.Top,screen.Top,screen.Bottom-h) };
        return new Rectangle(x,y,w,h);
    }

    internal static Point Position(Size menu, Rectangle button, Rectangle bar, Rectangle work, PanelPosition edge)
    {
        int x = edge switch { PanelPosition.Left => bar.Right, PanelPosition.Right => bar.Left-menu.Width, _ => button.Left };
        int y = edge switch { PanelPosition.Top => bar.Bottom, PanelPosition.Bottom => bar.Top-menu.Height, _ => button.Top };
        return new(Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-menu.Width)),
            Math.Clamp(y,work.Top,Math.Max(work.Top,work.Bottom-menu.Height)));
    }
}
