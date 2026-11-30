using System.Runtime.InteropServices;

namespace BetterBarApp.Services;

/// <summary>Per-panel holds, without changing its saved auto-hide setting.</summary>
internal sealed class ContextMenuHold
{
    private readonly HashSet<object> _open = new(ReferenceEqualityComparer.Instance);
    private long _nativeDeadline;
    private bool _nativeSeen;
    internal uint NativeThread { get; private set; }
    internal bool IsHeld => _open.Count > 0 || NativeThread != 0;
    internal void Open(object menu) => _open.Add(menu);
    internal void Close(object menu) => _open.Remove(menu);
    internal void BeginNative(uint thread, long now)
    {
        if (thread == 0) return;
        NativeThread = thread;
        _nativeDeadline = now + 1000;
        _nativeSeen = false;
    }
    internal void UpdateNative(long now, bool active)
    {
        if (NativeThread == 0) return;
        if (active) { _nativeSeen = true; return; }
        if (_nativeSeen || now >= _nativeDeadline) NativeThread = 0;
    }
    internal void Clear()
    {
        _open.Clear();
        NativeThread = 0;
        _nativeSeen = false;
    }

    // Standard Win32 menu loops on the tray owner thread. Do not treat
    // arbitrary foreground windows or app-defined popups as native menus.
    internal static bool IsNativeMenuActive(uint thread)
    {
        if (thread == 0) return false;
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) && (info.Flags & 0x1c) != 0;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
}
