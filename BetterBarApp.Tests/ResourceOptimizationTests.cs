using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class ResourceOptimizationTests
{
    [Theory]
    [InlineData(1920, 960)]
    [InlineData(1081, 541)]
    [InlineData(1, 1)]
    public void Reduced_capture_preserves_odd_edges(int physical, int expected)
    {
        Assert.Equal(expected, PanelBackdropCapture.CaptureDimension(physical, true));
        Assert.Equal(physical, PanelBackdropCapture.CaptureDimension(physical, false));
    }

    [Fact]
    public void Downsample_averages_rgb_and_ignores_alpha()
    {
        byte[] pixels = [0, 20, 40, 0, 20, 40, 60, 255, 40, 60, 80, 0, 60, 80, 100, 255];
        Assert.Equal(new byte[] {30, 50, 70, 255}, PanelBackdropCapture.Downsample(pixels, 2, 2, 8));
    }

    [Fact]
    public void Downsample_keeps_last_odd_pixel()
    {
        byte[] pixels = [0, 0, 0, 0, 20, 20, 20, 0, 99, 98, 97, 0];
        Assert.Equal(new byte[] {10, 10, 10, 255, 99, 98, 97, 255},
            PanelBackdropCapture.Downsample(pixels, 3, 1, 12));
    }
}
