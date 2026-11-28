using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using BetterBarApp.Models;
using BetterBarApp.Windows;
using Windows.Media.Control;

namespace BetterBarApp.Services;

/// <summary>Optional, click-only native handoff. No hooks, browser debugging,
/// injected scripts, simulated keys or persistent processes. Ambiguity falls
/// back to the BBL media session player.</summary>
internal static class MediaIntegrations
{
    internal enum Provider { Unknown, Spotify, Xenon, Chrome, Edge, Firefox, Brave, Vlc }
    internal static string LastStatus { get; private set; }="No native integration attempted yet.";
    private static bool _busy;

    internal static Provider Identify(string? source)
    {
        string id=(source??"").Trim().ToLowerInvariant();
        if(id.Length==0) return Provider.Unknown;
        string file=Path.GetFileNameWithoutExtension(id);
        // Match known source IDs or executable paths, not arbitrary substrings.
        if(id=="spotify" || file=="spotify" || id.StartsWith("spotifyab.spotifymusic_",StringComparison.Ordinal)) return Provider.Spotify;
        if(id=="xenon" || file=="xenon") return Provider.Xenon;
        if(id=="chrome" || file=="chrome" || id.StartsWith("chrome.",StringComparison.Ordinal)) return Provider.Chrome;
        if(id=="msedge" || file=="msedge" || id.StartsWith("microsoft.microsoftedge_",StringComparison.Ordinal) || id.StartsWith("msedge.",StringComparison.Ordinal)) return Provider.Edge;
        if(id=="firefox" || file=="firefox" || id.StartsWith("mozilla.firefox_",StringComparison.Ordinal) || id.StartsWith("firefox.",StringComparison.Ordinal)) return Provider.Firefox;
        if(id=="brave" || file=="brave" || id.StartsWith("brave.",StringComparison.Ordinal)) return Provider.Brave;
        if(id=="vlc" || file=="vlc") return Provider.Vlc;
        return Provider.Unknown;
    }
    private static bool Enabled(Provider p) => p switch
    {
        Provider.Spotify=>AppPrefs.SpotifyMediaIntegration, Provider.Xenon=>AppPrefs.XenonMediaIntegration,
        Provider.Chrome=>AppPrefs.ChromeMediaIntegration, Provider.Edge=>AppPrefs.EdgeMediaIntegration,
        Provider.Firefox=>AppPrefs.FirefoxMediaIntegration, Provider.Brave=>AppPrefs.BraveMediaIntegration,_=>false
    };
    private static string? ProcessName(Provider p) => p switch
    {
        Provider.Spotify=>"Spotify",Provider.Xenon=>"xenon",Provider.Chrome=>"chrome",Provider.Edge=>"msedge",
        Provider.Firefox=>"firefox",Provider.Brave=>"brave",Provider.Vlc=>"vlc",_=>null
    };
    internal static string Describe(string source)
    {
        var provider=Identify(source);
        return $"Current source: {source} · {provider} · "+(Enabled(provider)?"native attempt enabled":"BBL fallback / source only")+".\n"+LastStatus;
    }

    public static async Task OpenAsync(MediaArtworkAction action,GlobalSystemMediaTransportControlsSession session,
        FrameworkElement anchor,string title,string artist,ImageSource? artwork)
    {
        if(action==MediaArtworkAction.None || _busy) return;
        _busy=true;
        try
        {
            var provider=Identify(session.SourceAppUserModelId);
            if(action==MediaArtworkAction.Smart && Enabled(provider))
            {
                // Bound the wait on UI Automation providers; a delayed provider
                // cannot start a new invocation after the deadline.
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var work=Task.Run(()=>TryNative(provider,title,deadline.Token));
                bool native=false;
                try { native=await work.WaitAsync(deadline.Token); }
                catch { _=work.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted); }
                if(native) { LastStatus=$"{provider}: native control invoked."; return; }
                LastStatus=$"{provider}: no unambiguous native control; fallback used.";
            }
            else LastStatus=$"{provider}: native integration not selected.";
            if(action==MediaArtworkAction.Source || (action==MediaArtworkAction.Smart && AppPrefs.MediaIntegrationFallback==MediaFallback.Source))
            {
                if(OpenSource(session.SourceAppUserModelId,title)) return;
                // An explicit source action must not silently open a different app.
                if(action==MediaArtworkAction.Source) return;
            }
            if(action==MediaArtworkAction.Smart && AppPrefs.MediaIntegrationFallback==MediaFallback.None) return;
            MediaMiniPlayerWindow.Open(session,anchor,title,artist,artwork);
        }
        finally { _busy=false; }
    }

    internal static IntPtr FindWindow(Provider provider,string title)
    {
        var name=ProcessName(provider);
        if(name==null) return IntPtr.Zero;
        var candidates=new List<(IntPtr Handle,string Title)>();
        foreach(var p in Process.GetProcessesByName(name))
        {
            using(p) try
            {
                var h=p.MainWindowHandle;
                if(h!=IntPtr.Zero && IsWindowVisible(h)) candidates.Add((h,p.MainWindowTitle));
            }
            catch { }
        }
        if(candidates.Count==1) return candidates[0].Handle;
        var match=candidates.Where(c=>!string.IsNullOrWhiteSpace(title) && c.Title.Contains(title,StringComparison.OrdinalIgnoreCase)).ToArray();
        return match.Length==1?match[0].Handle:IntPtr.Zero;
    }
    public static bool OpenSource(string source,string title)
    {
        var hwnd=FindWindow(Identify(source),title);
        if(hwnd==IntPtr.Zero) return false;
        if(IsIconic(hwnd)) ShowWindowAsync(hwnd,9);
        return SetForegroundWindow(hwnd);
    }

    internal static bool IsNativeControlName(Provider provider,string name)
    {
        name=name.Trim();
        if(provider==Provider.Spotify)
            return name.Equals("Open Miniplayer",StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Open mini player",StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Miniplayer",StringComparison.OrdinalIgnoreCase);
        return name.Equals("Enter picture-in-picture",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Open picture-in-picture",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Picture-in-picture",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Picture in Picture",StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNative(Provider provider,string title,CancellationToken token)
    {
        try
        {
            var hwnd=FindWindow(provider,title);
            if(hwnd==IntPtr.Zero || token.IsCancellationRequested || IsIconic(hwnd)) return false;
            var root=AutomationElement.FromHandle(hwnd);
            if(root==null) return false;
            // Only inspect buttons in the selected source window. For browsers
            // require a matching tab/window title so another video isn't targeted.
            if(provider!=Provider.Spotify && (string.IsNullOrWhiteSpace(title) ||
                !root.Current.Name.Contains(title,StringComparison.OrdinalIgnoreCase))) return false;
            var buttons=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
            var candidates=new List<InvokePattern>();
            foreach(AutomationElement button in buttons)
            {
                if(token.IsCancellationRequested) return false;
                if(button.Current.IsEnabled && !button.Current.IsOffscreen &&
                   IsNativeControlName(provider,button.Current.Name) &&
                   button.TryGetCurrentPattern(InvokePattern.Pattern,out var pattern) && pattern is InvokePattern invoke)
                    candidates.Add(invoke);
                if(candidates.Count>1) return false;
            }
            if(candidates.Count!=1 || token.IsCancellationRequested) return false;
            candidates[0].Invoke();
            return true;
        }
        catch { return false; }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
