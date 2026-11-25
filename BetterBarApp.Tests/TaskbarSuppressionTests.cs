using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class TaskbarSuppressionTests
{
    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Shell_SecondaryTrayWnd")]
    public void Native_taskbars_are_recognized_only_for_the_current_shell(string className)
    {
        Assert.True(TaskbarHider.IsNativeTaskbar(className, 100, 100, 200));
        // Explorer can restart; the old process no longer owns a native target.
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 100, 300, 200));
        Assert.True(TaskbarHider.IsNativeTaskbar(className, 300, 300, 200));
        // BBL's own notification area must never be hidden by this verifier.
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 200, 100, 200));
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 200, 200, 200));
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 0, 0, 200));
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 100, 0, 200));
    }

    [Theory]
    [InlineData("TrayNotifyWnd")]
    [InlineData("Progman")]
    [InlineData("CabinetWClass")]
    [InlineData("")]
    public void Other_Explorer_windows_are_never_taskbar_targets(string className)
    {
        Assert.False(TaskbarHider.IsNativeTaskbar(className, 100, 100, 200));
    }
}
