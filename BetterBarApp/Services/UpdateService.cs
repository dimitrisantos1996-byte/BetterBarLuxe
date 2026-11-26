using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace BetterBarApp.Services;

public sealed record UpdateCheckResult(string? Version,string Message);

/// <summary>Single public GitHub Releases feed; no credentials in the app.
/// Portable development builds never participate in installed updates.</summary>
public static class UpdateService
{
    private const string RepoUrl = "https://github.com/dimitrisantos1996-byte/BetterBarLuxe";
    private const string LatestUrl = "https://api.github.com/repos/dimitrisantos1996-byte/BetterBarLuxe/releases/latest";
    private static readonly Lazy<UpdateManager?> Locator = new(() =>
    {
        try { return new UpdateManager(new GithubSource(RepoUrl,null,prerelease:false)); }
        catch { return null; }
    });
    private static UpdateManager? Manager => Locator.Value;
    private static readonly SemaphoreSlim Gate = new(1,1);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static volatile UpdateInfo? _pending;

    public static bool IsInstalled => Manager?.IsInstalled == true;
    public static string? CurrentVersion => Manager?.CurrentVersion?.ToString();

    private static VelopackAsset? PendingAsset
    {
        get
        {
            try { return _pending?.TargetFullRelease ?? (IsInstalled ? Manager?.UpdatePendingRestart : null); }
            catch { return null; }
        }
    }

    public static bool UpdateReady => PendingAsset != null;
    public static string? ReadyVersion => PendingAsset?.Version?.ToString();

    public static async Task<UpdateCheckResult> CheckAndDownloadAsync()
    {
        var mgr = Manager;
        if (mgr is not { IsInstalled: true })
            return new(null,"Updates require an installed copy of BBL.");
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (PendingAsset is { } ready)
                return new(ready.Version.ToString(),"Update ready.");
            // Distinguish no publicly accessible release (private or not yet
            // published) from a successful check reporting no newer version.
            using var request = new HttpRequestMessage(HttpMethod.Get,LatestUrl);
            request.Headers.UserAgent.ParseAdd("BetterBarLuxe/1.0");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(null,"No publicly accessible release yet. If the repository is private, download its installer from GitHub while signed in.");
            if (!response.IsSuccessStatusCode)
                return new(null,$"Update check unavailable (GitHub HTTP {(int)response.StatusCode}). Try again later.");
            var info = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info == null) return new(null,"You're on the latest version.");
            await mgr.DownloadUpdatesAsync(info).ConfigureAwait(false);
            _pending = info;
            return new(info.TargetFullRelease?.Version?.ToString(),"Update ready.");
        }
        catch (Exception ex)
        {
            return new(null,$"Could not check or download updates ({ex.GetType().Name}). Try again later.");
        }
        finally { Gate.Release(); }
    }

    /// <summary>Let the updater wait for a normal WPF shutdown, so AppBars,
    /// Explorer taskbar and preferences are restored/saved before replacement.</summary>
    public static bool ApplyAndRestart()
    {
        var mgr=Manager;
        var asset=PendingAsset;
        if (mgr==null || asset==null) return false;
        try { mgr.WaitExitThenApplyUpdates(asset,silent:false,restart:true); }
        catch { return false; }
        PanelManager.ShutdownAll();
        System.Windows.Application.Current.Shutdown();
        return true;
    }
}
