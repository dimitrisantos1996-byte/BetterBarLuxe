namespace BetterBarApp.Models;

/// <summary>How the start menu's Favorites (quick launch) pane lays its items out.</summary>
public enum FavoritesView
{
    /// <summary>A wrapping grid of tiles, icon above the label — the Plasma-style default.</summary>
    LargeIcons,
    /// <summary>A single column of rows, small icon beside the label.</summary>
    SmallIcons,
    /// <summary>A single column of rows showing the label and the target path.</summary>
    Details,
}
