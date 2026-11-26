using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class MonitorMovePolicyTests
{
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
