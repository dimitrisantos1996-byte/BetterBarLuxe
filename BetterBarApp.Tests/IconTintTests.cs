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
    [Fact]
    public void Smart_tint_preserves_white_but_recolours_saturated_and_dark_pixels()
    {
        byte[] pixels =
        [
            255, 255, 255, 230, // pure white highlight, preserve RGB and alpha
            210, 210, 210, 255, // near-white neutral, partially retain
            40, 100, 240, 255,  // orange/blue saturated, tint normally
            50, 50, 50, 140,    // dark neutral, tint normally
        ];
        byte[] original = (byte[])pixels.Clone();
        IconTintService.TintPixelsBgra32(pixels,
            Color.FromRgb(0x80, 0x20, 0x90), IconTintMode.SmartTint, 100);

        Assert.Equal(new byte[] { 255, 255, 255, 230 }, pixels.Take(4));
        Assert.Equal(original[7], pixels[7]);
        Assert.Equal(original[11], pixels[11]);
        Assert.Equal(original[15], pixels[15]);
        Assert.NotEqual(original.Skip(4).Take(3), pixels.Skip(4).Take(3));
        Assert.NotEqual(original.Skip(8).Take(3), pixels.Skip(8).Take(3));
        Assert.NotEqual(original.Skip(12).Take(3), pixels.Skip(12).Take(3));
    }

    [Fact]
    public void Smart_tint_keeps_a_near_white_highlight_nearly_identical()
    {
        byte[] pixels = [245, 247, 249, 255]; // B G R, nearly white
        byte[] source = (byte[])pixels.Clone();
        IconTintService.TintPixelsBgra32(pixels,
            Colors.Purple, IconTintMode.SmartTint, 100);
        for (int i = 0; i < 3; i++)
            Assert.InRange(Math.Abs(pixels[i] - source[i]), 0, 5);
    }

    [Fact]
    public void Smart_tint_preserves_transparent_pixels_and_zero_intensity()
    {
        byte[] pixels = [255, 255, 255, 0, 40, 60, 100, 128];
        byte[] copy = (byte[])pixels.Clone();
        IconTintService.TintPixelsBgra32(pixels, Colors.Lime,
            IconTintMode.SmartTint, 0);
        Assert.Equal(copy, pixels);
        IconTintService.TintPixelsBgra32(pixels, Colors.Lime,
            IconTintMode.SmartTint, 100);
        Assert.Equal(copy.Take(4), pixels.Take(4));
        Assert.Equal(128, pixels[7]);
    }

    [Theory]
    [InlineData(255, 255, 255, 1)]
    [InlineData(245, 245, 245, 1)]
    [InlineData(255, 120, 120, 0)]
    [InlineData(100, 100, 100, 0)]
    [InlineData(200, 190, 200, 0)]
    public void Smart_white_recognition_is_saturation_aware(
        int red, int green, int blue, int expectedWhite)
    {
        double retention = IconTintService.WhiteRetention(red, green, blue);
        if (expectedWhite == 1) Assert.InRange(retention, 0.9, 1);
        else Assert.Equal(0, retention);
    }

}
