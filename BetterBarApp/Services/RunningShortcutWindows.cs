using ManagedShell.WindowsTasks;

namespace BetterBarApp.Services;

/// <summary>Reuses the membership actually selected by each Running Apps widget.
/// All calls run on the WPF UI thread. No additional window hooks or timers.
/// Executable paths are resolved lazily and cached only for live widget windows.</summary>
internal static class RunningShortcutWindows
{
    private sealed record Membership(int Monitor, IReadOnlyList<ApplicationWindow> Windows);
    private static readonly Dictionary<object, Membership> Members = [];
    private static readonly Dictionary<ApplicationWindow, string?> Paths = [];
    public static event Action? Changed;

    public static void Publish(object owner, int monitor, IReadOnlyList<ApplicationWindow> windows)
    {
        if (windows.Count == 0) { Remove(owner); return; }
        Members[owner] = new(monitor, windows);
        Prune();
        Changed?.Invoke();
    }

    public static void Remove(object owner)
    {
        if (!Members.Remove(owner)) return;
        Prune();
        Changed?.Invoke();
    }

    private static void Prune()
    {
        if (Paths.Count == 0) return;
        var live = Members.Values.SelectMany(m => m.Windows).ToHashSet();
        foreach (var window in Paths.Keys.Where(w => !live.Contains(w)).ToArray())
            Paths.Remove(window);
    }

    public static HashSet<string> GetPaths(int monitor)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var window in Members.Values.Where(m => m.Monitor == monitor).SelectMany(m => m.Windows))
        {
            if (!Paths.TryGetValue(window, out var path))
            {
                path = TaskIconService.TryResolveExecutablePathForMatching(window.Handle);
                Paths[window] = path;
            }
            if (path != null) paths.Add(path);
        }
        return paths;
    }
}
