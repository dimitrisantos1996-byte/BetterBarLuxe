using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace BetterBarApp.Controls;

/// <summary>
/// On-demand, isolated native shell reader. No persistent destination data
/// or background scan; dismissing the menu never invokes anything.
/// </summary>
internal static class NativeJumpListMenu
{
    private sealed record Entry(int Index, string Group, string Label);
    private const int MaximumEntries = 128;
    private const int MaximumResponse = 524288;
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);

    internal static void AttachShortcut(FrameworkElement owner,ContextMenu menu,string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length>32767 ||
            !(Path.GetExtension(path).Equals(".lnk",StringComparison.OrdinalIgnoreCase) ||
              Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))) return;
        Attach(owner,menu,["--menu-shortcut",path]);
    }
    internal static void AttachWindow(FrameworkElement owner,ContextMenu menu,IntPtr hwnd)
    {
        if(hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out uint pid)==0 || pid==0) return;
        Attach(owner,menu,["--menu-window",hwnd.ToInt64().ToString(CultureInfo.InvariantCulture),pid.ToString(CultureInfo.InvariantCulture)]);
    }
    private static void Attach(FrameworkElement owner,ContextMenu menu,string[] arguments)
    {
        var loading=BarItemMenu.MakeItem(owner,"Loading Windows Jump List…",false);
        menu.Items.Insert(0,loading);
        Process? child=null;
        bool selected=false,started=false,closed=false,populated=false;
        void Stop()
        {
            if(child==null) return;
            var p=child;child=null;
            try { p.StandardInput.Close(); } catch {}
            try { if(!p.HasExited) p.Kill(); } catch {}
            p.Dispose();
        }
        menu.Closed += (_,_) =>
        {
            closed=true;
            // MenuItem Click may be dispatched as the menu closes. Give
            // the explicit selection priority over ordinary dismissal.
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(() =>
            {
                if(!selected) Stop();
            }));
        };
        menu.Opened += async (_,_) =>
        {
            if(started) return;
            started=true;
            try
            {
                string? exe=Environment.ProcessPath;
                if(string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;
                var psi=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=false,
                    StandardOutputEncoding=Encoding.UTF8 };
                psi.ArgumentList.Add("--bbl-jump-list");
                foreach(var arg in arguments) psi.ArgumentList.Add(arg);
                child=Process.Start(psi);
                if(child==null) return;
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                // Bounded output from the local helper; one snapshot per menu.
                var line=await child.StandardOutput.ReadLineAsync(deadline.Token);
                if(closed || !menu.IsOpen || string.IsNullOrEmpty(line) || line.Length>MaximumResponse) return;
                var entries=JsonSerializer.Deserialize<Entry[]>(line);
                if(entries==null || entries.Length>MaximumEntries || entries.Select((e,i)=>
                    e==null || e.Index!=i || string.IsNullOrWhiteSpace(e.Label) ||
                    e.Label.Length>1024 || string.IsNullOrWhiteSpace(e.Group) || e.Group.Length>1024).Any(x=>x)) return;
                if(entries.Length==0) return;
                int insert=0;
                string? previous=null;
                foreach(var e in entries)
                {
                    if(e.Group!=previous)
                    {
                        if(insert>0) menu.Items.Insert(insert++,BarItemMenu.MakeSeparator(owner));
                        var header=BarItemMenu.MakeItem(owner,e.Group,false);
                        header.FontWeight=FontWeights.SemiBold;
                        menu.Items.Insert(insert++,header);
                        previous=e.Group;
                    }
                    var item=BarItemMenu.MakeItem(owner,e.Label.Replace("_","__"));
                    item.Click+=(_,_) =>
                    {
                        if(selected || child==null) return;
                        var p=child;
                        try
                        {
                            // The only invocation is the user's selected index
                            // from this exact live helper snapshot.
                            p.StandardInput.WriteLine(e.Index.ToString(CultureInfo.InvariantCulture));
                            p.StandardInput.Flush();
                            selected=true;
                            p.StandardInput.Close();
                            child=null;
                            p.Dispose();
                        }
                        catch { Stop(); }
                    };
                    menu.Items.Insert(insert++,item);
                }
                menu.Items.Insert(insert,BarItemMenu.MakeSeparator(owner));
                populated=true;
                // Keep the snapshot process alive only until selection/dismissal.
                return;
            }
            catch (Exception) { /* unsupported Windows build, timeout, closed menu: existing commands survive */ }
            finally
            {
                menu.Items.Remove(loading);
                // A populated native menu owns the helper until dismissal.
                if(!populated || closed) { if(!selected) Stop(); }
            }
        };
    }

}
