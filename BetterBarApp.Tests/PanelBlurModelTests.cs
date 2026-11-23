using BetterBarApp.Services;
using Color = System.Windows.Media.Color;
using Xunit;

namespace BetterBarApp.Tests;

/// <summary>The native Windows blur radius is not settable through the accent
/// API; the slider controls a translucent theme overlay above the blur.</summary>
public class PanelBlurModelTests
{
    [Theory]
    [InlineData(0, 217)]
    [InlineData(50, 119)]
    [InlineData(75, 69)]
    [InlineData(100, 20)]
    public void Blur_visibility_slider_changes_only_tint_alpha(int visibility, int alpha)
    {
        var theme = Color.FromArgb(255, 0x30, 0x70, 0xA0);
        var overlay = PanelBackdropService.BlurOverlay(theme, visibility);
        Assert.Equal((byte)alpha, overlay.A);
        Assert.Equal(theme.R, overlay.R);
        Assert.Equal(theme.G, overlay.G);
        Assert.Equal(theme.B, overlay.B);
    }

    [Fact]
    public void Blur_overlay_preserves_preexisting_theme_transparency()
    {
        var theme = Color.FromArgb(128, 24, 34, 44);
        var overlay = PanelBackdropService.BlurOverlay(theme, 100);
        Assert.Equal(10, overlay.A);
        Assert.Equal(theme.R, overlay.R);
    }

    [Fact]
    public void Blur_visibility_outside_range_is_clamped()
    {
        var theme = Color.FromArgb(255, 100, 150, 200);
        Assert.Equal(PanelBackdropService.BlurOverlay(theme, 0).A,
            PanelBackdropService.BlurOverlay(theme, -50).A);
        Assert.Equal(PanelBackdropService.BlurOverlay(theme, 100).A,
            PanelBackdropService.BlurOverlay(theme, 120).A);
    }
}
