using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

/// <summary>Task-button artwork should never upscale a 16px task-switcher
/// bitmap if the existing launcher-quality Shell icon is available.</summary>
public class TaskIconQualityTests
{
    [Theory]
    [InlineData(16, 1, 64)]
    [InlineData(16, 2, 64)]
    [InlineData(24, 2, 96)]
    [InlineData(32, 2, 128)]
    [InlineData(64, 2.5, 128)]
    [InlineData(4, 1, 64)]
    public void Preferred_shell_icon_respects_dpi_with_a_crisp_minimum(
        double logicalSize, double dpiScale, int expected)
    {
        Assert.Equal(expected, TaskIconService.PreferredPixels(logicalSize, dpiScale));
    }

    [Theory]
    [InlineData(0, 64, 64, true)]
    [InlineData(16, 16, 64, true)]
    [InlineData(32, 32, 64, true)]
    [InlineData(64, 64, 64, false)]
    [InlineData(128, 128, 64, false)]
    [InlineData(48, 64, 64, true)]
    public void Upgrade_only_when_source_raster_has_insufficient_pixels(
        int width, int height, int requested, bool expected)
    {
        Assert.Equal(expected, TaskIconService.HasInsufficientPixels(
            width, height, requested));
    }

    [Theory]
    [InlineData("C:\\Windows\\System32\\ApplicationFrameHost.exe", true)]
    [InlineData("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", true)]
    [InlineData("C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe", true)]
    [InlineData("C:\\Program Files\\Mozilla Firefox\\firefox.exe", true)]
    [InlineData("C:\\Windows\\System32\\RuntimeBroker.exe", true)]
    [InlineData("C:\\Program Files\\SevenZip\\7zFM.exe", false)]
    [InlineData("C:\\Windows\\explorer.exe", false)]
    public void Generic_hosts_and_browsers_keep_window_specific_icons(
        string executable, bool expected)
    {
        Assert.Equal(expected, TaskIconService.IsGenericHost(executable));
    }

    [Fact]
    public void Invalid_dpi_or_size_uses_safe_minimum()
    {
        Assert.Equal(64, TaskIconService.PreferredPixels(0, 1));
        Assert.Equal(64, TaskIconService.PreferredPixels(32, 0));
        Assert.Equal(64, TaskIconService.PreferredPixels(double.PositiveInfinity, 1));
    }
}
