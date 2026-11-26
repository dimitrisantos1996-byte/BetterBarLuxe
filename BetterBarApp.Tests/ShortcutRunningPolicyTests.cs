using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class ShortcutRunningPolicyTests
{
    [Theory]
    [InlineData(@"C:\Apps\Firefox\firefox.exe", true)]
    [InlineData(@"C:\Apps\Chrome\chrome.exe", true)]
    [InlineData(@"C:\Apps\Code.exe", true)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"C:\Windows\System32\ApplicationFrameHost.exe", false)]
    [InlineData(@"C:\Windows\System32\rundll32.exe", false)]
    [InlineData(@"C:\Docs\notes.txt", false)]
    [InlineData("code.exe", false)]
    [InlineData(null, false)]
    public void OnlyUnambiguousExecutablePathsAreMatched(string? path, bool expected)
        => Assert.Equal(expected, ShortcutRunningPolicy.NormalizeExecutable(path) != null);

    [Fact]
    public void ReorderingVisibleShortcutsPreservesHiddenSlots()
        => Assert.Equal(new[] { "C", "hidden", "A", "hidden2" },
            ShortcutRunningPolicy.MergeVisibleOrder(new[] { "A", "hidden", "C", "hidden2" },
                                                   new[] { "C", "A" }));

    [Fact]
    public void AllHiddenKeepsFullOrder()
        => Assert.Equal(new[] { "A", "B" },
            ShortcutRunningPolicy.MergeVisibleOrder(new[] { "A", "B" }, Array.Empty<string>()));

    [Fact]
    public void PreferenceRoundTripsIndependentlyOfPermanentHide()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string path = System.IO.Path.Combine(dir, "App.lnk");
            new IconSidecar { Name = "App", Hide = true, HideWhileRunning = true }.Save(path);
            var meta = IconSidecar.Read(path);
            Assert.True(meta.Hide);
            Assert.True(meta.HideWhileRunning);
            Assert.Equal("App", meta.Name);
            IconSidecar.SetHideWhileRunning(path, false);
            meta = IconSidecar.Read(path);
            Assert.True(meta.Hide);
            Assert.False(meta.HideWhileRunning);
            Assert.Equal("App", meta.Name);
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }
}
