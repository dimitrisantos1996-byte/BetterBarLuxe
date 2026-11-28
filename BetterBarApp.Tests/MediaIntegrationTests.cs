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
    [Theory]
    [InlineData("Open Miniplayer (Ctrl+M)",true)]
    [InlineData("Show mini-player",true)]
    [InlineData("Close miniplayer",false)]
    [InlineData("Miniplayer",false)]
    [InlineData("Play",false)]
    [InlineData("Pause",false)]
    public void Spotify_names_are_normalized_without_matching_close(string name,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Spotify,name));
    [Theory]
    [InlineData("Open Miniplayer","",true)]
    [InlineData("","Open Miniplayer",true)]
    [InlineData("Miniplayer","Open Miniplayer",true)]
    [InlineData("Pause","Open Miniplayer",false)]
    [InlineData("Play","Open Miniplayer",false)]
    [InlineData("Close Miniplayer","Open Miniplayer",false)]
    [InlineData("Miniplayer","",false)]
    public void Spotify_targets_only_explicit_open_controls(string name,string help,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.IsSpotifyOpenControl(name,help));

    [Theory]
    [InlineData("Open Picture-in-Picture (Ctrl+Shift+])",true)]
    [InlineData("Exit Picture-in-Picture",false)]
    [InlineData("Watch in Picture-in-Picture",true)]
    [InlineData("Start picture-in-picture",true)]
    [InlineData("Show picture-in-picture",true)]
    [InlineData("Close picture-in-picture",false)]
    public void Browser_names_match_open_actions(string name,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.IsNativeControlName(MediaIntegrations.Provider.Chrome,name));
    [Theory]
    [InlineData("Control your music, videos and more",true)]
    [InlineData("Media controls",true)]
    [InlineData("Play",false)]
    public void Browser_toolbar_is_identified_separately(string name,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.IsMediaToolbarName(name));
    [Fact] public void Title_matching_normalizes_whitespace()
    {
        Assert.True(MediaIntegrations.TitleMatches("A video  title - YouTube", "A video title"));
        Assert.False(MediaIntegrations.TitleMatches("Different tab", "A video title"));
        Assert.False(MediaIntegrations.TitleMatches("Browser",""));
    }
    [Theory]
    [InlineData("Picture in picture",true)]
    [InlineData("Picture-in-Picture",true)]
    [InlineData("Media controls",false)]
    [InlineData("Open picture-in-picture",false)]
    [InlineData("Spotify Miniplayer",false)]
    public void Cleanup_recognizes_only_native_video_window_title(string name,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.IsFloatingVideoTitle(name));

    [Theory]
    [InlineData(449,0,false)]
    [InlineData(450,100,true)]
    [InlineData(450,101,false)]
    [InlineData(900,600,false)]
    [InlineData(950,600,true)]
    [InlineData(2000,-1,false)]
    public void Fast_cleanup_requires_minimum_age_and_stable_pip(long elapsed,long firstSeen,bool expected)
        =>Assert.Equal(expected,MediaIntegrations.PipSettled(elapsed,firstSeen));

    [Fact] public void Artwork_action_survives_clone()
    {
        Assert.Equal(MediaArtworkAction.Smart,new MediaItem().ArtworkAction);
        var item=new MediaItem{ArtworkAction=MediaArtworkAction.BblPlayer};
        Assert.Equal(MediaArtworkAction.BblPlayer,Assert.IsType<MediaItem>(SettingsService.CloneItem(item)).ArtworkAction);
    }
}
