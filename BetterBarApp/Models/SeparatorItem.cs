using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBarApp.Models;

public partial class SeparatorItem : BarItem, IGrowToFillItem
{
    public SeparatorItem()
    {
        TypeKey     = ItemTypes.Separator;
        DisplayName = "Separator";
    }

    // Space (px) between the separator line and the items on either side.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private int  _margin  = 6;
    // Whether the separator line is drawn (false = invisible spacer).
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private bool _visible = true;
    // Whether this separator expands to fill the panel's remaining width.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private bool _growToFill;

    // Fixed offset from the bar's starting edge (left for horizontal, top
    // for vertical). Captured from the live separator when the user enables
    // "Lock at current position". Unlike a grow spacer, it never follows the
    // changing task-button width. Both values persist with the bar definition.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private bool _lockPosition;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private double _lockedPositionPx = -1;

    [JsonIgnore]
    public override string Description
    {
        get
        {
            var parts = new List<string>
            {
                Visible ? "visible" : "invisible",
                $"{Margin}px margin",
            };
            if (GrowToFill) parts.Add("grow to fill");
            if (LockPosition && LockedPositionPx >= 0)
                parts.Add($"fixed at {LockedPositionPx:0}px");
            return string.Join("  ·  ", parts);
        }
    }
}
