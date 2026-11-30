using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBarApp.Models;

public partial class ClipboardItem : BarItem
{
    public ClipboardItem() { TypeKey = ItemTypes.Clipboard; DisplayName = "Clipboard History"; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private int _historyLimit = 10;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private int _buttonSize = 26;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private int _clipSize = 120;
    [ObservableProperty] private int _expandedSize = 400;
    [JsonIgnore] public override string Description => $"{HistoryLimit} clips · {ButtonSize}px button · {ClipSize}px item";
    [JsonIgnore] public override bool Shrinkable => true;
}
