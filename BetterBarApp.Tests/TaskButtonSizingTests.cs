using BetterBarApp.Controls;
using Xunit;

namespace BetterBarApp.Tests;

public class TaskButtonSizingTests
{
    [Theory]
    [InlineData(0,0)]
    [InlineData(1,44)]
    [InlineData(3,130)]
    public void Natural_stack_length_tracks_visible_count(int count,double expected)
        => Assert.Equal(expected,TaskButtonSizing.NaturalLength(count,40,3,2),6);

    [Theory]
    [InlineData(1,44)]
    [InlineData(3,130)]
    [InlineData(10,100)]
    [InlineData(10,5)]
    [InlineData(20,0)]
    public void Vertical_stack_never_exceeds_granted_space(int count,double available)
    {
        var fit=TaskButtonSizing.Fit(count,40,3,2,available);
        Assert.InRange(fit.Button,0,40);
        Assert.True(TaskButtonSizing.NaturalLength(count,fit.Button,fit.Gap,fit.Padding)<=available+0.00001);
    }

    [Fact]
    public void Buttons_recover_their_configured_size_when_space_returns()
    {
        Assert.True(TaskButtonSizing.Fit(8,40,3,2,150).Button<40);
        Assert.Equal(40,TaskButtonSizing.Fit(2,40,3,2,150).Button,6);
    }
}
