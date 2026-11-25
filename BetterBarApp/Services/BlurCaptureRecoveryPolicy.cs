namespace BetterBarApp.Services;

/// <summary>
/// A transient failed screen grab is not a terminal failure of background blur.
/// Back off when Windows temporarily refuses capture (sleep, DPI/monitor changes,
/// appbar movement), then reattempt with bounded cost. Pure logic so the
/// recovery schedule is covered by tests independent of the Windows compositor.
/// </summary>
public sealed class BlurCaptureRecoveryPolicy
{
    public const int FailureThreshold = 4;
    public int ConsecutiveFailures { get; private set; }
    public int RecoveryAttempts { get; private set; }
    public long NextRetryAtMs { get; private set; }

    /// <summary>True if live mode should be temporarily suspended.</summary>
    public bool OnLiveFrameFailed(long nowMs)
    {
        ConsecutiveFailures++;
        if (ConsecutiveFailures < FailureThreshold)
            return false;
        ScheduleRetry(nowMs);
        ConsecutiveFailures = 0;
        return true;
    }

    /// <summary>Windows declined to exclude the taskbar from screen capture.</summary>
    public void OnExclusionFailed(long nowMs) => ScheduleRetry(nowMs);

    /// <summary>Exclusion succeeded; live-frame failures start a fresh count.</summary>
    public void OnExclusionSucceeded()
    {
        ConsecutiveFailures = 0;
        NextRetryAtMs = 0;
    }

    public void OnLiveFrameSucceeded()
    {
        ConsecutiveFailures = 0;
        RecoveryAttempts = 0;
        NextRetryAtMs = 0;
    }

    public bool CanRetry(long nowMs) => nowMs >= NextRetryAtMs;

    public static bool NeedsHealthCapture(long nowMs, long lastGoodFrameMs,
        bool hasFrame, bool liveExcluded)
    {
        // A retained static snapshot still needs periodic recovery attempts;
        // a healthy live session need not run extra screen grabs.
        return !hasFrame || !liveExcluded ||
               nowMs - lastGoodFrameMs >= 2000;
    }

    public void Reset()
    {
        ConsecutiveFailures = 0;
        RecoveryAttempts = 0;
        NextRetryAtMs = 0;
    }

    private void ScheduleRetry(long nowMs)
    {
        RecoveryAttempts++;
        NextRetryAtMs = nowMs + BackoffMilliseconds(RecoveryAttempts);
    }

    public static int BackoffMilliseconds(int attempt)
    {
        // 2s, 4s, 8s, 16s, 30s, then 30s. A dropped GPU/desktop can recover
        // later without restarting BBL, but failures cannot spin on the CPU.
        int shift = Math.Clamp(attempt - 1, 0, 4);
        return Math.Min(30_000, 2_000 << shift);
    }
}
