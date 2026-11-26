using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using BetterBarApp.Models;

namespace BetterBarApp.Services;

/// <summary>
/// Requests the Start menu using ordinary keyboard input. There is no private
/// Stardock API dependency and no global hook: whichever Start implementation
/// Windows currently has configured receives the shortcut.
/// </summary>
public static class NativeStartMenu
{
    private const byte VkLWin = 0x5B;
    private const byte VkCtrl = 0x11;
    private const byte VkEscape = 0x1B;
    private const byte VkA = 0x41;
    private const uint KeyUp = 0x0002;

    // Native Windows Quick Settings is OS-owned; Win+A only requests a toggle.
    // When a click first dismisses the OS flyout via light-dismiss, sending
    // Win+A AGAIN in Button.Click would instantly reopen it. Keep a logical
    // button-specific toggle so every second click is a deliberate close,
    // never a second OPEN command during the same gesture.
    private static WeakReference<FrameworkElement>? _quickSettingsSource;
    private static bool _quickSettingsOpenedFromBbl;

    public static void ToggleWindowsQuickSettings(FrameworkElement source)
    {
        if (_quickSettingsOpenedFromBbl &&
            _quickSettingsSource?.TryGetTarget(out var last) == true &&
            ReferenceEquals(source, last))
        {
            _quickSettingsOpenedFromBbl = false;
            QuickSettingsPositioning.CancelPending();
            // Clicking the taskbar already light-dismisses the native popup
            // on normal Windows 11 configurations. Do NOT send Win+A here.
            // If the shell window retained focus, Escape closes it safely.
            Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() =>
                {
                    if (IsQuickSettingsForeground())
                        Tap(VkEscape);
                }));
            return;
        }

        _quickSettingsSource = new WeakReference<FrameworkElement>(source);
        _quickSettingsOpenedFromBbl = true;
        // Anchor only explicit BBL speaker-button openings; ordinary Win+A remains native.
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() =>
            {
                QuickSettingsPositioning.Begin(source, () =>
                {
                    if (_quickSettingsSource?.TryGetTarget(out var current) == true && ReferenceEquals(source, current))
                        _quickSettingsOpenedFromBbl = false;
                });
                SendChord(VkLWin, VkA);
            }));
    }

    private static bool IsQuickSettingsForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        var className = new System.Text.StringBuilder(256);
        GetClassName(hwnd, className, className.Capacity);
        string type = className.ToString();
        // On Windows 11 24H2+ Quick Settings is hosted by ShellHost; older
        // versions use ShellExperienceHost. Never send Escape merely because
        // some unrelated UWP app happens to use the CoreWindow class.
        GetWindowThreadProcessId(hwnd, out uint pid);
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return (type == "ControlCenterWindow" &&
                    process.ProcessName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase)) ||
                   (type == "Windows.UI.Core.CoreWindow" &&
                    process.ProcessName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder buffer, int capacity);

    public static void Open(StartMenuMode mode)
    {
        // Let the button click finish before sending the Start shortcut.
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() =>
            {
                if (mode == StartMenuMode.CtrlEscape)
                    SendChord(VkCtrl, VkEscape);
                else if (mode == StartMenuMode.WindowsKey)
                    Tap(VkLWin);
            }));
    }

    /// <summary>Windows 11 native audio/network quick settings (Win+A).
    /// This requests the OS flyout without assuming an undocumented tray-window HWND.</summary>
    public static void OpenWindowsQuickSettings() =>
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() => SendChord(VkLWin, VkA)));

    private static void Tap(byte key)
    {
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, KeyUp, UIntPtr.Zero);
    }

    private static void SendChord(byte modifier, byte key)
    {
        keybd_event(modifier, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, KeyUp, UIntPtr.Zero);
        keybd_event(modifier, 0, KeyUp, UIntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
}
