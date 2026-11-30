using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBarApp.Models;

[JsonDerivedType(typeof(LauncherItem),    typeDiscriminator: "Launcher")]
[JsonDerivedType(typeof(TaskButtonsItem), typeDiscriminator: "TaskButtons")]
[JsonDerivedType(typeof(SeparatorItem),   typeDiscriminator: "Separator")]
[JsonDerivedType(typeof(StartButtonItem), typeDiscriminator: "StartButton")]
[JsonDerivedType(typeof(ClockItem),       typeDiscriminator: "Clock")]
[JsonDerivedType(typeof(SystemMonitorItem), typeDiscriminator: "SystemMonitor")]
[JsonDerivedType(typeof(AudioControlItem), typeDiscriminator: "AudioControl")]
[JsonDerivedType(typeof(SystemTrayItem), typeDiscriminator: "SystemTray")]
[JsonDerivedType(typeof(PowerItem), typeDiscriminator: "Power")]
[JsonDerivedType(typeof(WeatherItem), typeDiscriminator: "Weather")]
[JsonDerivedType(typeof(ShowDesktopItem), typeDiscriminator: "ShowDesktop")]
[JsonDerivedType(typeof(MediaItem), typeDiscriminator: "Media")]
[JsonDerivedType(typeof(ClipboardItem), typeDiscriminator: "Clipboard")]
public abstract partial class BarItem : ObservableObject
{
    [ObservableProperty] private string _typeKey     = string.Empty;
    [ObservableProperty] private bool _bypassIconTint;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PositionSummary))]
    private ItemPositionAnchor _positionAnchor;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PositionSummary))]
    private int _positionOffset;

    [JsonIgnore]
    public bool HasFixedPosition => PositionAnchor is ItemPositionAnchor.Start or ItemPositionAnchor.Center or ItemPositionAnchor.End;

    [JsonIgnore]
    public bool HasRestPosition => PositionAnchor is ItemPositionAnchor.RestStart or ItemPositionAnchor.RestCenter or ItemPositionAnchor.RestEnd;

    [JsonIgnore]
    public bool HasPositionOverride => HasFixedPosition || HasRestPosition;

    [JsonIgnore]
    public string PositionSummary => PositionAnchor switch
    {
        ItemPositionAnchor.RestStart => "Rest towards start",
        ItemPositionAnchor.RestCenter => "Rest towards centre",
        ItemPositionAnchor.RestEnd => "Rest towards end",
        _ => HasFixedPosition ? $"Locked · {PositionAnchor} · {PositionOffset:+0;-0;0} px"
            : "Position: automatic / existing item settings"
    };

    private string _displayName = "New Item";
    public string DisplayName
    {
        get => _displayName;
        set => SetProperty(ref _displayName, NormalizeDisplayName(value));
    }

    // Older saved layouts and imported configurations contain the old names.
    // Preserve the serialized type discriminator and any genuinely custom labels.
    private string NormalizeDisplayName(string value)
    {
        if (this is LauncherItem && (string.Equals(value, "Launcher", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "Quick Launch", StringComparison.OrdinalIgnoreCase))) return "App Shortcuts";
        if (this is TaskButtonsItem && string.Equals(value, "Task Buttons", StringComparison.OrdinalIgnoreCase)) return "Running Apps";
        return value;
    }

    /// <summary>
    /// One-line summary of the item's current settings, shown in column 2 of the
    /// panel editor's item list. Every item type must implement this — it should
    /// describe the configuration as concisely as possible.
    /// </summary>
    [JsonIgnore]
    public abstract string Description { get; }

    /// <summary>
    /// Internal sizing hint (not persisted, not user-facing): when the panel's items
    /// overflow the available width, shrinkable items are scaled down proportionally to
    /// make everything fit. Most items are fixed-width; only Running Apps shrinks.
    /// </summary>
    [JsonIgnore]
    public virtual bool Shrinkable => false;
}
