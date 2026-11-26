using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterBarApp.Services;

internal enum Start11KeyIntent { WinTap, CtrlEscape, Shortcut, RunChord, RunReleased }

/// <summary>In-memory gesture classifier; does not retain ordinary keys or text.</summary>
internal sealed class Start11GestureState
{
    private bool _leftWin, _rightWin, _combo, _ctrlEscape, _runChord;
    internal bool WinHeld => _leftWin || _rightWin;
    internal bool ShortcutHeld => WinHeld && _combo;

    internal Start11KeyIntent? Observe(int vk, bool down, bool ctrl, bool alt, bool shift)
    {
        if (vk is 0x5B or 0x5C)
        {
            bool wasHeld = _leftWin || _rightWin;
            if (down && !wasHeld) { _combo = ctrl || alt || shift; _runChord = false; }
            if (vk == 0x5B) _leftWin = down; else _rightWin = down;
            if (down)
                return _combo && !_runChord ? Start11KeyIntent.Shortcut : null;
            if (wasHeld && !_leftWin && !_rightWin)
            {
                var result = _runChord ? Start11KeyIntent.RunReleased : _combo ? Start11KeyIntent.Shortcut : Start11KeyIntent.WinTap;
                _combo = false; _runChord = false;
                return result;
            }
            return null;
        }
        if (down && (_leftWin || _rightWin))
        {
            if (_runChord && vk == 0x52 && !ctrl && !alt && !shift) return null;
            bool run = !_combo && vk == 0x52 && !ctrl && !alt && !shift;
            _combo = true;
            _runChord = run;
            return run ? Start11KeyIntent.RunChord : Start11KeyIntent.Shortcut;
        }
        if (vk == 0x1B)
        {
            if (!down) { _ctrlEscape = false; return null; }
            if (ctrl && !alt && !shift && !_ctrlEscape)
            {
                _ctrlEscape = true;
                return Start11KeyIntent.CtrlEscape;
            }
        }
        return null;
    }
}

/// <summary>Passive WH_KEYBOARD_LL observer. Always forwards every event; never injects or suppresses keys.
/// Installed only while the owner-enabled calibrated Start11 integration is active.
/// No key codes are logged, stored or transmitted; only Start/shortcut gesture categories are emitted.</summary>
internal static class Start11KeyboardObserver
{
    private static IntPtr _hook;
    private static readonly HookProc Proc = Callback;
    private static Start11GestureState _state = new();
    private static Action<Start11KeyIntent>? _sink;
    private static Dispatcher? _dispatcher;
    private static int _generation;
    private static long _shortcutUntil, _runReleasedUntil;
    internal static bool RunReleaseReady => !_state.WinHeld && Environment.TickCount64 < _runReleasedUntil;
    internal static bool WinHeld => _state.WinHeld;
    internal static bool ShortcutHeld => _state.ShortcutHeld;
    // Updated inside the hook before dispatching notifications: a queued menu
    // event cannot slip through between physical chord detection and cancellation.
    internal static bool CorrectionBlocked => _state.WinHeld || Environment.TickCount64 < _shortcutUntil;

    internal static bool Start(Action<Start11KeyIntent> sink)
    {
        _sink = sink;
        if (_hook != IntPtr.Zero) return true;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _state = new();
        _shortcutUntil = _runReleasedUntil = 0;
        // If installed during an existing chord, mark it as a shortcut rather than a tap.
        if (Held(0x5B)) _state.Observe(0x5B,true,true,false,false);
        if (Held(0x5C)) _state.Observe(0x5C,true,true,false,false);
        _hook = SetWindowsHookEx(13, Proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    internal static void Stop()
    {
        ++_generation;
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _sink = null; _dispatcher = null; _state = new(); _shortcutUntil = _runReleasedUntil = 0;
    }

    private static IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        try
        {
            if (code >= 0)
            {
                var key = Marshal.PtrToStructure<KeyData>(data);
                int msg = (int)message;
                bool down = msg is 0x100 or 0x104;
                if ((key.Flags & 0x10) == 0 && (down || msg is 0x101 or 0x105))
                {
                    int vk = (int)key.Vk;
                    var intent = _state.Observe(vk, down, Held(0x11), Held(0x12), Held(0x10));
                    // Any new physical key press after release invalidates a pending recovery.
                    if (down) _runReleasedUntil = 0;
                    if (intent == Start11KeyIntent.RunReleased) _runReleasedUntil = Environment.TickCount64 + 650;
                    if (intent is Start11KeyIntent.Shortcut or Start11KeyIntent.RunChord or Start11KeyIntent.RunReleased) _shortcutUntil = Environment.TickCount64 + 1200;
                    else if (intent is Start11KeyIntent.WinTap or Start11KeyIntent.CtrlEscape) _shortcutUntil = 0;
                    if (intent is { } i && _dispatcher is { } dispatcher && !dispatcher.HasShutdownStarted)
                    {
                        int generation = _generation;
                        dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        {
                            if (generation == _generation) _sink?.Invoke(i);
                        }));
                    }
                }
            }
        }
        catch { }
        return CallNextHookEx(_hook, code, message, data);
    }

    private static bool Held(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr SetWindowsHookEx(int id,HookProc proc,IntPtr module,uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
