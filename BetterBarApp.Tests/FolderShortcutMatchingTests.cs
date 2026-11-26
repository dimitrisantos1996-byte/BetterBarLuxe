using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class FolderShortcutMatchingTests
{
    [Fact]
    public void RealFolderLinkWithArgumentsMatchesItsApplication()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            string link = Path.Combine(directory, "Renamed shortcut.lnk");
            string executable = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            Exception? error = null;
            var thread = new Thread(() =>
            {
                object? shell = null, shortcut = null;
                try
                {
                    shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
                    shortcut = ((dynamic)shell!).CreateShortcut(link);
                    ((dynamic)shortcut!).TargetPath = executable;
                    ((dynamic)shortcut!).Arguments = "/A";
                    ((dynamic)shortcut!).Save();
                    Assert.True(File.Exists(link));
                    Assert.Equal(executable, ShortcutRunningPolicy.ResolveShortcut(link), ignoreCase: true);
                }
                catch (Exception ex) { error = ex; }
                finally
                {
                    if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
                    if (shell != null) Marshal.FinalReleaseComObject(shell);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ExplicitMatchIsStoredSeparatelyFromLinkAndCanBeReset()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            string link = Path.Combine(directory, "Launcher.lnk");
            File.WriteAllText(link, "unchanged");
            string exe = @"C:\Apps\Actual.exe";
            Assert.True(IconSidecar.SetRunningExecutable(link, exe));
            var meta = IconSidecar.Read(link);
            Assert.True(meta.HideWhileRunning);
            Assert.Equal(exe, ShortcutRunningPolicy.ResolveShortcut(link, meta.RunningExecutable));
            Assert.Equal("unchanged", File.ReadAllText(link));
            Assert.True(IconSidecar.SetRunningExecutable(link, null));
            Assert.Null(IconSidecar.Read(link).RunningExecutable);
        }
        finally { Directory.Delete(directory, true); }
    }
}
