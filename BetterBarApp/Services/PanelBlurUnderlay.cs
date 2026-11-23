using System.Runtime.InteropServices;

namespace BetterBarApp.Services;

/// <summary>
/// Native, non-layered blur surface immediately BEHIND a transparent WPF appbar.
/// WPF layered windows cannot themselves render a reliable DWM Acrylic client
/// backdrop (black/opaque rectangles on some Windows 11 builds). Splitting the
/// blur and interactive WPF icons into two windows avoids that conflict.
///
/// The native HWND is a nonactivating, click-through tool window, never an
/// AppBar, never a task-window, and owns no mouse input or focus.
/// </summary>
public sealed class PanelBlurUnderlay : IDisposable
{
    private readonly IntPtr _bar;
    private IntPtr _handle;

    private const int WM_NCHITTEST = 0x84;
    private const int WM_MOUSEACTIVATE = 0x21;
    private const int WM_ERASEBKGND = 0x14;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    private const string ClassName = "BBL_NativeBlurUnderlay";
    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static readonly WndProc WindowProc = ProcessMessage;
    private static ushort _classAtom;

    private PanelBlurUnderlay(IntPtr bar, IntPtr handle)
    {
        _bar = bar;
        _handle = handle;
    }

    public static PanelBlurUnderlay? TryCreate(IntPtr bar)
    {
        if (bar == IntPtr.Zero) return null;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            if (!EnsureClass()) return null;
            hwnd = CreateWindowEx(
                WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                ClassName, "BBL blur", WS_POPUP,
                0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero,
                GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return null;

            // State 3 is the simplest Windows blur-behind. Unlike the previous
            // transient DWM backdrop path, it does not extend a glass frame into
            // the WPF client (which was rendering black).
            bool active = SetAccent(hwnd, 3, 0);
            if (!active)
            {
                // Older and some newer desktop compositors support Acrylic (4)
                // instead of simple blur. Its tint is deliberately faint.
                active = SetAccent(hwnd, 4, unchecked((int)0x30202020));
            }
            if (!active)
            {
                DestroyWindow(hwnd);
                return null;
            }

            var underlay = new PanelBlurUnderlay(bar, hwnd);
            underlay.SyncPosition();
            return underlay;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (SEHException) { }
        catch (System.ComponentModel.Win32Exception) { }
        if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
        return null;
    }

    /// <summary>Window rects are physical screen pixels, not WPF logical DIPs.
    /// Insert BELOW the real appbar, maintaining correct per-monitor DPI and
    /// retaining WPF as the topmost interactive surface.</summary>
    public void SyncPosition()
    {
        if (_handle == IntPtr.Zero) return;
        if (!IsWindowVisible(_bar) || !GetWindowRect(_bar, out var rect) ||
            rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            ShowWindow(_handle, 0); // SW_HIDE
            return;
        }
        SetWindowPos(_handle, _bar,
            rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        var window = _handle;
        _handle = IntPtr.Zero;
        try { DestroyWindow(window); } catch { }
    }

    private static bool EnsureClass()
    {
        if (_classAtom != 0) return true;
        var klass = new WNDCLASSEX
        {
            Size = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            WndProc = Marshal.GetFunctionPointerForDelegate(WindowProc),
            Instance = GetModuleHandle(null),
            ClassName = ClassName,
            Background = IntPtr.Zero,
        };
        _classAtom = RegisterClassEx(ref klass);
        return _classAtom != 0;
    }

    private static IntPtr ProcessMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // The native surface must never consume mouse clicks intended for the
        // taskbar, other applications, or the desktop.
        if (msg == WM_NCHITTEST) return new IntPtr(-1); // HTTRANSPARENT
        if (msg == WM_MOUSEACTIVATE) return new IntPtr(4); // MA_NOACTIVATEANDEAT
        if (msg == WM_ERASEBKGND) return new IntPtr(1);
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static bool SetAccent(IntPtr hwnd, int state, int colour)
    {
        var policy = new ACCENT_POLICY { AccentState = state, GradientColor = colour };
        IntPtr allocated = Marshal.AllocHGlobal(Marshal.SizeOf<ACCENT_POLICY>());
        try
        {
            Marshal.StructureToPtr(policy, allocated, false);
            var data = new WINDOWCOMPOSITIONATTRIBDATA
            {
                Attribute = 19, Data = allocated,
                SizeOfData = Marshal.SizeOf<ACCENT_POLICY>(),
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally { Marshal.FreeHGlobal(allocated); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint Size, Style;
        public IntPtr WndProc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ACCENT_POLICY
    {
        public int AccentState, AccentFlags, GradientColor, AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWCOMPOSITIONATTRIBDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string className,
        string title, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameters);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(
        IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(
        IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);
}
