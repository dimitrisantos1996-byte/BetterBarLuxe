using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace BetterBarApp.Services;

// A single event-driven, session-only text history. No polling, files, logs,
// cloud sync, image capture or automatic paste. Capture only when at least
// one explicitly added clipboard widget is loaded.
internal sealed class ClipboardHistoryBuffer
{
    private readonly List<string> _entries = [];
    internal IReadOnlyList<string> Entries => _entries;
    internal const int MaxTextLength = 65536;
    internal void Remember(string? value, int limit)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxTextLength) return;
        _entries.RemoveAll(x => string.Equals(x, value, StringComparison.Ordinal));
        _entries.Insert(0, value);
        Trim(limit);
    }
    internal void Trim(int limit)
    {
        limit = Math.Clamp(limit, 1, 100);
        if (_entries.Count > limit) _entries.RemoveRange(limit, _entries.Count-limit);
    }
    internal void Clear() => _entries.Clear();
    internal static string Preview(string value)
    {
        // Limit preview allocation and flatten line breaks; the original
        // text stays intact for an explicit click-to-copy action.
        var sample = value.Length > 256 ? value[..256] + "…" : value;
        return sample.Replace("\r\n", " ").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
    }
}

internal static class ClipboardHistory
{
    private static readonly ClipboardHistoryBuffer Buffer = new();
    private static readonly Dictionary<Action,int> Clients = new();
    private static HwndSource? _source;
    private static DispatcherTimer? _retry;
    private static uint _lastSequence;
    private static uint _retrySequence;
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    internal static string[] Snapshot(int limit) => Buffer.Entries.Take(Math.Clamp(limit,1,100)).ToArray();
    internal static bool Available => _source != null;
    internal static void Subscribe(Action changed, int limit)
    {
        Clients[changed] = Math.Clamp(limit,1,100);
        if (_source != null) { Buffer.Trim(Clients.Values.Max()); return; }
        try
        {
            // HWND_MESSAGE: not visible, not in the taskbar or Alt-Tab.
            var parameters = new HwndSourceParameters("BBL clipboard listener")
                { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 };
            _source = new HwndSource(parameters);
            _source.AddHook(Hook);
            if (!AddClipboardFormatListener(_source.Handle))
            {
                Stop();
                return;
            }
            // Do not import clipboard data copied before the widget was enabled.
            _lastSequence = GetClipboardSequenceNumber();
        }
        catch (Exception) { Stop(); }
    }

    internal static void Unsubscribe(Action changed)
    {
        Clients.Remove(changed);
        if (Clients.Count != 0) { Buffer.Trim(Clients.Values.Max()); return; }
        Stop();
        // A panel rebuild can briefly unload every widget. Defer wiping the
        // session buffer until the dispatcher has finished that rebuild.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (Clients.Count == 0) Buffer.Clear();
        }));
    }

    private static void Stop()
    {
        _retry?.Stop();
        _retry = null;
        if (_source == null) return;
        try { RemoveClipboardFormatListener(_source.Handle); _source.RemoveHook(Hook); _source.Dispose(); }
        catch { }
        _source = null;
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && Clients.Count > 0)
        {
            var sequence = GetClipboardSequenceNumber();
            _retry?.Stop();
            Capture(sequence, true);
        }
        return IntPtr.Zero;
    }

    private static void Capture(uint sequence, bool allowRetry)
    {
        if (Clients.Count == 0 || sequence == _lastSequence || sequence != GetClipboardSequenceNumber()) return;
        try
        {
            var data = Clipboard.GetDataObject();
            if (data != null &&
                !data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) &&
                !data.GetDataPresent("CanIncludeInClipboardHistory", false) &&
                data.GetDataPresent(DataFormats.UnicodeText, false))
            {
                // Treat any explicit history-control marker conservatively:
                // do not capture it, even if the source's value is true.
                if (data.GetData(DataFormats.UnicodeText, false) is string value &&
                    sequence == GetClipboardSequenceNumber())
                    Buffer.Remember(value, Clients.Values.Max());
            }
            _lastSequence = sequence;
            Notify();
        }
        catch (ExternalException)
        {
            if (!allowRetry) return;
            _retrySequence = sequence;
            _retry ??= CreateRetry();
            _retry.Start();
        }
        catch { _lastSequence = sequence; }
    }

    private static DispatcherTimer CreateRetry()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => { timer.Stop(); Capture(_retrySequence, false); };
        return timer;
    }

    internal static void Clear() { Buffer.Clear(); Notify(); }
    private static void Notify()
    {
        foreach (var changed in Clients.Keys.ToArray()) changed();
    }
    internal static bool Copy(string value)
    {
        try { Clipboard.SetText(value); return true; }
        catch { return false; }
    }
}
