using System.IO;
using BetterBarApp.Models;

namespace BetterBarApp.Services;

/// <summary>
/// Every Launcher and Start Button shows the contents of a "quick launch" folder. Items ship with
/// nothing configured, so one is allocated here — <c>%AppData%\BetterBar\QuickLaunch\&lt;item id&gt;</c>
/// — created on disk and written back to the item. The user can still re-point <c>SourceDirectory</c>
/// anywhere; we only ever fill in a blank one.
///
/// The folder is keyed by the item's own <c>Id</c>, so two Launchers on the same bar get separate
/// folders, and a cloned item gets a fresh empty one instead of inheriting the original's shortcuts.
/// (A bar definition placed on several monitors shares ONE item instance, so those legitimately
/// share a folder — they are the same widget, shown twice.)
/// </summary>
public static class QuickLaunchFolders
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterBarLuxe", "QuickLaunch");

    /// <summary>The parent of every allocated per-item folder.</summary>
    public static string RootPath => Root;

    /// <summary>True when the path is one of our allocated folders (rather than a user-picked one).</summary>
    public static bool IsManaged(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return Path.GetFullPath(path).StartsWith(Root, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }   // malformed path — certainly not ours
    }

    /// <summary>
    /// Gives the item a usable source folder: allocates the per-item default when none is configured,
    /// and makes sure the folder exists on disk. Returns true when the item's stored setting changed,
    /// so the caller knows to persist.
    /// </summary>
    public static bool Ensure(BarItem item) => item switch
    {
        LauncherItem l    => Ensure(l.Id, l.SourceDirectory, v => l.SourceDirectory = v),
        StartButtonItem s => Ensure(s.Id, s.SourceDirectory, v => s.SourceDirectory = v),
        _                 => false,
    };

    private static bool Ensure(Guid id, string current, Action<string> set)
    {
        bool changed = false;
        if (string.IsNullOrWhiteSpace(current))
        {
            current = Path.Combine(Root, id.ToString("N"));
            set(current);
            changed = true;
        }

        // Only ever create OUR folders. A user-picked folder that has gone missing (unplugged drive,
        // offline share) is left exactly as configured so it works again when it comes back — silently
        // re-pointing it would lose the user's choice over a temporary outage.
        if (IsManaged(current) && !Directory.Exists(current))
        {
            try { Directory.CreateDirectory(current); } catch { }
        }
        return changed;
    }

    /// <summary>
    /// Fills in the folder for every Launcher / Start Button in the loaded configuration, persisting
    /// once if anything was assigned. Called at startup, after settings load.
    /// </summary>
    public static void EnsureAll()
    {
        bool changed = false;
        foreach (var def in PanelManager.Definitions)
            foreach (var item in def.Items)
                changed |= Ensure(item);
        if (changed) SettingsService.Save();
    }

    /// <summary>
    /// Re-identifies a freshly cloned item so it becomes its own instance: a new <c>Id</c>, and — if
    /// the original used an allocated folder — its own empty folder rather than a second view of the
    /// original's shortcuts. A clone of a user-pointed item keeps that folder, because an explicitly
    /// chosen path is part of the settings being copied.
    /// </summary>
    public static void ResetForClone(BarItem item)
    {
        switch (item)
        {
            case LauncherItem l:
                l.Id = Guid.NewGuid();
                if (IsManaged(l.SourceDirectory)) l.SourceDirectory = string.Empty;
                break;
            case StartButtonItem s:
                // The Id also keys this button's private search index and recency store, so a clone
                // must take a new one either way — otherwise both buttons share one engine.
                s.Id = Guid.NewGuid();
                if (IsManaged(s.SourceDirectory)) s.SourceDirectory = string.Empty;
                break;
            default:
                return;
        }
        Ensure(item);
    }
}
