namespace BetterBarApp.Services.Search;

/// <summary>Coalesce concurrent source crawls and reuse identical entry objects across buttons.
/// Config, ranking and frecency remain private to each button. Weak results do not root
/// large indexes once all consumers have released them. Explicit refresh still crawls.</summary>
internal static class SharedSearchData
{
    private sealed class Slot
    {
        public WeakReference<IReadOnlyList<SearchEntry>>? Last;
        public Task<IReadOnlyList<SearchEntry>>? Pending;
        public long LastCompleted;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Slot> Slots = new(StringComparer.Ordinal);

    private static string? Key(ISearchSource source) => source switch
    {
        AppsSource => "apps",
        SettingsSource => "settings",
        FileSource files => "file:" + files.SharedKey,
        QuickLaunchSource quick => "quick:" + System.Text.Json.JsonSerializer.Serialize(
            quick.WatchRoots.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)),
        _ => null,
    };

    public static Task<IReadOnlyList<SearchEntry>> EnumerateAsync(ISearchSource source, CancellationToken ct, bool reuseRecent = false)
    {
        var key = Key(source);
        if (key == null) return source.EnumerateAsync(ct);
        Task<IReadOnlyList<SearchEntry>> pending;
        lock (Gate)
        {
            foreach (var dead in Slots.Where(pair => pair.Value.Pending == null &&
                         (pair.Value.Last == null || !pair.Value.Last.TryGetTarget(out _))).Select(pair => pair.Key).ToArray())
                Slots.Remove(dead);
            if (!Slots.TryGetValue(key, out var slot)) Slots[key] = slot = new Slot();
            if (reuseRecent && slot.Pending == null &&
                Environment.TickCount64 - slot.LastCompleted < 5000 &&
                slot.Last != null && slot.Last.TryGetTarget(out var recent))
                return Task.FromResult(recent);
            // Task.Run ensures the assignment happens under Gate before completion can clear it.
            pending = slot.Pending ??= Task.Run(() => LoadAsync(source, slot));
        }
        return pending.WaitAsync(ct);
    }

    private static async Task<IReadOnlyList<SearchEntry>> LoadAsync(ISearchSource source, Slot slot)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var fresh = await source.EnumerateAsync(timeout.Token).ConfigureAwait(false);
            if (source is AppsSource)
                fresh = fresh.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
            lock (Gate)
            {
                slot.LastCompleted = Environment.TickCount64;
                if (slot.Last != null && slot.Last.TryGetTarget(out var old) &&
                    SameEntries(old, fresh)) return old;
                slot.Last = new WeakReference<IReadOnlyList<SearchEntry>>(fresh);
                return fresh;
            }
        }
        finally { lock (Gate) slot.Pending = null; }
    }

    internal static bool SameEntries(IReadOnlyList<SearchEntry> a, IReadOnlyList<SearchEntry> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i]; var y = b[i];
            if (x.Id != y.Id || x.SourceId != y.SourceId || x.DisplayName != y.DisplayName ||
                x.Kind != y.Kind || x.LaunchTarget != y.LaunchTarget || x.LaunchVia != y.LaunchVia ||
                !x.Keywords.SequenceEqual(y.Keywords)) return false;
        }
        return true;
    }
}
