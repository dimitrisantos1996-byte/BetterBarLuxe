namespace BetterBarApp.Services;

/// <summary>Stable grouping using ManagedShell's application category, never a window title.
/// Missing identities remain individual windows.</summary>
internal static class TaskGrouping
{
    public static List<List<T>> Partition<T>(IEnumerable<T> ordered, Func<T,string?> category, bool enabled)
    {
        var result = new List<List<T>>();
        var groups = new Dictionary<string,List<T>>(StringComparer.OrdinalIgnoreCase);
        foreach (var window in ordered)
        {
            string? key = enabled ? category(window) : null;
            if (string.IsNullOrWhiteSpace(key))
            {
                result.Add(new List<T> { window });
                continue;
            }
            if (!groups.TryGetValue(key, out var group))
            {
                group = new List<T>();
                groups.Add(key, group);
                result.Add(group);
            }
            group.Add(window);
        }
        return result;
    }
}
