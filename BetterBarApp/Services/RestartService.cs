using System.Diagnostics;
using System.IO;
using System.Windows;

namespace BetterBarApp.Services;

/// <summary>
/// "Restart BetterBar": launches a fresh copy of the running executable, then shuts this one down.
///
/// The successor is started with <c>--restart-wait &lt;pid&gt;</c> so it blocks on the outgoing process
/// before <see cref="Program.Main"/>'s single-instance guard runs — otherwise it would find this
/// instance's mutex still held and quietly exit. Waiting for a full exit (rather than releasing the
/// mutex early) also keeps the hand-off ordered: this process unregisters its AppBars, restores the
/// Explorer taskbar and saves settings in <c>App.OnExit</c> before the new one boots and re-does all three.
/// </summary>
public static class RestartService
{
    /// <summary>The hand-off argument the successor is launched with; consumed by <see cref="Program.Main"/>.</summary>
    public const string WaitArg = "--restart-wait";

    /// <summary>How long a successor waits for its predecessor before booting anyway.</summary>
    private const int HandoffTimeoutMs = 15_000;

    /// <summary>
    /// Spawns the replacement instance, then shuts this one down. If the spawn fails we stay running —
    /// a failed restart must not leave the user with no bar and no way back into Settings.
    /// </summary>
    public static void Restart()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return;

        try
        {
            Process.Start(new ProcessStartInfo(exe)
            {
                Arguments        = $"{WaitArg} {Environment.ProcessId}",
                UseShellExecute  = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
            });
        }
        catch
        {
            return;
        }

        PanelManager.ShutdownAll();   // unregister AppBars / free reserved space
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Honours a <c>--restart-wait &lt;pid&gt;</c> hand-off: blocks until that process has exited, or the
    /// timeout elapses. No-op on any other command line. Never throws.
    /// </summary>
    public static void WaitForPredecessor(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals(WaitArg, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out int pid)) return;

        try
        {
            using var predecessor = Process.GetProcessById(pid);   // throws once it's already gone
            // Guard against PID reuse: only ever wait on another copy of this same executable.
            if (predecessor.ProcessName == Path.GetFileNameWithoutExtension(Environment.ProcessPath))
                predecessor.WaitForExit(HandoffTimeoutMs);
        }
        catch
        {
            // Already exited, or not inspectable — nothing to wait for.
        }
    }
}
