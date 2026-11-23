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
