using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterBarApp.Services;

/// <summary>Conservative app-level executable identity; unknown or shared hosts stay visible.</summary>
public static class ShortcutRunningPolicy
{
    public static string? NormalizeExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(path) ||
                !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name is "applicationframehost.exe" or "runtimebroker.exe" or "wwahost.exe"
                or "msedgewebview2.exe" or "explorer.exe" or "rundll32.exe" or "dllhost.exe"
                or "svchost.exe" or "cmd.exe" or "powershell.exe" or "pwsh.exe"
                or "wscript.exe" or "cscript.exe" or "conhost.exe" or "mshta.exe"
                or "dotnet.exe" or "java.exe" or "javaw.exe" or "python.exe" or "pythonw.exe")
                return null;
            return Path.GetFullPath(path);
        }
        catch { return null; }
    }

    public static string? ResolveShortcut(string path, string? overrideExecutable = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideExecutable)) return NormalizeExecutable(overrideExecutable);
        if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return ExpandShortPath(NormalizeExecutable(ShellLink.ReadApplicationTarget(path)));
        return ExpandShortPath(NormalizeExecutable(path));
    }

    // Shell links sometimes store 8.3 paths, unlike QueryFullProcessImageName.
    // Only ask the filesystem for short-looking paths during shortcut resolution.
    private static string? ExpandShortPath(string? path)
    {
        if (path == null || !path.Contains('~')) return path;
        try
        {
            var buffer = new StringBuilder(32768);
            uint length = GetLongPathName(path, buffer, (uint)buffer.Capacity);
            return length > 0 && length < (uint)buffer.Capacity
                ? NormalizeExecutable(buffer.ToString()) ?? path : path;
        }
        catch { return path; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint capacity);

    // Reordering visible icons must not discard hidden shortcuts or their original slots.
    public static List<string> MergeVisibleOrder(IReadOnlyList<string> all, IReadOnlyList<string> visible)
    {
        var set = new HashSet<string>(visible, StringComparer.OrdinalIgnoreCase);
        int next = 0;
        return all.Select(path => set.Contains(path) ? visible[next++] : path).ToList();
    }
}
