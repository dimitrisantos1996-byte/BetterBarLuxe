using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;
namespace BetterBarApp.Tests;
public class MediaIntegrationTests
{
    [Theory]
    [InlineData("Spotify", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("MSEdge", "Edge")]
    [InlineData("Xenon.exe", "Xenon")]
    [InlineData("notspotify", "Unknown")]
    [InlineData("308046B0AF4A39CB", "Unknown")]
    public void Source_ids_match_known_providers(string source,string expected)
        =>Assert.Equal(expected,MediaIntegrations.Identify(source).ToString());
    [Fact] public void Native_control_names_do_not_match_close_or_unrelated_controls()
    {
        Assert.True(MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Spotify,"Open Miniplayer"));
        Assert.False(MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Spotify,"Close Miniplayer"));
        Assert.False(MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Chrome,"Exit picture-in-picture"));
        Assert.False(MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Chrome,"Play"));
    }
    [Fact] public void Artwork_action_survives_clone()
    {
        Assert.Equal(MediaArtworkAction.Smart,new MediaItem().ArtworkAction);
        var item=new MediaItem{ArtworkAction=MediaArtworkAction.BblPlayer};
        Assert.Equal(MediaArtworkAction.BblPlayer,Assert.IsType<MediaItem>(SettingsService.CloneItem(item)).ArtworkAction);
    }
}
