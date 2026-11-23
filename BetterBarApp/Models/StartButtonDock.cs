namespace BetterBarApp.Models;

/// <summary>Independent Start-button placement along the bar's main axis.
/// The near/far edges are left/right for horizontal bars and top/bottom for vertical bars.</summary>
public enum StartButtonDock
{
    Flow = 0,
    Near = 1,
    Center = 2,
    Far = 3,
}
