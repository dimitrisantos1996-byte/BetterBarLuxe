using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class StartButtonSizingTests
{
    [Theory]
    [InlineData(48, 0, 10, 28, 10)]
    [InlineData(48, 16, 10, 16, 10)]
    [InlineData(48, 40, 10, 28, 10)]
    [InlineData(48, 40, 0, 40, 0)]
    [InlineData(48, 0, 100, 12, 18)]
    [InlineData(8, 20, 10, 8, 0)]
    [InlineData(0, 20, 10, 0, 0)]
    public void Icon_size_obeys_bar_thickness_margin_and_explicit_width(
        double span, int requested, int margin, double expectedSize, double expectedMargin)
    {
        var result = StartButtonControl.ResolveIconSize(span, requested, margin);
        Assert.Equal(expectedSize, result.Size);
        Assert.Equal(expectedMargin, result.Margin);
    }

    [Theory]
    [InlineData(true, 48, 28, 3, 3)]
    [InlineData(true, 48, 28, -4, -4)]
    [InlineData(true, 48, 28, 100, 10)]
    [InlineData(true, 48, 28, -100, -10)]
    [InlineData(true, 48, 48, 4, 0)]
    [InlineData(false, 48, 28, 5, 0)]
    public void Horizontal_offset_stays_inside_vertical_bar(
        bool vertical, double span, double buttonSize, int offset, double expected)
        => Assert.Equal(expected, StartButtonControl.ResolveHorizontalOffset(vertical, span, buttonSize, offset));

    [Fact]
    public void Horizontal_offset_survives_clone_and_defaults_to_zero()
    {
        var clone = Assert.IsType<StartButtonItem>(SettingsService.CloneItem(
            new StartButtonItem { VerticalHorizontalOffset = -3 }));
        Assert.Equal(-3, clone.VerticalHorizontalOffset);
        Assert.Equal(0, System.Text.Json.JsonSerializer.Deserialize<StartButtonItem>("{}")!.VerticalHorizontalOffset);
    }

    [Fact]
    public void Button_width_is_persisted_independently_of_menu_row_size()
    {
        var item = new StartButtonItem { ButtonIconWidth = 19, IconSize = 42 };
        var clone = Assert.IsType<StartButtonItem>(SettingsService.CloneItem(item));
        Assert.Equal(19, clone.ButtonIconWidth);
        Assert.Equal(42, clone.IconSize);
        Assert.Equal(0, System.Text.Json.JsonSerializer.Deserialize<StartButtonItem>("{}")!.ButtonIconWidth);
    }
}
