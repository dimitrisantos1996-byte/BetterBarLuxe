using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
    private static Task<string>? _nativeWork;
    private const string Requested="Native open requested";
    private static bool IsBrowser(Provider p)=>p is Provider.Xenon or Provider.Chrome or Provider.Edge or Provider.Firefox or Provider.Brave;
    private static bool IsChromium(Provider p)=>p is Provider.Xenon or Provider.Chrome or Provider.Edge or Provider.Brave;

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
                if(await AttemptNativeAsync(provider,title)) return;
            }
            else LastStatus=$"{provider}: native integration not selected (action: {action}; enabled: {Enabled(provider)}).";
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

    // The diagnostic button exercises exactly the same native path as a smart
    // artwork click, without opening the fallback player on failure.
    public static async Task<string> TestAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var provider=Identify(session.SourceAppUserModelId);
        if(_busy) return "Another media handoff is in progress.";
        _busy=true;
        try
        {
            var properties=await session.TryGetMediaPropertiesAsync();
            if(Enabled(provider)) await AttemptNativeAsync(provider,properties.Title);
            else LastStatus=$"{provider}: no enabled native integration for this source.";
            return Describe(session.SourceAppUserModelId);
        }
        catch(Exception ex) { return $"Media integration test: {ex.GetType().Name}"; }
        finally { _busy=false; }
    }

    private static async Task<bool> AttemptNativeAsync(Provider provider,string title)
    {
        // A blocked external accessibility provider must not spawn an unbounded
        // number of workers on repeated clicks. The deadline is cooperative:
        // no later invocation after cancellation, although an invocation already
        // in progress cannot be undone.
        if(_nativeWork is { IsCompleted:false })
        {
            LastStatus=$"{provider}: previous accessibility request is still finishing.";
            return false;
        }
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token=deadline.Token;
        var work=Task.Run(()=>TryNative(provider,title,token));
        _nativeWork=work;
        string result;
        try { result=await work.WaitAsync(token); }
        catch(OperationCanceledException) { result="Timed out waiting for the application's accessibility controls."; }
        catch(Exception ex) { result=ex.GetType().Name; }
        LastStatus=$"{provider}: {result}";
        return result.StartsWith(Requested,StringComparison.Ordinal);
    }

    private static List<(IntPtr Handle,string Title)> WindowsFor(Provider provider)
    {
        var name=ProcessName(provider);
        var result=new List<(IntPtr,string)>();
        if(name==null) return result;
        var ids=new HashSet<uint>();
        foreach(var p in Process.GetProcessesByName(name))
        {
            using(p) try { ids.Add((uint)p.Id); } catch { }
        }
        EnumWindows((h,_) =>
        {
            GetWindowThreadProcessId(h,out uint pid);
            if(!ids.Contains(pid)||!IsWindowVisible(h)) return true;
            int len=GetWindowTextLength(h);
            if(len<=0) return true;
            var text=new StringBuilder(Math.Min(len+1,4096));
            if(GetWindowText(h,text,text.Capacity)>0) result.Add((h,text.ToString()));
            return true;
        },IntPtr.Zero);
        return result;
    }

    internal static bool TitleMatches(string? window,string? media)
    {
        if(string.IsNullOrWhiteSpace(window)||string.IsNullOrWhiteSpace(media)) return false;
        static string Normalize(string value)=>Regex.Replace(value.Normalize().Trim(),@"\s+"," ");
        return Normalize(window).Contains(Normalize(media),StringComparison.OrdinalIgnoreCase);
    }

    internal static IntPtr FindWindow(Provider provider,string title)
    {
        var candidates=WindowsFor(provider).Where(w=>!IsMiniWindowTitle(w.Title)).ToArray();
        var match=candidates.Where(c=>TitleMatches(c.Title,title)).ToArray();
        if(match.Length==1) return match[0].Handle;
        return candidates.Length==1?candidates[0].Handle:IntPtr.Zero;
    }
    public static bool OpenSource(string source,string title)
    {
        var hwnd=FindWindow(Identify(source),title);
        if(hwnd==IntPtr.Zero) return false;
        if(IsIconic(hwnd)) ShowWindowAsync(hwnd,9);
        return SetForegroundWindow(hwnd);
    }

    // Names from the open actions only; explicitly reject close/exit actions.
    private static string NormalName(string name)
    {
        var text=Regex.Replace(name.Trim().ToLowerInvariant(),@"\s*\([^)]*\)\s*$","");
        return Regex.Replace(text,@"[\s\-‐‑–—]+"," ").Trim();
    }
    internal static bool IsNativeControlName(Provider provider,string name)
    {
        var text=NormalName(name);
        if(provider==Provider.Spotify)
            return text is "open miniplayer" or "open mini player" or "miniplayer" or "mini player" or "show miniplayer" or "show mini player";
        return text is "enter picture in picture" or "open picture in picture" or "picture in picture" or "watch in picture in picture" or "turn on picture in picture";
    }
    internal static bool IsMediaToolbarName(string name)
    {
        var text=NormalName(name);
        return text is "media controls" or "global media controls" or "control your music videos and more" or "control your music, videos, and more" or "control your music, videos and more" or "media control center" or "media control centre" or "media hub";
    }
    private static bool IsMiniWindowTitle(string title)
    {
        var text=NormalName(title);
        return text is "picture in picture" or "miniplayer" or "mini player" or "spotify miniplayer";
    }

    private static List<AutomationElement> FindButtons(AutomationElement root,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var condition=new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton));
        var result=new List<AutomationElement>();
        foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,condition))
        {
            token.ThrowIfCancellationRequested();
            try { if(item.Current.IsEnabled&&!item.Current.IsOffscreen) result.Add(item); }
            catch(ElementNotAvailableException) { }
        }
        return result;
    }

    private static bool Named(AutomationElement button,Func<string,bool> match)
    {
        try { return match(button.Current.Name??"") || match(button.Current.HelpText??""); }
        catch(ElementNotAvailableException) { return false; }
    }
    private static bool Invoke(AutomationElement button,CancellationToken token,bool allowExpand=false)
    {
        token.ThrowIfCancellationRequested();
        if(button.TryGetCurrentPattern(InvokePattern.Pattern,out var action) && action is InvokePattern invoke)
        {
            token.ThrowIfCancellationRequested(); invoke.Invoke(); return true;
        }
        if(allowExpand && button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out var expand) && expand is ExpandCollapsePattern menu)
        {
            token.ThrowIfCancellationRequested();
            if(menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed) menu.Expand();
            return true;
        }
        return false;
    }
    private static string ControlHints(IEnumerable<AutomationElement> buttons)
    {
        var names=new List<string>();
        foreach(var b in buttons)
        {
            try
            {
                foreach(var name in new[]{b.Current.Name,b.Current.HelpText})
                {
                    if(string.IsNullOrWhiteSpace(name)) continue;
                    var normalized=NormalName(name);
                    if(normalized.Contains("picture in picture")||normalized.Contains("miniplayer")||normalized.Contains("mini player")||normalized.Contains("media control")||normalized.Contains("control your music"))
                        names.Add(name.Length>100?name[..100]:name);
                }
            }
            catch { }
            if(names.Count>=10) break;
        }
        return names.Count==0?" No relevant accessible labels found.":" Visible media labels: "+string.Join(" | ",names.Distinct().Take(8));
    }
    private static bool HasMatchingCard(AutomationElement button,AutomationElement root,string title,CancellationToken token)
    {
        // Only accept a media card whose local ancestor contains the exact
        // current title. Never match against the entire browser window/document.
        if(string.IsNullOrWhiteSpace(title)) return false;
        var walker=TreeWalker.ControlViewWalker;
        var parent=walker.GetParent(button);
        for(int level=0;level<4 && parent!=null && !parent.Equals(root);level++,parent=walker.GetParent(parent))
        {
            token.ThrowIfCancellationRequested();
            if(parent.Current.ControlType==ControlType.Window || parent.Current.ControlType==ControlType.Document) return false;
            var titleNode=parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,title,PropertyConditionFlags.IgnoreCase));
            if(titleNode!=null && !titleNode.Current.IsOffscreen)
            {
                // A container with multiple PiP controls is not a unique card.
                int count=FindButtons(parent,token).Count(b=>Named(b,n=>IsNativeControlName(Provider.Chrome,n)));
                if(count==1) return true;
            }
        }
        return false;
    }

    private static string TryNative(Provider provider,string title,CancellationToken token)
    {
        try
        {
            var existing=WindowsFor(provider).Where(w=>IsMiniWindowTitle(w.Title)).ToArray();
            if(existing.Length==1 && provider==Provider.Spotify)
            {
                token.ThrowIfCancellationRequested();
                if(IsIconic(existing[0].Handle)) ShowWindowAsync(existing[0].Handle,9);
                if(SetForegroundWindow(existing[0].Handle)) return Requested+" (existing mini-player).";
            }
            var hwnd=FindWindow(provider,title);
            if(hwnd==IntPtr.Zero) return "No unique visible source window.";
            token.ThrowIfCancellationRequested();
            if(IsIconic(hwnd))
            {
                ShowWindowAsync(hwnd,9);
                for(int i=0;i<12 && IsIconic(hwnd);i++) { token.ThrowIfCancellationRequested(); Thread.Sleep(70); }
                if(IsIconic(hwnd)) return "Source window could not be restored.";
            }
            var root=AutomationElement.FromHandle(hwnd);
            if(root==null) return "Source window exposes no accessibility root.";
            var buttons=FindButtons(root,token);
            bool matchingWindow=TitleMatches(root.Current.Name,title);
            var candidates=buttons.Where(b=>Named(b,n=>IsNativeControlName(provider,n))).ToArray();
            if(candidates.Length==1 && (!IsBrowser(provider)||matchingWindow))
            {
                if(Invoke(candidates[0],token)) return Requested+" (visible native button).";
                return "Native button found but it has no supported invoke action."+ControlHints(candidates);
            }
            if(!IsChromium(provider))
                return $"Native button not uniquely available ({buttons.Count} accessible buttons, {candidates.Length} matches; matching media title: {matchingWindow})."+ControlHints(buttons);

            // Chromium's PiP action commonly lives inside the media toolbar
            // popup, not the page. Open the identified toolbar button first,
            // then match the media card by title, including background tabs.
            var toolbars=buttons.Where(b=>Named(b,IsMediaToolbarName)).ToArray();
            if(toolbars.Length!=1) return $"Media toolbar not uniquely available ({buttons.Count} accessible buttons, {toolbars.Length} toolbar matches)."+ControlHints(buttons);
            // Opening a popup requires the browser window to be in front.
            token.ThrowIfCancellationRequested();
            if(GetForegroundWindow()!=hwnd && !SetForegroundWindow(hwnd)) return "Could not activate browser to open its media toolbar.";
            if(!Invoke(toolbars[0],token,true)) return "Media toolbar has no supported invoke action.";
            for(int attempt=0;attempt<10;attempt++)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(140);
                var roots=new List<AutomationElement>{root};
                // Some Chromium versions expose the popup as another HWND.
                // Restrict additional roots to the same process and owned
                // windows of the selected browser.
                GetWindowThreadProcessId(hwnd,out uint process);
                EnumWindows((h,_)=>{
                    if(h==hwnd||!IsWindowVisible(h)||GetAncestor(h,3)!=hwnd) return true;
                    GetWindowThreadProcessId(h,out uint pid);
                    if(pid==process) try { var r=AutomationElement.FromHandle(h); if(r!=null) roots.Add(r); } catch { }
                    return true;
                },IntPtr.Zero);
                var choices=new List<AutomationElement>();
                foreach(var r in roots)
                {
                    var possible=FindButtons(r,token).Where(b=>Named(b,n=>IsNativeControlName(provider,n)));
                    foreach(var b in possible)
                        if(HasMatchingCard(b,r,title,token) && !choices.Any(c=>c.Equals(b))) choices.Add(b);
                }
                if(choices.Count==1)
                {
                    if(Invoke(choices[0],token)) return Requested+" (matching media-toolbar card).";
                    return "Matching PiP control has no supported invoke action.";
                }
                if(choices.Count>1) return "Multiple PiP controls match the current media; no action taken.";
            }
            return "Media toolbar opened, but no unique PiP control matched the current media title."+ControlHints(FindButtons(root,token));
        }
        catch(OperationCanceledException) { return "Accessibility request timed out."; }
        catch(Exception ex) { return "Accessibility request failed: "+ex.GetType().Name; }
    }

    private delegate bool EnumWindowProc(IntPtr hwnd,IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowProc proc,IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd,StringBuilder title,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
