using BetterBarApp.Services;
using Color = System.Windows.Media.Color;
using Xunit;

namespace BetterBarApp.Tests;

/// <summary>Blur is now applied to captured desktop pixels with an actual
/// WPF Gaussian BlurEffect; no DWM/black native rectangle is involved.</summary>
public class PanelBlurModelTests
{
    [Theory]
    [InlineData(false, false, 35, 100)]
    [InlineData(false, true, 35, 100)]
    [InlineData(true, false, 35, 35)]
    [InlineData(true, true, 35, 100)]
    [InlineData(true, false, 150, 100)]
    public void Backdrop_modes_use_saved_opacity_only_for_transparency(bool enabled, bool blur, int saved, int expected)
        => Assert.Equal(expected, PanelBackdropService.EffectiveOpacity(enabled, blur, saved));

    [Theory]
    [InlineData(false, 100, false)]
    [InlineData(false, 50, true)]
    [InlineData(true, 100, true)]
    [InlineData(true, 50, true)]
    public void Legacy_active_effects_remain_enabled(bool blur, int opacity, bool expected)
        => Assert.Equal(expected, PanelBackdropService.LegacyBackdropEnabled(blur, opacity));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(25, 7.5)]
    [InlineData(50, 15)]
    [InlineData(75, 22.5)]
    [InlineData(100, 30)]
    public void Blur_strength_controls_actual_radius(int strength, double radius)
    {
        Assert.Equal(radius, PanelBackdropService.BlurRadius(strength), 5);
    }

    [Fact]
    public void Blur_radius_clamps_out_of_range_values()
    {
        Assert.Equal(0, PanelBackdropService.BlurRadius(-100));
        Assert.Equal(30, PanelBackdropService.BlurRadius(300));
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(30, 100, 77)]
    [InlineData(60, 100, 153)]
    [InlineData(100, 100, 255)]
    [InlineData(60, 50, 77)]
    [InlineData(60, 0, 0)]
    public void Background_tint_percent_is_independent_of_blur_radius(
        int tintStrength, int backgroundOpacity, byte expectedAlpha)
    {
        var background = Color.FromArgb(255, 0x30, 0x70, 0xA0);
        var overlay = PanelBackdropService.BlurTint(
            background, tintStrength, backgroundOpacity);
        Assert.Equal(expectedAlpha, overlay.A);
        Assert.Equal(background.R, overlay.R);
        Assert.Equal(background.G, overlay.G);
        Assert.Equal(background.B, overlay.B);
        Assert.Equal(22.5, PanelBackdropService.BlurRadius(75));
    }

    [Fact]
    public void Background_tint_preserves_source_alpha_and_clamps_slider()
    {
        var background = Color.FromArgb(128, 20, 80, 160);
        Assert.Equal((byte)128,
            PanelBackdropService.BlurTint(background, 140, 150).A);
        Assert.Equal((byte)0,
            PanelBackdropService.BlurTint(background, -10, 100).A);
    }

    [Fact]
    public void Pure_black_failed_capture_is_rejected()
    {
        var pixels = new byte[64 * 32 * 4];
        Assert.True(PanelBackdropCapture.LooksLikeFailedBlackCapture(pixels, 64, 32, 256));
    }

    [Fact]
    public void Real_dark_desktop_with_visible_detail_is_not_rejected()
    {
        var pixels = new byte[64 * 32 * 4];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
            {
                int offset = y * 256 + x * 4;
                pixels[offset] = (byte)(x < 32 ? 2 : 65);
                pixels[offset + 1] = (byte)(x < 32 ? 2 : 40);
                pixels[offset + 2] = (byte)(x < 32 ? 2 : 30);
                pixels[offset + 3] = 255;
            }
        Assert.False(PanelBackdropCapture.LooksLikeFailedBlackCapture(pixels, 64, 32, 256));
    }

    [Fact]
    public void Desktop_capture_ignores_undefined_GDI_alpha_bytes()
    {
        // Identical RGB with two different high bytes must display identically.
        byte[] pixels = [20, 40, 80, 0, 20, 40, 80, 255];
        var image = PanelBackdropCapture.CreateOpaqueDesktopBitmap(pixels, 2, 1, 8);
        Assert.Equal(System.Windows.Media.PixelFormats.Bgr32, image.Format);
        Assert.True(image.IsFrozen);
    }

    [Fact]
    public void Invalid_or_short_capture_buffers_are_rejected()
    {
        Assert.True(PanelBackdropCapture.LooksLikeFailedBlackCapture([], 10, 10, 40));
        Assert.True(PanelBackdropCapture.LooksLikeFailedBlackCapture([10], 0, 10, 40));
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Real_blur_is_independent_of_auto_hide(bool enabled, bool autoHide)
    {
        // Old implementation blocked auto-hide completely, which left the
        // user's vertically docked first-monitor bar unblurred.
        Assert.Equal(enabled,
            PanelBackdropService.ShouldUseBlur(enabled, autoHide));
    }

}
