using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBarApp.Models;

public partial class ShowDesktopItem : BarItem
{
    public ShowDesktopItem() { TypeKey = ItemTypes.ShowDesktop; DisplayName = "Show Desktop"; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Description))] private int _width = 20;
    [ObservableProperty] private int _margin = 2;
    [ObservableProperty] private bool _showIcon = true;
    [JsonIgnore] public override string Description => $"{Width}px · desktop toggle";
}
