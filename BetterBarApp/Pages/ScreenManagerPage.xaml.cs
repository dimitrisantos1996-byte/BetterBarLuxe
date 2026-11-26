using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

public partial class ScreenManagerPage : Page
{
    public sealed record MonitorOption(string Device,string Label);
    public sealed class ScreenRow
    {
        public int Number { get; init; }
        public string SlotLabel => ScreenService.DefaultLabel(Number);
        public string Name { get; set; } = "";
        public string Device { get; set; } = "";
        public List<MonitorOption> Options { get; init; } = new();
    }
    private List<ScreenRow> _rows = new();

    public ScreenManagerPage()
    {
        InitializeComponent();
        PageScrolling.Attach(PageScroll,GetType().Name);
        Loaded += (_, _) => Reload();
        Reload();
    }

    private void Reload()
    {
        ScreenService.Detect();
        var names=MonitorFriendlyNames.Read();
        var monitors=ScreenService.AvailableMonitors.Select(m=>new MonitorOption(m.DeviceName,
            $"{names.GetValueOrDefault(m.DeviceName) ?? m.DeviceName} · {m.Bounds.Width} × {m.Bounds.Height}"+
            (names.ContainsKey(m.DeviceName)?$" · {m.DeviceName.Replace(@"\\.\","")}":"")+
            (m.IsPrimary?" · Windows primary":""))).ToList();
        _rows=ScreenService.EditableAssignments().Select(a=>
        {
            var options=monitors.ToList();
            if (!options.Any(m=>string.Equals(m.Device,a.DeviceName,StringComparison.OrdinalIgnoreCase)))
                options.Add(new MonitorOption(a.DeviceName,a.DeviceName+" · Disconnected"));
            return new ScreenRow { Number=a.Number,Name=a.Name,Device=a.DeviceName,Options=options };
        }).ToList();
        ScreenRows.ItemsSource=_rows;
    }

    private void Identify_Click(object sender,RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } owner) ScreenIdentifyOverlay.Shared.Show(owner);
    }

    private void Refresh_Click(object sender,RoutedEventArgs e)
    {
        Reload();
        StatusText.Text="Monitor list refreshed; unapplied edits discarded.";
    }

    private void Apply_Click(object sender,RoutedEventArgs e)
    {
        if (_rows.Any(r=>string.IsNullOrWhiteSpace(r.Device)) ||
            _rows.Select(r=>r.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=_rows.Count)
        { StatusText.Text="Assign each screen to a different monitor before applying."; return; }
        var assignments=_rows.Select(r=>new ScreenAssignment(r.Number,
            string.IsNullOrWhiteSpace(r.Name)?ScreenService.DefaultLabel(r.Number):r.Name.Trim(),r.Device)).ToArray();
        if (assignments.Select(a=>a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=assignments.Length)
        { StatusText.Text="Use a different name for each screen."; return; }
        ScreenService.ApplyAssignments(assignments);
        Reload();
        Identify_Click(sender,e);
        StatusText.Text="Screen assignments saved.";
    }

    private void Reset_Click(object sender,RoutedEventArgs e)
    {
        if (MessageBox.Show("Restore layout-based screen numbering and remove custom names? Bars will follow the restored assignments.",
            "Screen Manager",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        ScreenService.ApplyAssignments(Array.Empty<ScreenAssignment>());
        Reload();
        Identify_Click(sender,e);
        StatusText.Text="Automatic screen assignments restored.";
    }
}