using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class FullscreenPlacementTests
{
    [Fact]
    public void Fullscreen_detection_is_monitor_specific()
    {
        var left=new Rectangle(-1920,0,1920,1080);
        var right=new Rectangle(0,0,2560,1440);
        Assert.True(AdaptivePerformance.Covers(left,left));
        Assert.False(AdaptivePerformance.Covers(left,right));
        Assert.False(AdaptivePerformance.Covers(new Rectangle(-1920,0,1920,1040),left));
    }
    [Fact]
    public void Fullscreen_tolerates_small_frame_rounding()
    {
        Assert.True(AdaptivePerformance.Covers(new Rectangle(1,1,1918,1078),new Rectangle(0,0,1920,1080)));
    }
    [Fact]
    public void Placement_preserves_size_and_supports_negative_monitor_coordinates()
    {
        var actual=CursorWindowPlacement.Place(new Rectangle(200,100,900,700),new Rectangle(0,0,1920,1040),new Rectangle(-2560,0,2560,1400));
        Assert.Equal(new Size(900,700),actual.Size);
        Assert.True(new Rectangle(-2560,0,2560,1400).Contains(actual));
    }
    [Fact]
    public void Placement_clamps_oversized_or_offscreen_windows_to_destination_work_area()
    {
        var work=new Rectangle(1920,40,800,560);
        var actual=CursorWindowPlacement.Place(new Rectangle(3000,-500,1200,900),new Rectangle(0,0,1920,1080),work);
        Assert.Equal(work,actual);
    }
}
