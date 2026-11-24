using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class AutoHideBlurMotionTests
{
    [Theory]
    [InlineData(false, false, false, 350)]
    [InlineData(false, true, true, 350)]
    [InlineData(true, false, true, 350)]
    [InlineData(true, true, false, 350)]
    [InlineData(true, true, true, 67)]
    public void Extra_screen_captures_are_limited_to_smooth_auto_hide_animation(
        bool autoHide, bool animating, bool enabled, int intervalMs)
    {
        Assert.Equal(intervalMs, AutoHideBlurMotion.CaptureIntervalMs(
            autoHide, animating, enabled));
    }

    [Theory]
    [InlineData(3, 350)]
    [InlineData(15, 67)]
    [InlineData(30, 33)]
    [InlineData(60, 17)]
    [InlineData(-1, 33)]
    [InlineData(120, 33)]
    public void Normal_bar_capture_rate_is_bounded_and_configurable(int fps, int intervalMs)
    {
        Assert.Equal(intervalMs, AutoHideBlurMotion.NormalCaptureIntervalMs(fps));
    }

    [Fact]
    public void Normal_bar_defaults_to_thirty_fps()
        => Assert.Equal(30, AutoHideBlurMotion.DefaultNormalFps);

    [Theory]
    [InlineData(-64.0, 64.0)]
    [InlineData(-32.0, 32.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(24.5, -24.5)]
    [InlineData(58.0, -58.0)]
    public void Bitmap_counter_translation_cancels_parent_slide(
        double parentOffset, double expected)
    {
        double counter = AutoHideBlurMotion.CounterTranslation(parentOffset);
        Assert.Equal(expected, counter, 5);
        // The bitmap's final physical desktop coordinate must remain
        // independent of WPF's auto-hide animation frame.
        const double windowOrigin = 1000.0;
        const double bitmapOrigin = -40.0;
        Assert.Equal(windowOrigin + bitmapOrigin,
            windowOrigin + parentOffset + bitmapOrigin + counter, 5);
    }

    [Fact]
    public void Invalid_transform_values_do_not_move_backdrop_to_invalid_coordinates()
    {
        Assert.Equal(0, AutoHideBlurMotion.CounterTranslation(double.NaN));
        Assert.Equal(0, AutoHideBlurMotion.CounterTranslation(double.PositiveInfinity));
        Assert.Equal(0, AutoHideBlurMotion.CounterTranslation(double.NegativeInfinity));
    }

    [Fact]
    public void Adaptive_capture_is_a_short_burst_not_a_permanent_high_rate()
    {
        Assert.True(AutoHideBlurMotion.IdleCaptureMs >
                    AutoHideBlurMotion.MovingCaptureMs * 4);
        // In ManagedShell's 150ms show / 300ms hide, this allows
        // about 2–5 frames instead of 20fps around the clock.
        Assert.InRange(1000.0 / AutoHideBlurMotion.MovingCaptureMs, 10, 20);
    }
}
