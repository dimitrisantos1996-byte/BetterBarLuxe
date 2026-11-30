using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterBarApp.Models;

public partial class MediaItem : BarItem
{
    public MediaItem() { TypeKey = ItemTypes.Media; DisplayName = "Media Player"; }
    [ObservableProperty] private bool _hideWhenIdle = true;
    [ObservableProperty] private bool _showArtwork = true;
    [ObservableProperty] private MediaArtworkAction _artworkAction = MediaArtworkAction.Smart;
    [ObservableProperty] private bool _showText = true;
    // Existing configurations had non-interactive text.
    [ObservableProperty] private MediaArtworkAction _textAction = MediaArtworkAction.None;
    [ObservableProperty] private int _artworkSize = 26;
    [ObservableProperty] private int _textWidth = 130;
    [ObservableProperty] private int _buttonSize = 22;
    [ObservableProperty] private int _margin = 4;
    [JsonIgnore] public override string Description => "Windows media session";
}
