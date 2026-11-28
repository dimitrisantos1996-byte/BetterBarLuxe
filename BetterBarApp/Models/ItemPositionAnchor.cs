namespace BetterBarApp.Models;

/// <summary>Automatic retains the item's original placement settings. Start and End
/// measure from the corresponding bar edge; Center is a signed midpoint offset.</summary>
public enum ItemPositionAnchor
{
    Automatic = 0, Start = 1, Center = 2, End = 3,
    RestStart = 4, RestCenter = 5, RestEnd = 6
}

