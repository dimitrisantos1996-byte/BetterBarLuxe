using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterBarApp.Services;

/// <summary>
/// Writes .lnk files directly through the shell's IShellLink, which
/// <see cref="ShortcutService"/>'s WScript.Shell route cannot do:
///
///   * <see cref="CreateForPidl"/> points a shortcut at a shell namespace item by its PIDL. That is
///     how a Store app or a Control Panel applet gets a working shortcut — those items have no file
///     path, and a PIDL shortcut keeps the real icon and name instead of showing explorer.exe's.
///   * <see cref="ReadTargetPath"/> resolves an existing shortcut's target, used to tell whether a
///     search result is already pinned.
///
/// Shell COM is apartment-threaded; every method here must be called from the STA UI thread.
/// </summary>
public static class ShellLink
{
    /// <summary>
    /// Creates <paramref name="linkPath"/> pointing at the shell item described by
    /// <paramref name="pidlBytes"/> (as captured by the search index). Returns false on any failure.
    /// </summary>
    public static bool CreateForPidl(byte[] pidlBytes, string linkPath)
    {
        if (pidlBytes.Length == 0) return false;

        IntPtr pidl = Marshal.AllocCoTaskMem(pidlBytes.Length);
        Marshal.Copy(pidlBytes, 0, pidl, pidlBytes.Length);
        object? com = null;
        try
        {
            com = new ShellLinkCoClass();
            ((IShellLinkW)com).SetIDList(pidl);
            ((IPersistFile)com).Save(linkPath, true);
            return true;
        }
        catch { return false; }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
            if (com != null) Marshal.FinalReleaseComObject(com);
        }
    }

    /// <summary>
    /// The file a .lnk points at, or null when it has no file target (a PIDL-only shortcut to a Store
    /// app) or cannot be read.
    /// </summary>
    public static string? ReadTargetPath(string linkPath) => ReadTargetPath(linkPath, false);

    // Request the shell's ordinary target, not just its raw stored spelling. This
    // does not launch the shortcut or invoke IShellLink.Resolve (which can prompt).
    public static string? ReadApplicationTarget(string linkPath)
    {
        var path = ReadTargetPath(linkPath, false, preferResolvedPath: true);
        if (!string.IsNullOrWhiteSpace(path)) return path;
        object? shell = null, shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            shell = Activator.CreateInstance(type);
            if (shell == null) return null;
            shortcut = ((dynamic)shell).CreateShortcut(linkPath);
            return (string?)((dynamic)shortcut!).TargetPath;
        }
        catch { return null; }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    // Argument-bearing links may identify a document, browser PWA or launcher instead
    // of the executable's ordinary app. Fail open for automatic shortcut hiding.
    public static string? ReadTargetPath(string linkPath, bool rejectArguments, bool preferResolvedPath = false)
    {
        object? com = null;
        try
        {
            com = new ShellLinkCoClass();
            ((IPersistFile)com).Load(linkPath, 0);
            if (rejectArguments)
            {
                var args = new StringBuilder(32768);
                ((IShellLinkW)com).GetArguments(args, args.Capacity);
                if (!string.IsNullOrWhiteSpace(args.ToString())) return null;
            }
            var sb = new StringBuilder(32768);
            // SLGP_RAWPATH (0x4): don't expand environment strings or resolve to the current install,
            // so the comparison is against exactly what was stored.
            ((IShellLinkW)com).GetPath(sb, sb.Capacity, IntPtr.Zero, preferResolvedPath ? 0u : 0x4u);
            if (preferResolvedPath && sb.Length == 0)
                ((IShellLinkW)com).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4);
            var path = sb.ToString();
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch { return null; }
        finally { if (com != null) Marshal.FinalReleaseComObject(com); }
    }

    /// <summary>
    /// A shortcut that runs <paramref name="uri"/> through Explorer — the only way to make a .lnk for
    /// a protocol target such as "ms-settings:display", which is not a file and has no PIDL.
    /// </summary>
    public static bool CreateForUri(string uri, string linkPath)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return false;
            dynamic shell    = Activator.CreateInstance(t)!;
            dynamic shortcut = shell.CreateShortcut(linkPath);
            shortcut.TargetPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            shortcut.Arguments  = uri;
            shortcut.Save();
            return true;
        }
        catch { return false; }
    }

    // ── interop ──────────────────────────────────────────────────────────────────

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    // Methods MUST stay in vtable order — the interface is called by slot, not by name.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
     Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch,
                     IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch,
                             out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
     Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName,
                  [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
