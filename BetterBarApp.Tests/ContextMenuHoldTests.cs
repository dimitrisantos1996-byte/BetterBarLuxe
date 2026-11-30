using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;
public class ContextMenuHoldTests
{
    [Fact]
    public void OverlappingMenusAndPanelsAreIndependent()
    {
        var a = new ContextMenuHold();
        var b = new ContextMenuHold();
        var first = new object();
        var second = new object();
        a.Open(first); a.Open(first); a.Open(second);
        Assert.True(a.IsHeld);
        Assert.False(b.IsHeld);
        a.Close(first);
        Assert.True(a.IsHeld);
        a.Close(second);
        Assert.False(a.IsHeld);
    }

    [Fact]
    public void NativeMenuWaitsForAppearanceThenReleasesOnClose()
    {
        var hold = new ContextMenuHold();
        hold.BeginNative(42,100);
        hold.UpdateNative(500,false);
        Assert.True(hold.IsHeld);
        hold.UpdateNative(800,true);
        hold.UpdateNative(3000,true);
        Assert.True(hold.IsHeld);
        hold.UpdateNative(3040,false);
        Assert.False(hold.IsHeld);
    }

    [Fact]
    public void MissingNativeMenuExpiresAndClearResetsAllHolds()
    {
        var hold = new ContextMenuHold();
        hold.BeginNative(42,100);
        hold.UpdateNative(1100,false);
        Assert.False(hold.IsHeld);
        hold.Open(new object());
        hold.BeginNative(42,2000);
        hold.Clear();
        Assert.False(hold.IsHeld);
        Assert.Equal(0u,hold.NativeThread);
    }
}
