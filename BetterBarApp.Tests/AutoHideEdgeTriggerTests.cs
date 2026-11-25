using System.Drawing;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class AutoHideEdgeTriggerTests
{
    [Theory]
    [InlineData(PanelPosition.Left, -1920, 100, true)]
    [InlineData(PanelPosition.Left, -1919, 100, true)]
    [InlineData(PanelPosition.Left, -1918, 100, false)]
    [InlineData(PanelPosition.Right, -1881, 100, true)]
    [InlineData(PanelPosition.Right, -1882, 100, true)]
    [InlineData(PanelPosition.Right, -1883, 100, false)]
    [InlineData(PanelPosition.Top, -1900, 0, true)]
    [InlineData(PanelPosition.Top, -1900, 2, false)]
    [InlineData(PanelPosition.Bottom, -1900, 1079, true)]
    [InlineData(PanelPosition.Bottom, -1900, 1078, true)]
    [InlineData(PanelPosition.Bottom, -1900, 1077, false)]
    [InlineData(PanelPosition.Bottom, -1880, 1079, false)]
    [InlineData(PanelPosition.Left, -1921, 100, false)]
    public void Only_actual_edge_pixels_trigger_reveal(PanelPosition edge, int x, int y, bool expected)
    {
        var bar = Rectangle.FromLTRB(-1920, 0, -1880, 1080);
        Assert.Equal(expected, AutoHideEdgeTrigger.IsAtEdge(bar, new Point(x, y), edge));
    }

    [Fact]
    public void Empty_rect_cannot_reveal_a_bar()
        => Assert.False(AutoHideEdgeTrigger.IsAtEdge(Rectangle.Empty, Point.Empty, PanelPosition.Bottom));
}
