using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class ScreenAssignmentTests
{
    private static ScreenService.ScreenInfo[] Monitors() => new[]
    {
        new ScreenService.ScreenInfo(0,"A",true,new Rectangle(0,0,3840,2160)),
        new ScreenService.ScreenInfo(1,"B",false,new Rectangle(3329,2160,1920,1080))
    };

    [Fact]
    public void DefaultMappingDoesNotChange()
    {
        Assert.Equal(Monitors(),ScreenService.ResolveAssignments(Monitors(),Array.Empty<ScreenAssignment>()).ToArray());
    }

    [Fact]
    public void SwapPreservesSlotNumbersAndNames()
    {
        var result=ScreenService.ResolveAssignments(Monitors(),new[]
        {
            new ScreenAssignment(0,"Desk","B"),new ScreenAssignment(1,"Main","A")
        });
        Assert.Equal("B",result[0].DeviceName);
        Assert.Equal("Desk",result[0].Label);
        Assert.False(result[0].IsPrimary);
        Assert.Equal("A",result[1].DeviceName);
        Assert.True(result[1].IsPrimary);
    }

    [Fact]
    public void DisconnectedExplicitSlotIsNotStolen()
    {
        var result=ScreenService.ResolveAssignments(new[]{Monitors()[0]},new[]
        {
            new ScreenAssignment(0,"Desk","B"),new ScreenAssignment(1,"Main","A")
        });
        Assert.Single(result);
        Assert.Equal(1,result[0].Number);
    }
}