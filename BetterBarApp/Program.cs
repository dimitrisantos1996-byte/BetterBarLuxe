using System;
using System.Linq;
using System.Threading;
using BetterBarApp.Services;
using Velopack;

namespace BetterBarApp;

/// <summary>
/// Explicit application entry point so the Velopack install / update / uninstall hooks run at the
/// very start of <c>Main</c> — before WPF initializes. On a hook invocation, <c>Run()</c> performs
/// its work and exits the process; on a normal launch it returns immediately and the WPF app starts.
/// (Selected via <c>&lt;StartupObject&gt;</c> in the .csproj so it supersedes the auto-generated
/// WPF entry point.)
/// </summary>
public static class Program
{
    // Per-user-session single-instance guard. Held for the whole process lifetime; the OS releases it
    // automatically when the process exits — including Velopack's update-restart, which exits the old
    // process before launching the new build, so there is no hand-off race.
    private static Mutex? _instanceMutex;
    private const string InstanceName = @"Local\BetterBarLuxe.SingleInstance.8116f400-a45e-44c1-811a";

    [STAThread]
    public static void Main(string[] args)
    {
        // The isolated, read-only Jump List helper is not a second BBL
        // instance and must not touch app settings, tray, updater or AppBars.
        if (args.Length >= 2 && args[0] == "--bbl-jump-list" &&
            args[1] is "--menu-window" or "--menu-shortcut")
        {
            Environment.ExitCode = Bbl.JumpListProbe.Program.Main(args[1..]);
            return;
        }

        // Velopack hooks (install/update/uninstall) run and exit here before WPF starts. They are NOT
        // subject to the single-instance guard below, because Run() exits the process on a hook invocation.
        VelopackApp.Build().Run();

        // A "Restart BetterBar" hand-off launches this copy while the outgoing one is still alive; block
        // until it has exited so the guard below sees a free mutex (and so its AppBar / taskbar teardown
        // finishes before ours starts). No-op on any other command line.
        RestartService.WaitForPredecessor(args);

        // Only one copy of BetterBar may run per user session. A second launch (double-click, autostart
        // firing twice, or `--setup` while it's already running) simply exits. We never Wait on the mutex,
        // so an abandoned mutex from a crashed instance can't throw — the name is just freed by the OS.
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceName, out bool createdNew);
        if (!createdNew) return;

        // "--setup" (or "/setup") forces the first-run setup wizard even when a configuration already
        // exists — completing it replaces the bottom bar on the primary monitor. Read here and handed to
        // App so it can decide before the normal boot sequence runs. (Requires BetterBar to not already be
        // running — see the single-instance guard above.)
        App.ForceSetupWizard = args.Any(a =>
            a.Equals("--setup", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/setup",  StringComparison.OrdinalIgnoreCase));

        AppPrefs.Load();
        if (AppPrefs.RenderingMode == BblRenderingMode.Software)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        var app = new App();
        app.InitializeComponent();
        app.Run();

        GC.KeepAlive(_instanceMutex);
    }
}
