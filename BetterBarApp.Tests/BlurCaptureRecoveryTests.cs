using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

/// <summary>Blur must recover from transitory Windows compositor failures
/// without asking the user to toggle settings or restart the taskbar.</summary>
public class BlurCaptureRecoveryTests
{
    [Fact]
    public void First_three_invalid_frames_do_not_interrupt_live_capture()
    {
        var policy = new BlurCaptureRecoveryPolicy();
        for (int i = 1; i < BlurCaptureRecoveryPolicy.FailureThreshold; i++)
        {
            Assert.False(policy.OnLiveFrameFailed(1_000));
            Assert.Equal(i, policy.ConsecutiveFailures);
            Assert.Equal(0, policy.RecoveryAttempts);
        }
    }

    [Fact]
    public void Fourth_invalid_frame_schedules_a_recovery_instead_of_giving_up_forever()
    {
        var policy = new BlurCaptureRecoveryPolicy();
        for (int i = 0; i < 3; i++) policy.OnLiveFrameFailed(1_000);
        Assert.True(policy.OnLiveFrameFailed(1_000));
        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.Equal(1, policy.RecoveryAttempts);
        Assert.Equal(3_000, policy.NextRetryAtMs);
        Assert.False(policy.CanRetry(2_999));
        Assert.True(policy.CanRetry(3_000));
    }

    [Theory]
    [InlineData(1, 2000)]
    [InlineData(2, 4000)]
    [InlineData(3, 8000)]
    [InlineData(4, 16000)]
    [InlineData(5, 30000)]
    [InlineData(10, 30000)]
    public void Failure_backoff_is_bounded(int failures, int expectedDelay)
    {
        Assert.Equal(expectedDelay,
            BlurCaptureRecoveryPolicy.BackoffMilliseconds(failures));
    }

    [Fact]
    public void Exclusion_retries_continue_even_after_many_failures()
    {
        var policy = new BlurCaptureRecoveryPolicy();
        long now = 1000;
        for (int i = 0; i < 12; i++)
        {
            Assert.True(policy.CanRetry(now));
            policy.OnExclusionFailed(now);
            Assert.False(policy.CanRetry(now));
            now = policy.NextRetryAtMs;
        }
        Assert.True(policy.CanRetry(now));
        Assert.Equal(12, policy.RecoveryAttempts);
    }

    [Fact]
    public void Successful_live_capture_resets_backoff_and_failure_count()
    {
        var policy = new BlurCaptureRecoveryPolicy();
        for (int i = 0; i < 4; i++) policy.OnLiveFrameFailed(100);
        Assert.False(policy.CanRetry(100));
        policy.OnExclusionSucceeded();
        Assert.True(policy.CanRetry(100));
        policy.OnLiveFrameFailed(100);
        policy.OnLiveFrameSucceeded();
        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.Equal(0, policy.RecoveryAttempts);
        Assert.True(policy.CanRetry(100));
    }

    [Theory]
    [InlineData(1000, 0, false, true, true)]
    [InlineData(1000, 900, true, true, false)]
    [InlineData(3000, 1000, true, true, true)]
    [InlineData(1000, 900, true, false, true)]
    public void Watchdog_retries_missing_stale_or_static_frames_but_not_healthy_live_frames(
        long now, long lastGood, bool hasFrame, bool live, bool expected)
    {
        Assert.Equal(expected, BlurCaptureRecoveryPolicy.NeedsHealthCapture(now, lastGood, hasFrame, live));
    }

    [Fact]
    public void New_blur_session_resets_failed_capture_state()
    {
        var policy = new BlurCaptureRecoveryPolicy();
        policy.OnExclusionFailed(10_000);
        Assert.False(policy.CanRetry(10_000));
        policy.Reset();
        Assert.Equal(0, policy.RecoveryAttempts);
        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.Equal(0, policy.NextRetryAtMs);
        Assert.True(policy.CanRetry(10_000));
    }
}
