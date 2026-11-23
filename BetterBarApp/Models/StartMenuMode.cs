namespace BetterBarApp.Models;

/// <summary>
/// Choose the Start menu on each BBL button. WindowsKey delegates to the
/// active shell (Start11 if it captures Win; native Windows otherwise).
/// CtrlEscape is an alternative for compatibility testing.
/// </summary>
public enum StartMenuMode
{
    WindowsKey = 0,
    CtrlEscape = 1,
    BetterBarMenu = 2,
}
