using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class MonitorMovePolicyTests
{
    [Theory]
    [InlineData("chrome",true)]
    [InlineData("Xenon",true)]
    [InlineData("msedge",true)]
    [InlineData("brave",true)]
    [InlineData("Spotify",false)]
    [InlineData("firefox",false)]
    public void PipPatchIsLimitedToChromiumProcesses(string name,bool expected)
        => Assert.Equal(expected,MonitorMovePolicy.IsChromiumPipProcess(name));

    [Fact]
    public void PipButtonReservesBrowserControlsAndUsesDpi()
    {
        var frame=new Rectangle(-1600,20,1200,700);
        Assert.Equal(new Rectangle(-589,34,33,33),MonitorMovePolicy.PipButtonBounds(frame,frame,144));
        Assert.Equal(new Rectangle(-526,29,22,22),MonitorMovePolicy.PipButtonBounds(frame,frame,96));
    }

    [Fact]
    public void PipButtonDoesNotOverlapControlsOnVeryNarrowOrClippedWindows()
    {
        var narrow=new Rectangle(0,0,150,100);
        Assert.Equal(Rectangle.Empty,MonitorMovePolicy.PipButtonBounds(narrow,narrow,96));
        var frame=new Rectangle(0,0,600,400);
        Assert.Equal(Rectangle.Empty,MonitorMovePolicy.PipButtonBounds(frame,new Rectangle(0,20,600,380),96));
    }

    [Fact]
    public void PipHoverHidesAtFourSecondsAndReshowsOnlyOnMovementOrReentry()
    {
        var state=new PipHoverState();
        var cursor=new Point(10,20);
        Assert.True(state.Update(true,cursor,100));
        Assert.True(state.Visible);
        Assert.False(state.Update(true,cursor,4099));
        Assert.True(state.Update(true,cursor,4100));
        Assert.False(state.Visible);
        Assert.False(state.Update(true,cursor,5000));
        Assert.True(state.Update(true,new Point(11,20),5100));
        Assert.True(state.Visible);
        Assert.True(state.Update(false,cursor,5200));
        Assert.False(state.Visible);
        Assert.True(state.Update(true,cursor,5300));
        Assert.True(state.Visible);
    }

    [Fact]
    public void MaximisedCaptionPartlyAboveVisibleScreenStillGetsButton()
    {
        Assert.Equal(new Rectangle(3586,1,34,34),MonitorMovePolicy.ButtonBounds(
            new Rectangle(3624,-8,216,44),new Rectangle(80,0,3760,2160),44));
    }

    [Fact]
    public void SecondaryCaptionUsesDesktopCoordinatesAndVisibleHeight()
    {
        Assert.Equal(new Rectangle(5082,2161,18,18),MonitorMovePolicy.ButtonBounds(
            new Rectangle(5102,2154,147,26),new Rectangle(3329,2160,1920,1024),22));
    }

    [Fact]
    public void RejectsButtonIfCaptionLeavesNoRoom()
    {
        Assert.Equal(Rectangle.Empty,MonitorMovePolicy.ButtonBounds(
            new Rectangle(10,0,90,30),new Rectangle(0,0,100,100),22));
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
