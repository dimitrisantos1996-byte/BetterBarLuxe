using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Services.Search;
using Microsoft.Win32;

namespace BetterBarApp.Windows;

/// <summary>
/// "Add Item" picker for a Launcher. Searches the same way a start menu with Apps, Settings and
/// Documents enabled would, and also offers <b>Browse</b> for a file the index would never surface
/// (an unindexed folder, a data file, a script). The caller reads <see cref="SelectedEntry"/> /
/// <see cref="SelectedFilePath"/> — both null when the dialog was cancelled — and turns the choice
/// into a shortcut via <see cref="QuickLaunchPins"/>.
/// </summary>
public partial class AddLauncherItemDialog : Window
{
    /// <summary>The chosen search result, or null when the user browsed for a file / cancelled.</summary>
    public SearchEntry? SelectedEntry { get; private set; }

    /// <summary>The file chosen via Browse, or null when a search result was picked / cancelled.</summary>
    public string? SelectedFilePath { get; private set; }

    // One shared index for the picker, kept warm between openings. StartSearchService indexes a
    // StartButtonItem, so the picker's configuration is expressed as one: a fixed Id means every
    // dialog reuses the same warm engine instead of re-crawling the shell each time.
    private static readonly StartButtonItem PickerItem = new()
    {
        Id                = new Guid("b7c1f0d2-3a4e-4c58-9d61-7f0e2a5b8c34"),
        SearchQuickLaunch = false,   // the launcher's own shortcuts aren't things to add to it
        SearchApps        = true,
        SearchSettings    = true,
        SearchDocuments   = true,
        SearchMaxResults  = 60,
    };

    private readonly StartSearchService _search = StartSearch.For(PickerItem);
    private readonly System.Windows.Threading.DispatcherTimer _debounce;
    private CancellationTokenSource? _iconCts;

    public AddLauncherItemDialog(Window? owner)
    {
        Owner = owner;
        InitializeComponent();

        _search.EnsureBuilding();
        _search.SnapshotChanged += OnIndexReady;

        _debounce = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _debounce.Tick += (_, _) => { _debounce.Stop(); RunSearch(); };

        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            StatusText.Text = _search.IsReady ? "Start typing to search." : "Building the search index…";
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _search.SnapshotChanged -= OnIndexReady;
        _debounce.Stop();
        _iconCts?.Cancel();
        base.OnClosed(e);
    }

    // The index finished building on a background thread — re-run whatever is typed.
    private void OnIndexReady() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        if (SearchBox.Text.Trim().Length > 0) RunSearch();
        else StatusText.Text = "Start typing to search.";
    });

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        // Arrow straight from the search box into the list, like the start menu does.
        switch (e.Key)
        {
            case Key.Down when ResultsList.Items.Count > 0:
                ResultsList.SelectedIndex = Math.Min(ResultsList.SelectedIndex + 1, ResultsList.Items.Count - 1);
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when ResultsList.Items.Count > 0:
                ResultsList.SelectedIndex = Math.Max(ResultsList.SelectedIndex - 1, 0);
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
                e.Handled = true;
                break;
        }
    }

    private void RunSearch()
    {
        _iconCts?.Cancel();

        var query = SearchBox.Text?.Trim() ?? "";
        if (query.Length == 0)
        {
            ResultsList.ItemsSource = null;
            StatusText.Text = "Start typing to search.";
            return;
        }

        var sections = _search.Search(query, maxPerSection: 20, maxGlobal: PickerItem.SearchMaxResults);
        if (sections == null)
        {
            ResultsList.ItemsSource = null;
            StatusText.Text = "Building the search index…";
            return;
        }

        _iconCts = new CancellationTokenSource();
        var ct   = _iconCts.Token;

        // Flat list (each row's subtitle names its source) rather than grouped sections, so every row
        // is selectable and Up/Down can never land on a header.
        var rows = new List<PickRow>();
        foreach (var section in sections)
            foreach (var entry in section.Items)
            {
                var row = new PickRow
                {
                    Entry  = entry,
                    Text   = entry.DisplayName,
                    Source = section.DisplayName,
                    Glyph  = EntryGlyph.For(entry.Kind),
                };
                rows.Add(row);
                LoadIconSta(row, ct);
            }

        ResultsList.ItemsSource   = rows;
        ResultsList.SelectedIndex = rows.Count > 0 ? 0 : -1;
        StatusText.Text = rows.Count == 0
            ? "No matches. Try Browse to pick a file directly."
            : rows.Count + " result(s). Double-click to add.";
    }

    // Same approach as the start menu: shell icon APIs need STA, one short-lived thread per row,
    // cancelled as a group when the result set changes.
    private void LoadIconSta(PickRow row, CancellationToken ct)
    {
        var entry      = row.Entry;
        var viaPidl    = entry.LaunchVia == LaunchKind.ShellItem;
        var target     = entry.LaunchTarget;
        var dispatcher = Dispatcher;
        var thread = new Thread(() =>
        {
            if (ct.IsCancellationRequested) return;
            BitmapSource? icon = null;
            try
            {
                icon = viaPidl
                    ? ShellIconService.GetIconFromIdList(Convert.FromBase64String(target), 32)
                    : ShellIconService.GetIcon(target, 32);
            }
            catch { }
            if (icon == null || ct.IsCancellationRequested) return;
            dispatcher.BeginInvoke(() => { if (!ct.IsCancellationRequested) row.Icon = icon; });
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title           = "Select a file to add",
            Filter          = "All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        if (!File.Exists(dlg.FileName)) return;

        SelectedFilePath = dlg.FileName;
        SelectedEntry    = null;
        DialogResult     = true;
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedItem is PickRow) Accept();
    }

    private void OK_Click(object sender, RoutedEventArgs e) => Accept();

    private void Accept()
    {
        if (ResultsList.SelectedItem is not PickRow row)
        {
            StatusText.Text = "Select a result first, or use Browse.";
            return;
        }
        SelectedEntry    = row.Entry;
        SelectedFilePath = null;
        DialogResult     = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>One selectable row: a result plus the source it came from.</summary>
    public sealed class PickRow : INotifyPropertyChanged
    {
        public SearchEntry Entry  { get; init; } = null!;
        public string      Text   { get; init; } = "";
        public string      Source { get; init; } = "";
        public string      Glyph  { get; init; } = "";

        private BitmapSource? _icon;
        public BitmapSource? Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                PropertyChanged?.Invoke(this, new(nameof(Icon)));
                PropertyChanged?.Invoke(this, new(nameof(GlyphVisibility)));
            }
        }

        /// <summary>The stand-in glyph hides as soon as the real icon arrives.</summary>
        public Visibility GlyphVisibility => _icon == null ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
