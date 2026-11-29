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
/// injected scripts or persistent processes. A verified control may receive
/// an explicit user-requested click or keyboard activation. Ambiguity falls
/// back to the BBL media session player.</summary>
internal static class MediaIntegrations
{
    internal enum Provider { Unknown, Spotify, Xenon, Chrome, Edge, Firefox, Brave, Vlc }
    internal static string LastStatus { get; private set; }="No native integration attempted yet.";
    private static bool _busy;
    private static Task<string>? _nativeWork;
    // Used only by the single serialized native worker.
    private static string _clickDiagnostic="",_keyboardDiagnostic="";
    private const string Requested="Native open requested";
    private const string Cancelled="Native attempt cancelled";
    private enum NativeOutcome { Unavailable, Requested, Cancelled }
    private sealed class NativeRequest
    {
        public readonly POINT Pointer;
        public readonly IntPtr Foreground;
        public IntPtr Source;
        public bool Activated;
        public bool WasMinimized;
        public bool NativeCommandSent;
        public string MediaTitle="";
        public IntPtr ConfirmedPlayer;
        public uint SourcePid;
        public HashSet<IntPtr>? BeforePip;
        public NativeRequest(POINT pointer,IntPtr foreground) { Pointer=pointer; Foreground=foreground; }
    }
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
    private static bool CanProbeXenon(Provider p) =>
        AppPrefs.XenonMediaIntegration && p is Provider.Xenon or Provider.Chrome;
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
            if(action==MediaArtworkAction.Smart && (Enabled(provider)||CanProbeXenon(provider)))
            {
                // The bar can still be showing the previous session's title
                // when Windows switches from Spotify to a browser (or vice versa).
                try
                {
                    var properties=await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(700));
                    if(!string.IsNullOrWhiteSpace(properties.Title)) title=properties.Title;
                }
                catch { }
                var outcome=await AttemptNativeAsync(provider,title);
                // A user-aborted or still-running native request must never
                // restore the source again or open a second player.
                if(outcome!=NativeOutcome.Unavailable) return;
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
            if(Enabled(provider)||CanProbeXenon(provider)) await AttemptNativeAsync(provider,properties.Title);
            else LastStatus=$"{provider}: no enabled native integration for this source.";
            return Describe(session.SourceAppUserModelId);
        }
        catch(Exception ex) { return $"Media integration test: {ex.GetType().Name}"; }
        finally { _busy=false; }
    }

    private static async Task<NativeOutcome> AttemptNativeAsync(Provider provider,string title)
    {
        // A blocked external accessibility provider must not spawn an unbounded
        // number of workers on repeated clicks. The deadline is cooperative:
        // no later invocation after cancellation, although an invocation already
        // in progress cannot be undone.
        if(_nativeWork is { IsCompleted:false })
        {
            LastStatus=$"{provider}: previous accessibility request is still finishing.";
            return NativeOutcome.Cancelled;
        }
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var token=deadline.Token;
        GetCursorPos(out var pointerAtRequest);
        var request=new NativeRequest(pointerAtRequest,GetForegroundWindow()){MediaTitle=title};
        string bridgeStatus="";
        if(CanProbeXenon(provider))
        {
            // Resolve the Windows media title to one browser process, not
            // merely one window: several windows may belong to the same PID.
            // Never send a command to a second browser after an ambiguous match.
            var windows=WindowsFor(provider).Where(w=>!IsMiniWindowTitle(w.Title)&&!IsMediaPopupTitle(w.Title)).ToArray();
            var candidates=windows.Select(w=>
            {
                GetWindowThreadProcessId(w.Handle,out uint id);
                return (Pid:id,TitleMatch:TitleMatches(w.Title,title));
            }).Where(w=>w.Pid!=0).ToArray();
            uint pid=ResolveNativeBrowserPid(candidates);
            var native=await XenonPipBridge.TryEnterAsync(pid,title,token);
            if(native.Outcome==XenonPipBridge.Outcome.Accepted)
            {
                LastStatus=$"Xenon: direct native PiP command accepted (Windows source: {provider}); no browser activation requested.";
                return NativeOutcome.Requested;
            }
            if(native.Outcome==XenonPipBridge.Outcome.Indeterminate)
            {
                LastStatus=$"Xenon: direct native PiP reply not confirmed ({native.Detail}); duplicate activation suppressed.";
                return NativeOutcome.Cancelled;
            }
            bridgeStatus=$"Direct Xenon endpoint unavailable ({native.Detail}); ";
            if(!Enabled(provider))
            {
                LastStatus=$"{provider}: {bridgeStatus}accessibility integration disabled.";
                return NativeOutcome.Unavailable;
            }
        }
        var work=Task.Run(()=>TryNative(provider,title,request,token));
        _nativeWork=work;
        string result;
        try { result=await work.WaitAsync(token); }
        catch(OperationCanceledException)
        {
            LastStatus=$"{provider}: timed out waiting for accessibility; no automatic fallback while the native request may still be active.";
            return NativeOutcome.Cancelled;
        }
        catch(Exception ex) { result=ex.GetType().Name; }
        LastStatus=$"{provider}: {bridgeStatus}{result}";
        if(result.StartsWith(Requested,StringComparison.Ordinal) || request.NativeCommandSent)
        {
            // Once a native open action has actually been dispatched, do not
            // open a second player on the strength of a late UIA error.
            if(IsChromium(provider) && request.BeforePip!=null)
            {
                try
                {
                    var confirmed=await Task.Run(()=>WaitForNativePlayer(provider,request));
                    LastStatus+=" "+confirmed;
                    if(request.ConfirmedPlayer!=IntPtr.Zero && request.WasMinimized)
                        LastStatus+=" "+await Task.Run(()=>RestoreMinimizedBrowser(request));
                }
                catch { LastStatus+=" Native verification failed; no duplicate fallback launched."; }
            }
            return NativeOutcome.Requested;
        }
        var interruption=IsChromium(provider)?BrowserInterruption(request):null;
        if(result.StartsWith(Cancelled,StringComparison.Ordinal) ||
           interruption!=null || (IsChromium(provider) && request.Activated &&
               (!GetCursorPos(out var now) || !Near(now,request.Pointer))))
        {
            LastStatus+=" Automatic fallback suppressed"+(interruption==null?".":": "+interruption+".");
            return NativeOutcome.Cancelled;
        }
        // A failed native attempt may have temporarily restored the app.
        // Return it to its prior state for a flyout/no-action fallback only;
        // the explicit source fallback is meant to show the source window.
        if(request.WasMinimized && request.Activated && AppPrefs.MediaIntegrationFallback!=MediaFallback.Source &&
           request.Source!=IntPtr.Zero && !IsIconic(request.Source) && SameProcess(GetForegroundWindow(),request.Source))
        {
            GetWindowThreadProcessId(request.Source,out uint pid);
            if(pid==request.SourcePid) ShowWindowAsync(request.Source,6);
        }
        return NativeOutcome.Unavailable;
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

    internal static uint ResolveNativeBrowserPid(IEnumerable<(uint Pid,bool TitleMatch)> windows)
    {
        var candidates=windows.Where(w=>w.Pid!=0).ToArray();
        var matching=candidates.Where(w=>w.TitleMatch).Select(w=>w.Pid).Distinct().ToArray();
        if(matching.Length==1) return matching[0];
        if(matching.Length>1) return 0;
        var all=candidates.Select(w=>w.Pid).Distinct().ToArray();
        return all.Length==1?all[0]:0;
    }

    internal static bool TitleMatches(string? window,string? media)
    {
        if(string.IsNullOrWhiteSpace(window)||string.IsNullOrWhiteSpace(media)) return false;
        static string Normalize(string value)=>Regex.Replace(value.Normalize().Trim(),@"\s+"," ");
        return Normalize(window).Contains(Normalize(media),StringComparison.OrdinalIgnoreCase);
    }

    internal static IntPtr FindWindow(Provider provider,string title)
    {
        var candidates=WindowsFor(provider).Where(w=>!IsMiniWindowTitle(w.Title)&&!IsMediaPopupTitle(w.Title)&&
            !(provider==Provider.Spotify && IsCompactTopmost(w.Handle))).ToArray();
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
            return text is "open miniplayer" or "open mini player" or "show miniplayer" or "show mini player";
        return text is "enter picture in picture" or "open picture in picture" or "picture in picture" or "watch in picture in picture" or "turn on picture in picture" or "start picture in picture" or "show picture in picture";
    }
    internal static bool IsMediaToolbarName(string name)
    {
        var text=NormalName(name);
        return text is "media controls" or "global media controls" or "control your music videos and more" or "control your music, videos, and more" or "control your music, videos and more" or "media control center" or "media control centre" or "media hub";
    }
    private static bool IsMiniWindowTitle(string title)
    {
        var text=NormalName(title);
        return text is "picture in picture" or "miniplayer" or "mini player" or "spotify miniplayer" or "spotify mini player";
    }

    private static bool IsMediaPopupTitle(string title)
    {
        var text=NormalName(title);
        return IsMediaToolbarName(title) || text is "media" or "global media controls dialog" or "media controls dialog";
    }

    private static string WindowTitle(IntPtr hwnd)
    {
        var title=new StringBuilder(Math.Clamp(GetWindowTextLength(hwnd)+1,1,4096));
        GetWindowText(hwnd,title,title.Capacity);
        return title.ToString();
    }

    private static bool IsCompactTopmost(IntPtr hwnd)
    {
        if(!GetWindowRect(hwnd,out var r)) return false;
        int w=r.Right-r.Left,h=r.Bottom-r.Top;
        return w>=120 && h>=70 && w<=1000 && h<=800 && (GetWindowLong(hwnd,-20)&8)!=0;
    }

    private static string FinishSpotify(IntPtr main,HashSet<IntPtr> before,CancellationToken token)
    {
        // Opening the document-PiP mini-player does not itself minimize the
        // source. Wait for a distinct native HWND before touching the main one.
        IntPtr mini=IntPtr.Zero;
        for(int attempt=0;attempt<15;attempt++)
        {
            token.ThrowIfCancellationRequested();
            var possible=WindowsFor(Provider.Spotify).Where(w=>w.Handle!=main &&
                !IsIconic(w.Handle) && (IsMiniWindowTitle(w.Title) ||
                (!before.Contains(w.Handle)&&IsCompactTopmost(w.Handle)))).ToArray();
            if(possible.Length==1) { mini=possible[0].Handle; break; }
            Thread.Sleep(100);
        }
        if(mini==IntPtr.Zero) return Requested+" (Spotify control clicked; separate mini-player window not verified, main left unchanged).";
        return MinimizeSpotifyMain(main,mini,token);
    }

    private static string MinimizeSpotifyMain(IntPtr main,IntPtr mini,CancellationToken token)
    {
        if(main==IntPtr.Zero||main==mini||!IsWindowVisible(mini))
            return Requested+" (mini-player detected; source unchanged).";
        // Windows hides owned popups when their owner is minimized. Do not
        // risk hiding the mini-player or minimizing an unrelated window.
        if(GetAncestor(mini,3)==main)
            return Requested+" (mini-player is owned by the main window; left visible).";
        if(IsIconic(main)) return Requested+" (main window already minimized).";
        token.ThrowIfCancellationRequested();
        ShowWindowAsync(main,6); // SW_MINIMIZE; never close the player.
        for(int i=0;i<8;i++)
        {
            Thread.Sleep(60);
            if(!IsWindowVisible(mini)||IsIconic(mini))
            {
                ShowWindowAsync(main,9);
                return Requested+" (minimizing also hid the mini-player; main restored).";
            }
            if(IsIconic(main)) return Requested+" (Spotify main window minimized).";
        }
        return Requested+" (mini-player detected; main window minimize not confirmed).";
    }

    private static List<AutomationElement> FindButtons(AutomationElement root,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var condition=new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Custom),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Hyperlink));
        var result=new List<AutomationElement>();
        foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,condition))
        {
            token.ThrowIfCancellationRequested();
            try { if(item.Current.IsEnabled&&!item.Current.IsOffscreen) result.Add(item); }
            catch(ElementNotAvailableException) { }
        }
        return result;
    }

    // Spotify's Space shortcut toggles playback even when accessibility
    // reports a focused button. Only use its explicit open action, never
    // a generic Miniplayer label or help text attached to a playback control.
    internal static bool IsSpotifyOpenControl(string name,string help)
    {
        if(IsNativeControlName(Provider.Spotify,name)) return true;
        var normalized=NormalName(name);
        return (normalized=="" || normalized=="miniplayer" || normalized=="mini player") &&
            IsNativeControlName(Provider.Spotify,help);
    }

    private static bool NativeButtonMatches(AutomationElement button,Provider provider)
    {
        if(provider!=Provider.Spotify) return Named(button,n=>IsNativeControlName(provider,n));
        try { return IsSpotifyOpenControl(button.Current.Name??"",button.Current.HelpText??""); }
        catch(ElementNotAvailableException) { return false; }
    }

    private static bool Named(AutomationElement button,Func<string,bool> match)
    {
        try { return match(button.Current.Name??"") || match(button.Current.HelpText??""); }
        catch(ElementNotAvailableException) { return false; }
    }
    private static bool Invoke(AutomationElement button,IntPtr source,POINT pointerAtRequest,CancellationToken token,bool allowExpand=false,bool allowActivate=true)
    {
        token.ThrowIfCancellationRequested();
        if(!allowActivate && (IsIconic(source)||!SameProcess(GetForegroundWindow(),source))) return false;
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
        return ClickVerified(button,source,pointerAtRequest,token,allowActivate);
    }

    // Some Chromium/Electron accessibility buttons expose a name and bounds
    // but no InvokePattern (Spotify's Open Miniplayer is one example).
    // Only after the explicit artwork/test click, use the element's live hit
    // target, with foreground, pointer and identity checks. No guessed pixels.
    private static bool ClickFailed(string reason) { _clickDiagnostic=reason; return false; }

    private static bool ClickVerified(AutomationElement button,IntPtr source,POINT original,CancellationToken token,bool allowActivate=true)
    {
        _clickDiagnostic="not attempted";
        try
        {
            token.ThrowIfCancellationRequested();
            if(!GetCursorPos(out var before) || !Near(before,original)) return ClickFailed("pointer moved since request");
            if((GetAsyncKeyState(1)&0x8000)!=0 || (GetAsyncKeyState(2)&0x8000)!=0 ||
                (GetAsyncKeyState(4)&0x8000)!=0) return ClickFailed("mouse button held");
            if(IsIconic(source)) return ClickFailed("source minimized");
            if(!SameWindowFamily(GetForegroundWindow(),source))
            {
                if(!allowActivate) return ClickFailed("source lost foreground");
                if(!SetForegroundWindow(source)) return ClickFailed("foreground activation refused");
            }
            for(int i=0;i<8&&!SameWindowFamily(GetForegroundWindow(),source);i++)
            { token.ThrowIfCancellationRequested(); Thread.Sleep(40); }
            if(!SameWindowFamily(GetForegroundWindow(),source)) return ClickFailed("browser did not gain foreground");
            if(!button.Current.IsEnabled || button.Current.IsOffscreen) return ClickFailed("control disabled or offscreen");
            Point point;
            if(!button.TryGetClickablePoint(out point))
            {
                var bounds=button.Current.BoundingRectangle;
                if(bounds.IsEmpty || bounds.Width<=0 || bounds.Height<=0) return ClickFailed("no usable accessibility bounds");
                point=new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
            }
            if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)) return ClickFailed("invalid clickable point");
            var target=new POINT{X=(int)Math.Round(point.X),Y=(int)Math.Round(point.Y)};
            if(!SameWindowFamily(WindowFromPoint(target),source)) return ClickFailed("click point covered by another window");
            // UIA must confirm the exact element (or its descendant), not just
            // a window belonging to the same browser process.
            var hit=AutomationElement.FromPoint(point);
            if(hit==null || !IsWithin(hit,button))
                return ClickFailed("accessibility hit-test did not identify the target button"+(hit==null?"":" ("+hit.Current.ControlType.ProgrammaticName+")"));
            token.ThrowIfCancellationRequested();
            if(!GetCursorPos(out before)||!Near(before,original) || (GetAsyncKeyState(1)&0x8000)!=0) return ClickFailed("pointer or button state changed");
            if(!SetCursorPos(target.X,target.Y)) return ClickFailed("cursor positioning refused");
            try
            {
                token.ThrowIfCancellationRequested();
                if(!GetCursorPos(out var current)||!Near(current,target)||
                    !SameWindowFamily(GetForegroundWindow(),source)||!SameWindowFamily(WindowFromPoint(target),source)) return ClickFailed("target changed before click");
                var events=new[]{new INPUT{Type=0,Data=new INPUTUNION{Mouse=new MOUSEINPUT{Flags=2}}},
                                 new INPUT{Type=0,Data=new INPUTUNION{Mouse=new MOUSEINPUT{Flags=4}}}};
                uint sent=SendInput(2,events,Marshal.SizeOf<INPUT>());
                if(sent==1) SendInput(1,new[]{events[1]},Marshal.SizeOf<INPUT>());
                if(sent!=2) return ClickFailed("Windows refused mouse input");
                _clickDiagnostic="click sent";
                return true;
            }
            finally
            {
                if(GetCursorPos(out var after)&&Near(after,target)) SetCursorPos(before.X,before.Y);
            }
        }
        catch(OperationCanceledException) { throw; }
        catch(Exception ex) { return ClickFailed(ex.GetType().Name); }
    }

    // Chromium's native Views toolbar may expose Invoke but no useful mouse
    // hit-test. Focus the named button and verify exact accessibility focus
    // before pressing Space. Never send shortcuts to a page or address bar.
    private static bool ActivateFocusedButton(AutomationElement button,IntPtr source,POINT original,CancellationToken token)
    {
        _keyboardDiagnostic="not attempted";
        try
        {
            token.ThrowIfCancellationRequested();
            // No pointer coordinates are used in this path. Moving the mouse
            // must not prevent activation of a positively focused UIA button.
            if(new[]{1,2,4,0x10,0x11,0x12,0x5B,0x5C,0x20}.Any(key=>(GetAsyncKeyState(key)&0x8000)!=0))
            { _keyboardDiagnostic="input already held"; return false; }
            GetWindowThreadProcessId(source,out uint sourcePid);
            if(IsIconic(source) || !SameProcess(GetForegroundWindow(),source) ||
                button.Current.ProcessId!=(int)sourcePid || !button.Current.IsEnabled ||
                button.Current.IsOffscreen || !button.Current.IsKeyboardFocusable)
            { _keyboardDiagnostic="button not focusable in active source"; return false; }
            button.SetFocus();
            for(int i=0;i<5;i++)
            {
                token.ThrowIfCancellationRequested();
                var focus=AutomationElement.FocusedElement;
                if(focus!=null && focus.Equals(button)) break;
                Thread.Sleep(50);
            }
            token.ThrowIfCancellationRequested();
            var focused=AutomationElement.FocusedElement;
            if(focused==null || !focused.Equals(button) || IsIconic(source) ||
                !SameProcess(GetForegroundWindow(),source) || focused.Current.ProcessId!=(int)sourcePid)
            { _keyboardDiagnostic="exact button focus could not be verified"; return false; }
            if(new[]{1,2,4,0x10,0x11,0x12,0x5B,0x5C,0x20}.Any(key=>(GetAsyncKeyState(key)&0x8000)!=0))
            { _keyboardDiagnostic="input changed"; return false; }
            var events=new[]{
                new INPUT{Type=1,Data=new INPUTUNION{Keyboard=new KEYBDINPUT{VirtualKey=0x20}}},
                new INPUT{Type=1,Data=new INPUTUNION{Keyboard=new KEYBDINPUT{VirtualKey=0x20,Flags=2}}}
            };
            uint sent=SendInput(2,events,Marshal.SizeOf<INPUT>());
            if(sent==1) SendInput(1,new[]{events[1]},Marshal.SizeOf<INPUT>());
            _keyboardDiagnostic=sent==2?"Space sent to verified focused button":"Windows refused keyboard input";
            return sent==2;
        }
        catch(OperationCanceledException) { throw; }
        catch(Exception ex) { _keyboardDiagnostic=ex.GetType().Name; return false; }
    }
    private static bool Near(POINT a,POINT b)=>Math.Abs((long)a.X-b.X)<=3 && Math.Abs((long)a.Y-b.Y)<=3;
    private static bool IsWithin(AutomationElement hit,AutomationElement expected)
    {
        var walker=TreeWalker.RawViewWalker;
        for(int i=0;i<12 && hit!=null;i++)
        {
            if(hit.Equals(expected)) return true;
            hit=walker.GetParent(hit);
        }
        return false;
    }
    private static bool SameWindowFamily(IntPtr candidate,IntPtr source)
    {
        if(candidate==IntPtr.Zero||source==IntPtr.Zero) return false;
        if(candidate==source||GetAncestor(candidate,2)==source||GetAncestor(candidate,3)==source) return true;
        // Unowned Chromium popup windows may still be separate HWNDs. Only
        // accept an untitled popup of the same process, never another tab window.
        var root=GetAncestor(candidate,2);
        if(root==IntPtr.Zero) return false;
        GetWindowThreadProcessId(root,out uint pid);
        GetWindowThreadProcessId(source,out uint sourcePid);
        return pid!=0 && pid==sourcePid && (GetWindowTextLength(root)==0 || IsMediaPopupTitle(WindowTitle(root)));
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
        var walker=TreeWalker.RawViewWalker;
        var parent=walker.GetParent(button);
        for(int level=0;level<8 && parent!=null;level++,parent=walker.GetParent(parent))
        {
            token.ThrowIfCancellationRequested();
            // A separate popup may itself be the media card's container.
            // Never use the full browser window/document as title evidence.
            if(parent.Current.ControlType==ControlType.Document ||
                (parent.Current.ControlType==ControlType.Window && !parent.Equals(root))) return false;
            if(parent.Equals(root) && parent.Current.ControlType==ControlType.Window &&
                !string.IsNullOrWhiteSpace(parent.Current.Name) && TitleMatches(parent.Current.Name,title)) return false;
            var titleNode=parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,title,PropertyConditionFlags.IgnoreCase));
            if(titleNode!=null && !titleNode.Current.IsOffscreen)
            {
                // A container with multiple PiP controls is not a unique card.
                int count=FindButtons(parent,token).Count(b=>Named(b,n=>IsNativeControlName(Provider.Chrome,n)));
                if(count==1) return true;
            }
            if(parent.Equals(root)) break;
        }
        return false;
    }

    private static bool SameProcess(IntPtr a,IntPtr b)
    {
        if(a==IntPtr.Zero||b==IntPtr.Zero) return false;
        GetWindowThreadProcessId(a,out uint first);
        GetWindowThreadProcessId(b,out uint second);
        return first!=0 && first==second;
    }

    private static string? BrowserInterruption(NativeRequest request)
    {
        // Pointer movement alone is not a cancellation: keyboard/UIA actions
        // do not use mouse coordinates. The mouse path retains its own strict
        // pointer and hit-test checks. Never restore a minimized source again.
        var foreground=GetForegroundWindow();
        if(request.Activated)
        {
            if(request.Source==IntPtr.Zero||!IsWindowVisible(request.Source)) return "source window disappeared";
            if(IsIconic(request.Source)) return "source minimized";
            if(foreground!=IntPtr.Zero && !SameProcess(foreground,request.Source))
                return "foreground moved to another process";
        }
        else if(foreground!=IntPtr.Zero && foreground!=request.Foreground &&
                !SameProcess(foreground,request.Source))
            return "foreground changed before activation";
        if((GetAsyncKeyState(1)&0x8000)!=0 || (GetAsyncKeyState(2)&0x8000)!=0 ||
            (GetAsyncKeyState(4)&0x8000)!=0) return "mouse button held";
        return null;
    }
    private static bool BrowserIntentChanged(NativeRequest request)=>BrowserInterruption(request)!=null;
    private static string Interrupted(NativeRequest request,string stage)
        =>Cancelled+" ("+stage+": "+(BrowserInterruption(request)??"input changed")+
            "). Mouse: "+_clickDiagnostic+". Keyboard: "+_keyboardDiagnostic+".";


    private static string TryNative(Provider provider,string title,NativeRequest request,CancellationToken token)
    {
        var pointerAtRequest=request.Pointer;
        bool browser=IsChromium(provider);
        try
        {
            var existing=WindowsFor(provider).Where(w=>IsMiniWindowTitle(w.Title) ||
                (provider==Provider.Spotify && IsCompactTopmost(w.Handle))).ToArray();
            if(existing.Length==1 && provider==Provider.Spotify)
            {
                token.ThrowIfCancellationRequested();
                if(IsIconic(existing[0].Handle)) ShowWindowAsync(existing[0].Handle,9);
                // The player already exists: failure to gain foreground is
                // not a reason to open a second player or the source fallback.
                SetForegroundWindow(existing[0].Handle);
                return MinimizeSpotifyMain(FindWindow(provider,title),existing[0].Handle,token);
            }
            var hwnd=FindWindow(provider,title);
            if(hwnd==IntPtr.Zero) return "No unique visible source window.";
            request.Source=hwnd;
            GetWindowThreadProcessId(hwnd,out request.SourcePid);
            request.WasMinimized=(browser||provider==Provider.Spotify) && IsIconic(hwnd);
            token.ThrowIfCancellationRequested();
            if(browser && BrowserIntentChanged(request)) return Interrupted(request,"before browser activation");
            if(IsIconic(hwnd))
            {
                ShowWindowAsync(hwnd,9);
                for(int i=0;i<12 && IsIconic(hwnd);i++) { token.ThrowIfCancellationRequested(); Thread.Sleep(70); }
                if(IsIconic(hwnd)) return "Source window could not be restored.";
            }
            // A browser must be activated before reading the transient toolbar
            // tree; doing this once avoids stale inactive accessibility nodes.
            if(browser||provider==Provider.Spotify)
            {
                token.ThrowIfCancellationRequested();
                if(BrowserIntentChanged(request)) return Interrupted(request,"before foreground activation");
                if(!SameWindowFamily(GetForegroundWindow(),hwnd) && !SetForegroundWindow(hwnd))
                    return "Could not activate browser.";
                for(int i=0;i<12&&!SameWindowFamily(GetForegroundWindow(),hwnd);i++)
                { token.ThrowIfCancellationRequested(); Thread.Sleep(40); }
                if(!SameWindowFamily(GetForegroundWindow(),hwnd)) return "Browser foreground activation not confirmed.";
                request.Activated=true;
                Thread.Sleep(provider==Provider.Spotify?250:150);
                if(BrowserIntentChanged(request)) return Interrupted(request,"after foreground activation");
            }
            var root=AutomationElement.FromHandle(hwnd);
            if(root==null) return "Source window exposes no accessibility root.";
            var buttons=FindButtons(root,token);
            // Restore/activation can replace the accessibility tree. A short
            // bounded refresh is preferable to immediately launching fallback.
            for(int i=0;i<3 && (browser||provider==Provider.Spotify) &&
                !buttons.Any(b=>NativeButtonMatches(b,provider) ||
                    (browser&&Named(b,IsMediaToolbarName)));i++)
            {
                token.ThrowIfCancellationRequested();
                if(BrowserIntentChanged(request)) return Interrupted(request,"waiting for source controls");
                Thread.Sleep(100);
                var freshRoot=AutomationElement.FromHandle(hwnd);
                if(freshRoot!=null) { root=freshRoot; buttons=FindButtons(root,token); }
            }
            bool matchingWindow=TitleMatches(root.Current.Name,title);
            var candidates=buttons.Where(b=>NativeButtonMatches(b,provider)).ToArray();
            if(candidates.Length==1 && (!IsBrowser(provider)||matchingWindow||
                (browser&&HasMatchingCard(candidates[0],root,title,token))))
            {
                if(browser && BrowserIntentChanged(request)) return Interrupted(request,"before direct PiP action");
                var before=provider==Provider.Spotify?WindowsFor(provider).Select(w=>w.Handle).ToHashSet():new HashSet<IntPtr>();
                if(browser) request.BeforePip=VisibleProcessWindows(hwnd);
                // Restore the original working Spotify sequence: native
                // Invoke if available, otherwise click the verified control.
                // Chromium keyboard activation is deliberately not shared.
                bool opened=provider==Provider.Spotify
                    ? Invoke(candidates[0],hwnd,pointerAtRequest,token,false,false)
                    : (browser && (ActivateFocusedButton(candidates[0],hwnd,pointerAtRequest,token) ||
                        ClickVerified(candidates[0],hwnd,pointerAtRequest,token,false))) ||
                        (!browser || !BrowserIntentChanged(request)) && Invoke(candidates[0],hwnd,pointerAtRequest,token,false,!browser);
                if(opened)
                {
                    request.NativeCommandSent=true;
                    return provider==Provider.Spotify?FinishSpotify(hwnd,before,token):Requested+" (visible native button).";
                }
                return $"Native button found but could not activate. Mouse: {_clickDiagnostic}. Keyboard: {_keyboardDiagnostic}."+ControlHints(candidates);
            }
            if(!IsChromium(provider))
                return $"Native button not uniquely available ({buttons.Count} accessible buttons, {candidates.Length} matches; matching media title: {matchingWindow})."+ControlHints(buttons);

            // Chromium's PiP action commonly lives inside the media toolbar
            // popup, not the page. Open the identified toolbar button first,
            // then match the media card by title, including background tabs.
            var toolbars=buttons.Where(b=>Named(b,IsMediaToolbarName)).ToArray();
            if(toolbars.Length!=1) return $"Media toolbar not uniquely available ({buttons.Count} accessible buttons, {toolbars.Length} toolbar matches)."+ControlHints(buttons);
            // Do not reactivate a window once the user has minimized it.
            token.ThrowIfCancellationRequested();
            if(BrowserIntentChanged(request)) return Interrupted(request,"before toolbar activation");
            var beforePopup=VisibleProcessWindows(hwnd);
            // UIA Invoke can report success without displaying Chromium's
            // transient toolbar bubble. Prefer a verified physical click, as
            // used for Spotify, and never toggle the toolbar a second time
            // after a click has been sent. An already-expanded menu is reused.
            bool expanded=buttons.Any(b=>Named(b,n=>IsNativeControlName(provider,n))) ||
                VisibleProcessWindows(hwnd).Any(h=>h!=hwnd && IsMediaPopupTitle(WindowTitle(h)));
            _clickDiagnostic=_keyboardDiagnostic="not attempted";
            string toolbarAction=expanded?"already expanded":"verified focused keyboard action";
            if(!expanded && !ActivateFocusedButton(toolbars[0],hwnd,pointerAtRequest,token))
            {
                if(BrowserIntentChanged(request)) return Interrupted(request,"during toolbar focus");
                toolbarAction="verified click";
                if(!ClickVerified(toolbars[0],hwnd,pointerAtRequest,token,false))
                {
                    if(BrowserIntentChanged(request)) return Interrupted(request,"during toolbar click");
                    toolbarAction="accessibility action";
                    if(!Invoke(toolbars[0],hwnd,pointerAtRequest,token,true,false))
                        return $"Media toolbar could not activate. Mouse: {_clickDiagnostic}. Keyboard: {_keyboardDiagnostic}.";
                }
            }
            string toolbarDiagnostics=$" Mouse: {_clickDiagnostic}. Keyboard: {_keyboardDiagnostic}.";
            int seenPip=0,seenRoots=0;
            var hints=new List<string>();
            for(int attempt=0;attempt<10;attempt++)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(140);
                if(BrowserIntentChanged(request)) return Interrupted(request,"while waiting for media popup");
                var roots=new List<(AutomationElement Element,bool Popup)>();
                var fresh=AutomationElement.FromHandle(hwnd);
                if(fresh!=null) roots.Add((fresh,false));
                foreach(var h in VisibleProcessWindows(hwnd))
                {
                    if(h==hwnd) continue;
                    // Chromium often exposes an unowned, untitled widget as
                    // a top-level accessibility root. Consider only owned
                    // windows or newly visible untitled widgets of this PID.
                    bool owned=GetAncestor(h,3)==hwnd;
                    string popupTitle=WindowTitle(h);
                    if(!owned && !IsMediaPopupTitle(popupTitle) &&
                        (beforePopup.Contains(h)||!string.IsNullOrWhiteSpace(popupTitle))) continue;
                    try
                    {
                        var r=AutomationElement.FromHandle(h);
                        if(r!=null && !roots.Any(x=>x.Element.Equals(r))) roots.Add((r,true));
                    }
                    catch { }
                }
                // Focus can be inside an accessibility popup not enumerated
                // as an HWND. Walk its raw parents, never the desktop tree.
                try
                {
                    var focus=AutomationElement.FocusedElement;
                    if(focus!=null)
                    {
                        GetWindowThreadProcessId(hwnd,out uint pid);
                        var walker=TreeWalker.RawViewWalker;
                        for(int level=0;level<8&&focus!=null;level++,focus=walker.GetParent(focus))
                        {
                            if(focus.Current.ProcessId!=(int)pid) break;
                            if(focus.Equals(fresh)) break;
                            if(focus.Current.ControlType==ControlType.Window &&
                                !roots.Any(x=>x.Element.Equals(focus)))
                                roots.Add((focus,true));
                        }
                    }
                }
                catch { }
                seenRoots=Math.Max(seenRoots,roots.Count);
                var choices=new List<AutomationElement>();
                foreach(var (r,popup) in roots)
                {
                    var all=FindButtons(r,token);
                    var possible=all.Where(b=>Named(b,n=>IsNativeControlName(provider,n))).ToArray();
                    seenPip=Math.Max(seenPip,possible.Length);
                    if(possible.Length>0 || popup) hints.Add(ControlHints(all));
                    foreach(var b in possible)
                        if(HasMatchingCard(b,r,title,token) && !choices.Any(c=>c.Equals(b))) choices.Add(b);
                }
                if(choices.Count==1)
                {
                    if(BrowserIntentChanged(request)) return Interrupted(request,"before PiP activation");
                    request.BeforePip=VisibleProcessWindows(hwnd);
                    if(ActivateFocusedButton(choices[0],hwnd,pointerAtRequest,token) ||
                        (!BrowserIntentChanged(request) && ClickVerified(choices[0],hwnd,pointerAtRequest,token,false)) ||
                        (!BrowserIntentChanged(request) && Invoke(choices[0],hwnd,pointerAtRequest,token,false,false)))
                    {
                        request.NativeCommandSent=true;
                        return Requested+" (matching media-toolbar card; toolbar via "+toolbarAction+").";
                    }
                    if(BrowserIntentChanged(request)) return Interrupted(request,"during PiP activation");
                    return $"Matching PiP control found but could not activate. Mouse: {_clickDiagnostic}. Keyboard: {_keyboardDiagnostic}.";
                }
                if(choices.Count>1) return "Multiple PiP controls match the current media; no action taken.";
                if(attempt==4 && toolbarAction=="accessibility action" && seenRoots==1 && seenPip==0 &&
                    !BrowserIntentChanged(request) && fresh!=null)
                {
                    var freshToolbar=FindButtons(fresh,token).Where(b=>Named(b,IsMediaToolbarName)).ToArray();
                    bool popupVisible=VisibleProcessWindows(hwnd).Any(h=>h!=hwnd &&
                        (!beforePopup.Contains(h)||IsMediaPopupTitle(WindowTitle(h))));
                    // Do not toggle a popup which might already be open.
                    if(!popupVisible && freshToolbar.Length==1 &&
                        freshToolbar[0].TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out var state) &&
                        state is ExpandCollapsePattern menu && menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed &&
                        ActivateFocusedButton(freshToolbar[0],hwnd,pointerAtRequest,token))
                        toolbarAction="verified keyboard retry";
                }
            }
            return $"Media toolbar requested via {toolbarAction}; inspected up to {seenRoots} accessibility roots and {seenPip} PiP candidates, but no unique matching card. Media title: {title}."+
                toolbarDiagnostics+string.Join(" ",hints.Distinct().Take(4))+ControlHints(FindButtons(root,token));
        }
        catch(OperationCanceledException) { return "Accessibility request timed out."; }
        catch(Exception ex) { return "Accessibility request failed: "+ex.GetType().Name; }
    }

    internal static bool IsFloatingVideoTitle(string title)
        => NormalName(title)=="picture in picture";

    private static bool IsNativeVideoWindow(IntPtr h,NativeRequest request)
    {
        GetWindowThreadProcessId(h,out uint pid);
        return h!=request.Source && pid==request.SourcePid && IsWindowVisible(h) &&
            !IsIconic(h) && (GetWindowLong(h,-20)&8)!=0 && IsFloatingVideoTitle(WindowTitle(h));
    }

    private static string WaitForNativePlayer(Provider provider,NativeRequest request)
    {
        if(request.BeforePip==null||request.SourcePid==0) return "Native player verification unavailable.";
        // Positive confirmation is separate from UIA reporting an input
        // request. The old cleanup delay is retained for stability.
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<1600)
        {
            var candidates=VisibleProcessWindows(request.Source)
                .Where(h=>!request.BeforePip.Contains(h)&&IsNativeVideoWindow(h,request)).ToArray();
            if(candidates.Length==1)
            {
                request.ConfirmedPlayer=candidates[0];
                return $"Native PiP window verified ({clock.ElapsedMilliseconds} ms).";
            }
            if(candidates.Length>1) return "Multiple PiP windows; no automatic fallback or cleanup.";
            Thread.Sleep(40);
        }
        return "Native command sent, but PiP window not verified; automatic fallback suppressed to avoid duplicate players.";
    }

    // Do not refocus the PiP, close the toolbar, send input, or minimize an
    // already-open browser. Only return a previously minimized source to its
    // original state after a new, independent native PiP window has settled.
    private static string RestoreMinimizedBrowser(NativeRequest request)
    {
        var main=request.Source;
        if(main==IntPtr.Zero || request.SourcePid==0 || request.BeforePip==null)
            return "Browser state unchanged (source not verified).";
        bool SourceStillMatches()
        {
            GetWindowThreadProcessId(main,out uint pid);
            return pid==request.SourcePid && IsWindowVisible(main);
        }
        bool IsPip(IntPtr h)
        {
            GetWindowThreadProcessId(h,out uint pid);
            return h!=main && pid==request.SourcePid && IsWindowVisible(h) &&
                !IsIconic(h) && (GetWindowLong(h,-20)&8)!=0 &&
                IsFloatingVideoTitle(WindowTitle(h));
        }
        // Observe the native PiP immediately instead of blindly waiting
        // 650ms + 250ms. Keep a conservative minimum settling interval and
        // require the same independent visible window across multiple samples.
        // All checks are Win32-only; the working activation path is untouched.
        var elapsed=Stopwatch.StartNew();
        IntPtr pip=IntPtr.Zero;
        long firstSeen=-1;
        bool ready=false;
        while(elapsed.ElapsedMilliseconds<2100)
        {
            if(!SourceStillMatches() || IsIconic(main))
                return "Browser already minimized or no longer available.";
            if(!SameProcess(GetForegroundWindow(),main))
                return "Browser state unchanged (foreground changed).";
            var candidates=VisibleProcessWindows(main).Where(h=>!request.BeforePip.Contains(h)&&IsPip(h)).ToArray();
            if(candidates.Length>1) return "Browser state unchanged (multiple PiP windows).";
            long now=elapsed.ElapsedMilliseconds;
            if(candidates.Length==0) { pip=IntPtr.Zero; firstSeen=-1; }
            else
            {
                if(candidates[0]!=pip) { pip=candidates[0]; firstSeen=now; }
                if(GetAncestor(pip,3)==main)
                    return "Browser left visible (PiP depends on its owner).";
                if(PipSettled(now,firstSeen)) { ready=true; break; }
            }
            Thread.Sleep(50);
        }
        if(!ready) return "Browser left visible (new PiP window not stably verified).";
        if(!SourceStillMatches() || IsIconic(main) || !IsPip(pip) ||
            !SameProcess(GetForegroundWindow(),main) ||
            (GetAsyncKeyState(1)&0x8000)!=0 || (GetAsyncKeyState(2)&0x8000)!=0 ||
            (GetAsyncKeyState(4)&0x8000)!=0)
            return "Browser state unchanged (window or user input changed).";
        long settledMs=elapsed.ElapsedMilliseconds;
        if(!ShowWindowAsync(main,6))
            return "Browser minimization request refused.";
        for(int i=0;i<10;i++)
        {
            Thread.Sleep(60);
            if(!IsPip(pip))
            {
                if(SourceStillMatches() && IsIconic(main)) ShowWindowAsync(main,9);
                return "Browser restored if minimized (PiP no longer visible).";
            }
        }
        return IsIconic(main)?$"Previously minimized browser returned to minimized state (PiP settled at {settledMs} ms).":"Browser minimization not confirmed.";
    }

    // Restore the previously user-verified timing rather than chase speed
    // while activation itself is intermittent.
    internal static bool PipSettled(long elapsedMs,long firstSeenMs)
        => firstSeenMs>=0 && elapsedMs>=450 && elapsedMs-firstSeenMs>=350;

    private static HashSet<IntPtr> VisibleProcessWindows(IntPtr source)
    {
        GetWindowThreadProcessId(source,out uint pid);
        var result=new HashSet<IntPtr>();
        EnumWindows((h,_)=>{
            GetWindowThreadProcessId(h,out uint candidate);
            if(pid!=0&&candidate==pid&&IsWindowVisible(h)) result.Add(h);
            return true;
        },IntPtr.Zero);
        return result;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out RECT rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT
    { public int X,Y; public uint Data,Flags,Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT
    { public ushort VirtualKey,Scan; public uint Flags,Time; public UIntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
        [FieldOffset(0)] public KEYBDINPUT Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public INPUTUNION Data; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count,INPUT[] input,int size);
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
