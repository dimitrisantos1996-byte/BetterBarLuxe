namespace BetterBarApp.Services;

public sealed record ScreenAssignment(int Number, string Name, string DeviceName);

/// <summary>
/// Assigns layout-based numbers by default, with optional user-defined mappings, so panels can
/// be targeted by "Screen 1", "Screen 2", … instead of opaque device names.
///
/// Numbering rule (computed at launch via <see cref="Detect"/>): the primary
/// screen is intentionally excluded; the remaining screens are ordered top-to-
/// bottom, then left-to-right. Screens whose tops are within <see cref="RowTolerance"/>
/// pixels are treated as the same row (so tiny vertical misalignments don't flip
/// the order), and the leftmost wins within a row. Numbered from 1.
/// </summary>
public static class ScreenService
{
    /// <summary>Tops within this many pixels count as the same row/height.</summary>
    private const int RowTolerance = 10;

    public sealed record ScreenInfo(
        int Number, string DeviceName, bool IsPrimary, System.Drawing.Rectangle Bounds)
    {
        /// <summary>Selector / overlay label: "Primary" or "Screen N".</summary>
        public string? CustomName { get; init; }
        public string Label => string.IsNullOrWhiteSpace(CustomName) ? DefaultLabel(Number) : CustomName;
    }

    private static List<ScreenInfo> _screens = new();
    public static IReadOnlyList<ScreenInfo> AvailableMonitors { get; private set; } = Array.Empty<ScreenInfo>();
    public static string DefaultLabel(int number) => number == 0 ? "Primary" : $"Screen {number}";

    /// <summary>Primary first (unnumbered), then the numbered screens in order.</summary>
    public static IReadOnlyList<ScreenInfo> Screens => _screens;

    /// <summary>Re-reads the connected monitors and (re)assigns numbers.</summary>
    public static void Detect()
    {
        var all = System.Windows.Forms.Screen.AllScreens;
        var result = new List<ScreenInfo>();

        foreach (var s in all.Where(s => s.Primary))
            result.Add(new ScreenInfo(0, s.DeviceName, true, s.Bounds));

        // Group non-primary screens into rows: walking top-to-bottom, a screen
        // joins the current row while its top stays within RowTolerance of the
        // row's anchor (the topmost screen in that row); otherwise it starts a
        // new row. Then order by (row, left) and number from 1.
        var rowed = new List<(System.Windows.Forms.Screen Screen, int Row)>();
        int row = 0;
        int? anchorTop = null;
        foreach (var s in all.Where(s => !s.Primary).OrderBy(s => s.Bounds.Top))
        {
            if (anchorTop is null)
                anchorTop = s.Bounds.Top;
            else if (s.Bounds.Top - anchorTop.Value > RowTolerance)
            {
                row++;
                anchorTop = s.Bounds.Top;
            }
            rowed.Add((s, row));
        }

        int n = 1;
        foreach (var (s, _) in rowed.OrderBy(x => x.Row).ThenBy(x => x.Screen.Bounds.Left))
            result.Add(new ScreenInfo(n++, s.DeviceName, false, s.Bounds));

        AvailableMonitors = result;
        _screens = ResolveAssignments(result, AppPrefs.ScreenAssignments).ToList();
    }

    /// <summary>Explicit slots remain reserved when their display disconnects.</summary>
    internal static IReadOnlyList<ScreenInfo> ResolveAssignments(
        IReadOnlyList<ScreenInfo> available, IReadOnlyList<ScreenAssignment> assignments)
    {
        if (assignments.Count == 0) return available.ToArray();
        var slots = new HashSet<int>();
        var devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<ScreenInfo>();
        foreach (var a in assignments.OrderBy(a=>a.Number))
        {
            if (a.Number < 0 || string.IsNullOrWhiteSpace(a.DeviceName) ||
                slots.Contains(a.Number) || devices.Contains(a.DeviceName)) continue;
            slots.Add(a.Number);
            devices.Add(a.DeviceName);
            var match = available.FirstOrDefault(m=>string.Equals(m.DeviceName,a.DeviceName,StringComparison.OrdinalIgnoreCase));
            if (match != null) resolved.Add(match with { Number=a.Number, CustomName=a.Name });
        }
        foreach (var monitor in available)
        {
            if (!devices.Add(monitor.DeviceName)) continue;
            int number=monitor.Number;
            if (slots.Contains(number)) { number=0; while (slots.Contains(number)) number++; }
            slots.Add(number);
            resolved.Add(monitor with { Number=number });
        }
        return resolved.OrderBy(m=>m.Number).ToArray();
    }

    public static IReadOnlyList<ScreenAssignment> EditableAssignments()
    {
        var entries=AppPrefs.ScreenAssignments.GroupBy(a=>a.Number).ToDictionary(g=>g.Key,g=>g.First());
        foreach (var screen in Screens)
            entries[screen.Number]=new ScreenAssignment(screen.Number,screen.Label,screen.DeviceName);
        return entries.Values.OrderBy(a=>a.Number).ToArray();
    }

    public static void ApplyAssignments(IReadOnlyList<ScreenAssignment> assignments)
    {
        var before=Screens.ToDictionary(s=>s.Number,s=>s.DeviceName);
        AppPrefs.ScreenAssignments=assignments.ToList();
        AppPrefs.Save();
        Detect();
        var after=Screens.ToDictionary(s=>s.Number,s=>s.DeviceName);
        var changed=before.Keys.Concat(after.Keys).Distinct()
            .Where(n=>!string.Equals(before.GetValueOrDefault(n),after.GetValueOrDefault(n),StringComparison.OrdinalIgnoreCase))
            .ToHashSet();
        PanelManager.RefreshScreenAssignments(changed);
    }

    /// <summary>
    /// The screen for a logical number (0 = default primary slot), or
    /// null if that slot's assigned display isn't present.
    /// </summary>
    public static ScreenInfo? ForNumber(int number) =>
        _screens.FirstOrDefault(s => s.Number == number);

    /// <summary>Migration helper: maps an old device name (empty = primary) to a number.</summary>
    public static int NumberForDevice(string? deviceName)
    {
        if (string.IsNullOrEmpty(deviceName)) return 0;
        return _screens.FirstOrDefault(s => s.DeviceName == deviceName)?.Number ?? 0;
    }
}
