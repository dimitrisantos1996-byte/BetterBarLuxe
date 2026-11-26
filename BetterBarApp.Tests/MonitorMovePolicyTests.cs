using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class MonitorMovePolicyTests
{
    [Fact]
    public void MaximisedCaptionPartlyAboveVisibleScreenStillGetsButton()
    {
        Assert.Equal(new Rectangle(3584,0,36,36),MonitorMovePolicy.ButtonBounds(
            new Rectangle(3624,-8,216,44),new Rectangle(80,0,3760,2160),44));
    }

    [Fact]
    public void SecondaryCaptionUsesDesktopCoordinatesAndVisibleHeight()
    {
        Assert.Equal(new Rectangle(5080,2160,20,20),MonitorMovePolicy.ButtonBounds(
            new Rectangle(5102,2154,147,26),new Rectangle(3329,2160,1920,1024),22));
    }

    [Fact]
    public void RejectsButtonIfCaptionLeavesNoRoom()
    {
        Assert.Equal(Rectangle.Empty,MonitorMovePolicy.ButtonBounds(
            new Rectangle(10,0,90,30),new Rectangle(0,0,100,100),22));
    }

    [Fact]
    public void OnlyExposedCaptionButtonsAreShown()
    {
        var button = new Rectangle(100,20,24,24);
        Assert.True(MonitorMovePolicy.Exposed(button,new[] { new Rectangle(200,0,100,100) }));
        Assert.False(MonitorMovePolicy.Exposed(button,new[] { new Rectangle(120,0,100,100) }));
        Assert.False(MonitorMovePolicy.Exposed(button,new[] { new Rectangle(0,0,500,500) }));
    }

    [Fact]
    public void ScalesWindowFrom4KTo1080pAndBack()
    {
        var primary = new Rectangle(0,0,3840,2160);
        var secondary = new Rectangle(3329,2160,1920,1080);
        var window = new Rectangle(400,200,1600,1000);
        var moved = MonitorMovePolicy.Scale(window,primary,secondary);
        Assert.Equal(new Rectangle(3529,2260,800,500),moved);
        Assert.Equal(window,MonitorMovePolicy.Scale(moved,secondary,primary));
    }

    [Fact]
    public void ClampsToNegativeCoordinateWorkArea()
    {
        Assert.Equal(new Rectangle(-1920,40,1920,1040),MonitorMovePolicy.Scale(
            new Rectangle(-100,-100,4000,3000),new Rectangle(0,0,3840,2160),
            new Rectangle(-1920,40,1920,1040)));
    }

    [Fact]
    public void RespectsReservedBarSpace()
    {
        Assert.Equal(new Rectangle(80,0,3760,2160),MonitorMovePolicy.Scale(
            new Rectangle(3329,2160,1920,1024),new Rectangle(3329,2160,1920,1024),
            new Rectangle(80,0,3760,2160)));
    }
}
