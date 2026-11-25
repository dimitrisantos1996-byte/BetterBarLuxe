using System.Drawing;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class AppBarWorkAreaTests
{
    // Non-primary monitor with negative coordinates, e.g. left of primary.
    private static readonly Rectangle Monitor = Rectangle.FromLTRB(-1920, 0, 0, 1080);

    [Theory]
    [InlineData(PanelPosition.Bottom, -1920, 0, 0, 1040, -1920, 1040, 0, 1080)]
    [InlineData(PanelPosition.Top, -1920, 40, 0, 1080, -1920, 0, 0, 40)]
    [InlineData(PanelPosition.Left, -1880, 0, 0, 1080, -1920, 0, -1880, 1080)]
    [InlineData(PanelPosition.Right, -1920, 0, -40, 1080, -40, 0, 0, 1080)]
    public void Real_inward_edge_is_reserved_on_every_side(PanelPosition edge,
        int wl, int wt, int wr, int wb, int bl, int bt, int br, int bb)
    {
        var bar = Rectangle.FromLTRB(bl, bt, br, bb);
        Assert.True(AppBarWorkArea.BoundaryRespected(Monitor,
            Rectangle.FromLTRB(wl, wt, wr, wb), bar, edge));
        Assert.False(AppBarWorkArea.BoundaryRespected(Monitor, Monitor, bar, edge));
    }

    [Fact]
    public void Existing_native_taskbar_reservation_is_not_enough_for_stacked_BBL_bar()
    {
        var bar = Rectangle.FromLTRB(-1920, 1000, 0, 1040);
        var explorerOnly = Rectangle.FromLTRB(-1920, 0, 0, 1040);
        var both = Rectangle.FromLTRB(-1920, 0, 0, 1000);
        Assert.False(AppBarWorkArea.BoundaryRespected(Monitor, explorerOnly, bar, PanelPosition.Bottom));
        Assert.True(AppBarWorkArea.BoundaryRespected(Monitor, both, bar, PanelPosition.Bottom));
    }

    [Fact]
    public void Off_monitor_bar_is_not_considered_reserved()
    {
        var bar = Rectangle.FromLTRB(0, 1040, 1920, 1080);
        Assert.False(AppBarWorkArea.BoundaryRespected(Monitor,
            Rectangle.FromLTRB(-1920, 0, 0, 1040), bar, PanelPosition.Bottom));
    }
}
