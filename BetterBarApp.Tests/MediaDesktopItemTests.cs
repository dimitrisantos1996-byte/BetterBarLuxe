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
}
