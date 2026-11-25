using System.Threading;
using System.Threading.Tasks;

namespace BetterBarApp.Services.Search;

/// <summary>
/// The full installed-application list behind the start menu's "All Applications" view, read from the
/// shell's AppsFolder (the same merged Win32 + Store listing Explorer shows) and cached process-wide
/// so opening the view is instant after the first crawl.
///
/// The list is presented A–Z rather than by category, because Windows has no application taxonomy to
/// group by: AppsFolder exposes only AppUserModelId, Name, Long display name and Tags — and "Tags"
/// holds the shortcut's target stem ("firefox", "chrome"), not a category. The one piece of real
/// grouping data, the Start Menu folder layout, is overwhelmingly vendor names ("GitHub, Inc",
/// "Node.js", "Devart") with many apps loose at the root, so it does not form a usable taxonomy
/// either. Windows' own All apps list is likewise flat A–Z.
/// </summary>
public static class AllApps
{
    private static readonly object _gate = new();
    private static Task<IReadOnlyList<SearchEntry>>? _load;

    /// <summary>
    /// The apps, ordered A–Z by display name. The first call starts the crawl; later calls await the
    /// same task. Never throws — a failed crawl yields an empty list.
    /// </summary>
    public static Task<IReadOnlyList<SearchEntry>> GetAsync()
    {
        lock (_gate) return _load ??= LoadAsync();
    }

    /// <summary>Starts the crawl in the background so the view is warm before it is first opened.</summary>
    public static void Warm() => _ = GetAsync();

    /// <summary>Drops the cache so the next request re-enumerates (an app was installed or removed).</summary>
    public static void Invalidate()
    {
        lock (_gate) _load = null;
    }

    private static async Task<IReadOnlyList<SearchEntry>> LoadAsync()
    {
        try
        {
            var apps = await SharedSearchData.EnumerateAsync(new AppsSource(), CancellationToken.None).ConfigureAwait(false);
            return apps.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch { return Array.Empty<SearchEntry>(); }
    }

    /// <summary>
    /// The heading an entry files under: its first letter, or "#" for anything starting with a digit
    /// or symbol — the same bucketing Windows' own A–Z list uses.
    /// </summary>
    public static string GroupKeyFor(SearchEntry entry)
    {
        var name = entry.DisplayName;
        if (string.IsNullOrEmpty(name)) return "#";
        char c = char.ToUpperInvariant(name[0]);
        return char.IsLetter(c) ? c.ToString() : "#";
    }
}
