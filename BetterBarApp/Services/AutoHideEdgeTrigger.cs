using System.Drawing;
using BetterBarApp.Models;

namespace BetterBarApp.Services;

/// <summary>A physical-pixel hover trigger with no visible or input-blocking window.
/// Use the actual AppBar rectangle so secondary displays and negative coordinates work.</summary>
public static class AutoHideEdgeTrigger
{
    public const int TriggerPixels = 2;

    public static bool IsAtEdge(Rectangle bar, Point cursor, PanelPosition edge)
    {
        if (bar.Width <= 0 || bar.Height <= 0 || !bar.Contains(cursor))
            return false;
        return edge switch
        {
            PanelPosition.Left => cursor.X - bar.Left < TriggerPixels,
            PanelPosition.Right => bar.Right - 1 - cursor.X < TriggerPixels,
            PanelPosition.Top => cursor.Y - bar.Top < TriggerPixels,
            PanelPosition.Bottom => bar.Bottom - 1 - cursor.Y < TriggerPixels,
            _ => false,
        };
    }
}
