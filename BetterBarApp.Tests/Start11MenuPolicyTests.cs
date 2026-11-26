using System.Drawing;
using System.IO;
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

    [Theory]
    [InlineData(1080,984)]
    [InlineData(2256,952)]
    public void AcceptsOwnerCapturedDv2ControlHostFingerprint(int y,int height)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Explorer.EXE");
        Assert.True(Start11MenuPolicy.Eligible("DV2ControlHost",explorer,0x94000001u,
            new Rectangle(0,y,1686,height),0x00080088u,true));
    }

    [Fact]
    public void Dv2ControlHostRejectsWrongProcessOrMissingFingerprint()
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Explorer.EXE");
        var bounds = new Rectangle(0,1080,1686,984);
        Assert.False(Start11MenuPolicy.Eligible("DV2ControlHost",explorer,0x94000001u,bounds,0x00080088u,false));
        Assert.False(Start11MenuPolicy.Eligible("DV2ControlHost",explorer,0x84000001u,bounds,0x00080088u,true));
        Assert.False(Start11MenuPolicy.Eligible("DV2ControlHost",explorer,0x94000001u,bounds,0x00000088u,true));
        Assert.False(Start11MenuPolicy.Eligible("DV2ControlHost",@"C:\Other\Explorer.EXE",0x94000001u,bounds,0x00080088u,true));
        Assert.False(Start11MenuPolicy.Eligible("DV2ControlHostOther",explorer,0x94000001u,bounds,0x00080088u,true));
        Assert.False(Start11MenuPolicy.Eligible("Shell_TrayWnd",explorer,0x94000001u,bounds,0x00080088u,true));
    }

    [Theory]
    [InlineData("secondary","primary","primary","secondary")]
    [InlineData("disconnected","secondary","primary","secondary")]
    [InlineData(null,"disconnected","primary","primary")]
    [InlineData(null,"disconnected","disconnected","primary")]
    public void KeyboardAnchorPrefersActiveMonitorThenMenuThenCursor(string? active,string? menu,string? cursor,string? expected)
    {
        Assert.Equal(expected,Start11MenuPolicy.ChooseDevice(new[] { "primary","secondary" },active,menu,cursor));
    }

    [Theory]
    [InlineData(true,false,true,true)]
    [InlineData(false,false,true,false)]
    [InlineData(true,true,true,false)]
    [InlineData(true,false,false,false)]
    public void ShowOnlyOpeningNeverMovesAfterForegroundLeaves(bool show,bool wasForeground,bool same,bool expected)
    {
        Assert.Equal(expected,Start11MenuPolicy.CanUseShowEvent(show,wasForeground,same));
    }

    [Fact]
    public void ReconstructsHiddenVerticalBarOnConfiguredScreen()
    {
        Assert.Equal(new Rectangle(0,0,80,2160),Start11MenuPolicy.DockedBar(
            new Rectangle(-79,0,80,2160),new Rectangle(0,0,3840,2160),PanelPosition.Left));
        Assert.Equal(new Rectangle(3329,3184,1920,56),Start11MenuPolicy.DockedBar(
            new Rectangle(3329,3238,1920,56),new Rectangle(3329,2160,1920,1080),PanelPosition.Bottom));
    }

    [Fact]
    public void AllowsDistinctiveStart11PopupForExplicitCalibration() =>
        Assert.True(Start11MenuPolicy.Eligible("ExampleStart11Menu",@"C:\Program Files\Stardock\Start11\Start11.exe",
            0x80000000u,new Rectangle(0,0,400,500)));
}
