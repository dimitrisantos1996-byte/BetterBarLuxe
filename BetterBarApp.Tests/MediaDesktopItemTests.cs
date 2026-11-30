using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;
public class MediaDesktopItemTests
{
    [Fact] public void Show_desktop_is_registered_and_cloneable()
    {
        Assert.IsType<ShowDesktopItem>(ItemTypeRegistry.Types.Single(t => t.Key == ItemTypes.ShowDesktop).Factory());
        var clone = Assert.IsType<ShowDesktopItem>(SettingsService.CloneItem(new ShowDesktopItem { Width = 42, ShowIcon = false }));
        Assert.Equal(42,clone.Width);
        Assert.False(clone.ShowIcon);
    }
    [Fact] public void Media_is_registered_and_cloneable()
    {
        Assert.IsType<MediaItem>(ItemTypeRegistry.Types.Single(t => t.Key == ItemTypes.Media).Factory());
        var clone = Assert.IsType<MediaItem>(SettingsService.CloneItem(new MediaItem { HideWhenIdle = false, ArtworkSize = 38 }));
        Assert.False(clone.HideWhenIdle);
        Assert.Equal(38,clone.ArtworkSize);
    }
    [Fact] public void Existing_media_configs_keep_passive_text()
    {
        var item = System.Text.Json.JsonSerializer.Deserialize<MediaItem>("{\"ArtworkAction\":0}")!;
        Assert.Equal(MediaArtworkAction.Smart,item.ArtworkAction);
        Assert.Equal(MediaArtworkAction.None,item.TextAction);
    }

    [Theory]
    [InlineData(MediaArtworkAction.Smart, MediaArtworkAction.Source)]
    [InlineData(MediaArtworkAction.None, MediaArtworkAction.BblPlayer)]
    [InlineData(MediaArtworkAction.BblPlayer, MediaArtworkAction.None)]
    [InlineData(MediaArtworkAction.Smart, MediaArtworkAction.Smart)]
    public void Media_click_actions_clone_independently(MediaArtworkAction artwork, MediaArtworkAction text)
    {
        var item = new MediaItem { ArtworkAction=artwork, TextAction=text };
        var clone = Assert.IsType<MediaItem>(SettingsService.CloneItem(item));
        Assert.Equal(artwork,clone.ArtworkAction);
        Assert.Equal(text,clone.TextAction);
    }
}
