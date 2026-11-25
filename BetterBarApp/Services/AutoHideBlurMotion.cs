namespace BetterBarApp.Services;

/// <summary>Low-cost adaptive desktop capture policy: compensate transforms
/// every animation frame, but only take extra screenshots during auto-hide
/// motion. Visible normal bars can request a faster, user-selected cadence.</summary>
public static class AutoHideBlurMotion
{
    public const int IdleCaptureMs = 350;
    public const int MovingCaptureMs = 67;
    public const int DefaultNormalFps = 30;

    public static int NormalizeNormalFps(int fps) =>
        fps is 3 or 15 or 30 or 60 ? fps : DefaultNormalFps;

    public static int NormalCaptureIntervalMs(int fps) =>
        NormalizeNormalFps(fps) switch
        {
            3 => IdleCaptureMs,
            15 => MovingCaptureMs,
            60 => 17,
            _ => 33,
        };

    // Back off only after eight identical frames; resume the configured rate
    // immediately on a visible change. Never override a slower user-selected rate.
    public static int AdaptiveNormalIntervalMs(int fps, int unchangedFrames, bool enabled)
    {
        int normal = NormalCaptureIntervalMs(fps);
        return enabled && unchangedFrames >= 8 ? Math.Max(normal, 100) : normal;
    }

    public static int CaptureIntervalMs(bool autoHide, bool animating, bool smoothEnabled)
        => autoHide && animating && smoothEnabled
            ? MovingCaptureMs : IdleCaptureMs;

    /// <summary>The blurred image stays fixed in desktop coordinates while
    /// its parent OuterGrid slides along the auto-hide axis.</summary>
    public static double CounterTranslation(double parentOffsetDip)
        => double.IsFinite(parentOffsetDip) ? -parentOffsetDip : 0;
}
