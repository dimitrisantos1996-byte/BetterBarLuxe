using BetterBarApp.Services;
using Color = System.Windows.Media.Color;
using Colors = System.Windows.Media.Colors;
using Xunit;

namespace BetterBarApp.Tests;

public class IconTintTests
{
    [Fact]
    public void Monochrome_makes_visible_pixels_one_colour_without_changing_alpha()
    {
        var pixels = new byte[] { 250, 30, 70, 92, 5, 120, 220, 255 };
        IconTintService.TintPixelsBgra32(pixels,
            Color.FromRgb(0x22, 0x66, 0xAA), IconTintMode.Monochrome, 100);

        Assert.Equal(new byte[] { 0xAA, 0x66, 0x22, 92,
                                  0xAA, 0x66, 0x22, 255 }, pixels);
    }

    [Fact]
    public void Fully_transparent_pixels_are_left_untouched()
    {
        byte[] pixels = [22, 44, 66, 0, 70, 90, 120, 255];
        IconTintService.TintPixelsBgra32(pixels,
            Colors.Magenta, IconTintMode.Monochrome, 100);
        Assert.Equal(new byte[] { 22, 44, 66, 0 }, pixels.Take(4));
        Assert.Equal(255, pixels[7]);
    }

    [Theory]
    [InlineData(IconTintMode.Tint)]
    [InlineData(IconTintMode.Monochrome)]
    public void Zero_intensity_is_pixel_identical(IconTintMode mode)
    {
        byte[] original = [5, 30, 250, 192, 30, 200, 75, 64];
        byte[] processed = (byte[])original.Clone();
        IconTintService.TintPixelsBgra32(processed, Colors.Cyan, mode, 0);
        Assert.Equal(original, processed);
    }

    [Fact]
    public void Tint_preserves_shading_between_bright_and_dark_pixels()
    {
        byte[] pixels = [255, 255, 255, 255, 0, 0, 0, 255];
        IconTintService.TintPixelsBgra32(pixels,
            Color.FromRgb(200, 100, 40), IconTintMode.Tint, 100);
        Assert.Equal(new byte[] { 40, 100, 200, 255 }, pixels.Take(4));
        Assert.True(pixels[4] < pixels[0]);
        Assert.True(pixels[5] < pixels[1]);
        Assert.True(pixels[6] < pixels[2]);
        Assert.Equal(255, pixels[7]);
    }

    [Fact]
    public void Half_strength_blends_source_and_target_instead_of_replacing()
    {
        byte[] pixels = [255, 0, 0, 200]; // blue, with partial transparency
        IconTintService.TintPixelsBgra32(pixels,
            Colors.Red, IconTintMode.Monochrome, 50);
        Assert.Equal(new byte[] { 128, 0, 128, 200 }, pixels);
    }

    [Fact]
    public void Intensity_is_clamped_and_does_not_overflow_rgb()
    {
        byte[] pixels = [255, 255, 255, 1];
        IconTintService.TintPixelsBgra32(pixels,
            Colors.Black, IconTintMode.Monochrome, 250);
        Assert.Equal(new byte[] { 0, 0, 0, 1 }, pixels);
    }
}
