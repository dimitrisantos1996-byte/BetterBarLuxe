using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class ItemTintBypassTests
{
    [Fact]
    public void StartDefaultsToOriginalLogoColours()
    {
        Assert.True(new StartButtonItem().BypassIconTint);
        Assert.False(new LauncherItem().BypassIconTint);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<StartButtonItem>("{}")!.BypassIconTint);
    }

    [Fact]
    public void EveryRegisteredItemCanPersistItsTintBypass()
    {
        foreach (var registration in ItemTypeRegistry.Types)
        {
            var item=registration.Factory();
            item.BypassIconTint=true;
            Assert.True(SettingsService.CloneItem(item).BypassIconTint);
            item.BypassIconTint=false;
            Assert.False(SettingsService.CloneItem(item).BypassIconTint);
        }
    }

    [Fact]
    public void VectorBypassUsesUntintedThemeForeground()
    {
        Assert.Equal("TaskBtnFg",IconTintService.GlyphResource(true));
        Assert.Equal("BBLIconForeground",IconTintService.GlyphResource(false));
    }
}
