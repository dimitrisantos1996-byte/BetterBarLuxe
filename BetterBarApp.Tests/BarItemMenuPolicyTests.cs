using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class BarItemMenuPolicyTests
{
    [Fact]
    public void OnlyBarBackgroundAndStartButtonsHaveAppWideCommands()
    {
        Assert.True(BarItemMenu.IncludesAppCommands(null));
        foreach (var type in ItemTypeRegistry.Types)
        {
            var item = type.Factory();
            Assert.Equal(item is StartButtonItem, BarItemMenu.IncludesAppCommands(item));
        }
    }
}
