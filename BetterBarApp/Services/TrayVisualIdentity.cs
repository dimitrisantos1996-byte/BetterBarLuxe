namespace BetterBarApp.Services;

/// <summary>
/// Decide whether a new system-tray snapshot needs a visual-tree rebuild.
/// Titles, bitmap sources and icon metadata can change while the same Button
/// and hover target stay alive; only membership/order/owner replacement
/// requires a structural rebuild.
/// </summary>
public static class TrayVisualIdentity
{
    public static bool SameSlots<T>(
        IReadOnlyList<T> previous, IReadOnlyList<T> current,
        Func<T, string> identifier, Func<T, object?> owner)
    {
        if (previous.Count != current.Count) return false;
        for (int i = 0; i < current.Count; i++)
            if (!string.Equals(identifier(previous[i]), identifier(current[i]),
                    StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(owner(previous[i]), owner(current[i])))
                return false;
        return true;
    }
}
