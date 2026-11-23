namespace BetterBarApp.Models;

/// <summary>How a task button should present its icon/title. Auto favors compact
/// icon-only buttons on narrow left/right bars without removing useful hover previews.</summary>
public enum TaskButtonDisplayMode
{
    Auto = 0,
    IconAndText = 1,
    IconsOnly = 2,
    TextOnly = 3,
}
