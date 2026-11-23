using System.IO;
using BetterBarApp.Services.Search;

namespace BetterBarApp.Services;

/// <summary>
/// Pinning for a start button's quick-launch folder: turning a search result into a shortcut in that
/// folder, spotting results that are already pinned (so "Pin" can be hidden for them), and removing a
/// pin again.
///
/// Shortcuts are named after the thing they point at — "Firefox.lnk", never Windows' "Firefox -
/// Shortcut.lnk" — because the name is what the launcher shows as the label.
/// </summary>
public static class QuickLaunchPins
{
    /// <summary>The pinned file backing <paramref name="entry"/> in <paramref name="dir"/>, or null.</summary>
    public static string? Find(string? dir, SearchEntry entry)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        string[] files;
        try { files = Directory.GetFiles(dir); } catch { return null; }
        files = files.Where(f => !IconSidecar.IsSidecar(f)).ToArray();

        var target = FilePathOf(entry);

        // A pin of a real file is most reliably found by its target; fall back to the label, which is
        // all we have for Store apps and settings pages.
        foreach (var f in files)
        {
            if (target != null && PathsEqual(f, target)) return f;
            if (string.Equals(Path.GetFileNameWithoutExtension(f), entry.DisplayName,
                              StringComparison.OrdinalIgnoreCase))
                return f;
        }

        if (target == null) return null;
        foreach (var f in files.Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
            if (ShellLink.ReadTargetPath(f) is { } t && PathsEqual(t, target)) return f;

        return null;
    }

    public static bool IsPinned(string? dir, SearchEntry entry) => Find(dir, entry) != null;

    /// <summary>
    /// Adds <paramref name="entry"/> to <paramref name="dir"/> as a shortcut. Returns the new file's
    /// path, or null if it could not be created.
    /// </summary>
    public static string? Pin(string? dir, SearchEntry entry)
    {
        if (string.IsNullOrWhiteSpace(dir)) return null;
        try { Directory.CreateDirectory(dir); } catch { return null; }

        // A real file on disk — the normal case for documents, executables and Start-menu shortcuts.
        if (FilePathOf(entry) is { } file) return PinFile(dir, file);

        var name = SafeName(entry.DisplayName);
        if (name.Length == 0) return null;
        var linkPath = UniqueLink(dir, name);

        // A shell namespace item (Store app, Control Panel applet) has no path; point the shortcut at
        // its PIDL so Windows still resolves the right icon and target.
        if (entry.LaunchVia == LaunchKind.ShellItem)
        {
            byte[] pidl;
            try { pidl = Convert.FromBase64String(entry.LaunchTarget); } catch { return null; }
            return ShellLink.CreateForPidl(pidl, linkPath) ? linkPath : null;
        }

        // Everything else that is shell-executable but not a file: an "ms-settings:" style URI.
        return ShellLink.CreateForUri(entry.LaunchTarget, linkPath) ? linkPath : null;
    }

    /// <summary>
    /// Adds a plain file to <paramref name="dir"/>: a .lnk source is copied, anything else gets a new
    /// shortcut named after it (no extension, no "Shortcut" suffix). Returns the new path, or null.
    /// </summary>
    public static string? PinFile(string? dir, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(sourcePath)) return null;
        try
        {
            Directory.CreateDirectory(dir);
            var name = SafeName(Path.GetFileNameWithoutExtension(sourcePath));
            if (name.Length == 0) return null;
            var linkPath = UniqueLink(dir, name);

            if (sourcePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                if (PathsEqual(sourcePath, linkPath)) return linkPath;   // already in the folder
                File.Copy(sourcePath, linkPath, overwrite: false);
                return linkPath;
            }

            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            dynamic shell    = Activator.CreateInstance(t)!;
            dynamic shortcut = shell.CreateShortcut(linkPath);
            shortcut.TargetPath       = sourcePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(sourcePath) ?? "";
            shortcut.Save();
            return linkPath;
        }
        catch { return null; }
    }

    /// <summary>Removes a pinned shortcut (and its .bbr sidecar). Returns true if it is gone.</summary>
    public static bool Unpin(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            var sidecar = IconSidecar.PathFor(path);
            if (File.Exists(sidecar)) File.Delete(sidecar);
            return true;
        }
        catch { return false; }
    }

    /// <summary>The entry's target as a real file path, or null when it isn't file-backed.</summary>
    public static string? FilePathOf(SearchEntry entry)
    {
        if (entry.LaunchVia != LaunchKind.ShellExecute) return null;
        try { return File.Exists(entry.LaunchTarget) ? entry.LaunchTarget : null; }
        catch { return null; }
    }

    // "<dir>\<name>.lnk", with " (2)", " (3)" … if that name is taken on disk.
    private static string UniqueLink(string dir, string name)
    {
        var candidate = Path.Combine(dir, name + ".lnk");
        for (int n = 2; File.Exists(candidate); n++)
            candidate = Path.Combine(dir, $"{name} ({n}).lnk");
        return candidate;
    }

    private static string SafeName(string name)
    {
        var cleaned = new string(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
        return cleaned.Trim().TrimEnd('.');   // trailing dots are legal here but not on disk
    }

    private static bool PathsEqual(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }
}
