using System.Drawing;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class QuickSettingsPolicyTests
{
    [Theory]
    [InlineData(PanelPosition.Left,0,0,40,1080,40,150)]
    [InlineData(PanelPosition.Right,1880,0,40,1080,1580,150)]
    [InlineData(PanelPosition.Top,0,0,1920,40,650,40)]
    [InlineData(PanelPosition.Bottom,0,1040,1920,40,650,640)]
    public void PositionsBesideBarAndCentresAlongButton(PanelPosition edge,int x,int y,int w,int h,int expectedX,int expectedY)
    {
        Assert.Equal(new Point(expectedX,expectedY),QuickSettingsPolicy.Position(new Size(300,400),
            new Rectangle(780,330,40,40),new Rectangle(x,y,w,h),new Rectangle(0,0,1920,1080),edge));
    }

    [Fact]
    public void ClampsToNegativeMonitorCoordinates()
    {
        Assert.Equal(new Point(-1920,-200),QuickSettingsPolicy.Position(new Size(600,500),
            new Rectangle(-1910,-190,30,30),new Rectangle(-1920,-200,1920,40),
            new Rectangle(-1920,-200,1920,1080),PanelPosition.Bottom));
    }

    [Fact]
    public void FitsCapturedOversizeHostToSecondaryDisplay()
    {
        var size = QuickSettingsPolicy.FitSize(new Size(768,2064),new Size(1920,1024),192,144,true);
        Assert.Equal(new Size(576,1024),size);
        Assert.Equal(new Point(4528,2160),QuickSettingsPolicy.Position(size,
            new Rectangle(4794,3188,44,41),new Rectangle(3329,3184,1920,56),
            new Rectangle(3329,2160,1920,1024),PanelPosition.Bottom));
    }

    [Fact]
    public void ReturningToPrimaryRestoresKnownNativeHostSize()
    {
        Assert.Equal(new Size(768,2064),QuickSettingsPolicy.FitHostSize("ControlCenterWindow",
            new Size(576,1024),new Size(3840,2160),144,192,true,new Size(768,2064),true));
    }

    [Fact]
    public void ReturningToPrimaryWithoutReferenceExpandsCompactedHost()
    {
        Assert.Equal(new Size(768,2160),QuickSettingsPolicy.FitHostSize("ControlCenterWindow",
            new Size(576,1024),new Size(3840,2160),144,192,true,Size.Empty,true));
        Assert.Equal(new Size(576,1024),QuickSettingsPolicy.FitHostSize("ControlCenterWindow",
            new Size(768,2064),new Size(1920,1024),192,144,true,Size.Empty,false));
    }

    [Fact]
    public void LegacyFlyoutDoesNotGetFullHeightExpansion()
    {
        Assert.Equal(new Size(400,600),QuickSettingsPolicy.FitHostSize("Windows.UI.Core.CoreWindow",
            new Size(400,600),new Size(3840,2160),192,192,false,Size.Empty,true));
    }

    [Fact]
    public void PrimarySizeUnchangedWhenAlreadyFits()
    {
        Assert.Equal(new Size(768,2064),QuickSettingsPolicy.FitSize(new Size(768,2064),new Size(3840,2160),192,192,false));
    }

    [Theory]
    [InlineData("ControlCenterWindow",@"C:\Windows\System32\ShellHost.exe",true)]
    [InlineData("ControlCenterWindow",@"C:\Windows\SystemApps\Example\ShellHost.exe",true)]
    [InlineData("Windows.UI.Core.CoreWindow",@"C:\Windows\SystemApps\Microsoft.Windows.ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe",true)]
    [InlineData("ControlCenterWindow",@"C:\Other\ShellHost.exe",false)]
    [InlineData("ControlCenterWindow",@"C:\Windows\SystemApps\..\Other\ShellHost.exe",false)]
    [InlineData("DV2ControlHost",@"C:\Windows\Explorer.exe",false)]
    [InlineData("Shell_TrayWnd",@"C:\Windows\System32\ShellHost.exe",false)]
    [InlineData("Windows.UI.Core.CoreWindow",@"C:\Windows\System32\ShellHost.exe",false)]
    public void RequiresRecognisedClassAndSystemHost(string cls,string exe,bool expected) =>
        Assert.Equal(expected,QuickSettingsPolicy.Eligible(cls,exe,new Rectangle(0,0,500,600),@"C:\Windows"));
}
