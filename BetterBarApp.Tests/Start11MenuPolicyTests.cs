using System.Drawing;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class Start11MenuPolicyTests
{
    [Theory]
    [InlineData(PanelPosition.Left,0,0,40,1080,40,300)]
    [InlineData(PanelPosition.Right,1880,0,40,1080,1480,300)]
    [InlineData(PanelPosition.Top,0,0,1920,40,100,40)]
    [InlineData(PanelPosition.Bottom,0,1040,1920,40,100,640)]
    public void AnchorsToEachBarEdge(PanelPosition edge,int x,int y,int w,int h,int expectedX,int expectedY)
    {
        var button = new Rectangle(100,300,40,40);
        Assert.Equal(new Point(expectedX,expectedY),Start11MenuPolicy.Position(new Size(400,400),button,
            new Rectangle(x,y,w,h),new Rectangle(0,0,1920,1080),edge));
    }

    [Fact]
    public void ClampsNegativeMonitorCoordinatesAndOversizeWithoutResizing()
    {
        Assert.Equal(new Point(-1920,-200),Start11MenuPolicy.Position(new Size(2200,1400),
            new Rectangle(-1910,-190,40,40),new Rectangle(-1920,-200,40,1080),
            new Rectangle(-1920,-200,1920,1080),PanelPosition.Left));
    }

    [Theory]
    [InlineData("Shell_TrayWnd", @"C:\Program Files\Stardock\Start11\Start11.exe",0x80000000u)]
    [InlineData("CabinetWClass", @"C:\Program Files\Stardock\Start11\Start11.exe",0x80000000u)]
    [InlineData("Start11Menu", @"C:\Program Files\Other\Other.exe",0x80000000u)]
    [InlineData("Start11Menu", @"C:\Program Files\Stardock\Start11\Start11Config.exe",0x80000000u)]
    [InlineData("Start11Menu", @"C:\Program Files\Stardock\Start11\Start11.exe",0x40000000u)]
    public void RejectsUnrelatedOrGenericWindows(string cls,string exe,uint style) =>
        Assert.False(Start11MenuPolicy.Eligible(cls,exe,style,new Rectangle(0,0,400,500)));

    [Fact]
    public void AllowsDistinctiveStart11PopupForExplicitCalibration() =>
        Assert.True(Start11MenuPolicy.Eligible("ExampleStart11Menu",@"C:\Program Files\Stardock\Start11\Start11.exe",
            0x80000000u,new Rectangle(0,0,400,500)));
}
