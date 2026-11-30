using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace BetterBarApp.Services;

/// <summary>Optional native Xenon PiP endpoint. The browser must advertise a
/// live per-PID local pipe; no browser launch, UI activation or remote debugging.
/// Never retry an indeterminate command through the accessibility route.</summary>
internal static class XenonPipBridge
{
    internal enum Outcome { Unavailable, Accepted, Indeterminate }
    internal const int MaxRequestBytes=4096, MaxResponseBytes=512;
    internal static string PipeName(uint pid)=>$"Xenon.NativePip.v1.{pid}";
    // Xenon retains Chromium's executable basename and may also advertise
    // Chrome's Windows media source ID. A verified per-PID Xenon endpoint,
    // not the executable basename, proves the capability.
    internal static bool IsCandidateProcess(string name) =>
        string.Equals(name,"xenon",StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name,"chrome",StringComparison.OrdinalIgnoreCase);
    internal static byte[]? EncodeRequest(string title)
    {
        if(string.IsNullOrWhiteSpace(title)) return null;
        var json=JsonSerializer.Serialize(new {version=1,action="enter-pip",title});
        var bytes=Encoding.UTF8.GetBytes(json+"\n");
        return bytes.Length<=MaxRequestBytes?bytes:null;
    }
    internal static Outcome ParseResponse(string line)
    {
        try
        {
            using var doc=JsonDocument.Parse(line);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object ||
                !root.TryGetProperty("version",out var version) ||
                version.ValueKind!=JsonValueKind.Number || !version.TryGetInt32(out int v) || v!=1 ||
                !root.TryGetProperty("status",out var status) || status.ValueKind!=JsonValueKind.String)
                return Outcome.Indeterminate;
            return status.GetString() switch
            {
                "accepted"=>Outcome.Accepted,
                "unavailable" or "ambiguous"=>Outcome.Unavailable,
                _=>Outcome.Indeterminate
            };
        }
        catch(JsonException) { return Outcome.Indeterminate; }
    }

    internal static async Task<(Outcome Outcome,string Detail)> TryEnterAsync(uint pid,string title,CancellationToken token)
    {
        var payload=EncodeRequest(title);
        if(pid==0) return (Outcome.Unavailable,"no unambiguous browser process");
        if(payload==null) return (Outcome.Unavailable,"missing or oversized media title");
        bool mayHaveSent=false;
        try
        {
            using var target=Process.GetProcessById(checked((int)pid));
            using var current=Process.GetCurrentProcess();
            if(!IsCandidateProcess(target.ProcessName) ||
                target.SessionId!=current.SessionId || target.HasExited)
                return (Outcome.Unavailable,"unexpected process or Windows session");
            using var pipe=new NamedPipeClientStream(".",PipeName(pid),PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(100,token).ConfigureAwait(false);
            // The PID in the name is not sufficient proof of server identity.
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint actual)||actual!=pid||
                target.HasExited) return (Outcome.Unavailable,"pipe server PID verification failed");
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMilliseconds(850));
            var ct=deadline.Token;
            ct.ThrowIfCancellationRequested();
            // A partial write can already have been received by the server.
            mayHaveSent=true;
            await pipe.WriteAsync(payload.AsMemory(),ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
            var bytes=new byte[MaxResponseBytes];
            int length=0;
            while(length<bytes.Length)
            {
                int read=await pipe.ReadAsync(bytes.AsMemory(length,bytes.Length-length),ct).ConfigureAwait(false);
                if(read==0) return (Outcome.Indeterminate,"endpoint closed without a complete reply");
                int newline=Array.IndexOf(bytes,(byte)10,length,read);
                length+=read;
                if(newline>=0)
                {
                    var outcome=ParseResponse(new UTF8Encoding(false,true).GetString(bytes,0,newline));
                    return (outcome,outcome switch
                    {
                        Outcome.Accepted=>"verified Xenon endpoint accepted",
                        Outcome.Unavailable=>"verified Xenon endpoint declined or found ambiguous media",
                        _=>"verified Xenon endpoint returned an invalid response"
                    });
                }
            }
            return (Outcome.Indeterminate,"response exceeded size limit");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or
            OperationCanceledException or TimeoutException or ArgumentException or InvalidOperationException or
            System.ComponentModel.Win32Exception)
        {
            return (mayHaveSent?Outcome.Indeterminate:Outcome.Unavailable,
                (mayHaveSent?"after dispatch: ":"before dispatch: ")+ex.GetType().Name);
        }
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint serverProcessId);
}
