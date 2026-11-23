using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Services.Search;

namespace BetterBarApp.Windows;

public partial class StartMenuWindow : Window
{
    private readonly StartButtonItem _item;

    /// <summary>
    /// When true, the window does NOT auto-close on Deactivated. Used by the
    /// settings dialog so the menu stays visible while the user tweaks values.
    /// </summary>
    public bool Pinned { get; set; }

    // Suppresses Deactivated→Close while a nested modal (shell menu or rename dialog)
    // is open and our window has temporarily lost focus.
    private bool _suppressClose;

    // ── Dependency properties bound by the item template (live) ──────────────────

    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.Register(nameof(IconSize), typeof(double), typeof(StartMenuWindow),
            new PropertyMetadata(24.0));
    public static readonly DependencyProperty IconMarginProperty =
        DependencyProperty.Register(nameof(IconMargin), typeof(Thickness), typeof(StartMenuWindow),
            new PropertyMetadata(new Thickness(4)));
    public static readonly DependencyProperty TextMarginProperty =
        DependencyProperty.Register(nameof(TextMargin), typeof(Thickness), typeof(StartMenuWindow),
            new PropertyMetadata(new Thickness(4)));
    public static readonly DependencyProperty TextSizeProperty =
        DependencyProperty.Register(nameof(TextSize), typeof(double), typeof(StartMenuWindow),
            new PropertyMetadata(13.0));
    public static readonly DependencyProperty MaxTextWidthProperty =
        DependencyProperty.Register(nameof(MaxTextWidth), typeof(double), typeof(StartMenuWindow),
            new PropertyMetadata(240.0));

    public double    IconSize    { get => (double)GetValue(IconSizeProperty);    set => SetValue(IconSizeProperty, value); }
    public Thickness IconMargin  { get => (Thickness)GetValue(IconMarginProperty); set => SetValue(IconMarginProperty, value); }
    public Thickness TextMargin  { get => (Thickness)GetValue(TextMarginProperty); set => SetValue(TextMarginProperty, value); }
    public double    TextSize    { get => (double)GetValue(TextSizeProperty);    set => SetValue(TextSizeProperty, value); }
    public double    MaxTextWidth{ get => (double)GetValue(MaxTextWidthProperty); set => SetValue(MaxTextWidthProperty, value); }

    // This button's private search engine (created/kept warm by the registry).
    private readonly StartSearchService _search;

    public StartMenuWindow(StartButtonItem item, Window owner)
    {
        _item   = item;
        _search = StartSearch.For(item);
        Owner   = owner;
        InitializeComponent();
        // Floor the height here so EVERY path (live menu and the settings preview) keeps room for
        // search results, even with an empty icon list. The live caller may further clamp it to the
        // screen edge via MaxHeight.
        Width     = Math.Max(360, _item.MenuWidth);
        Height    = Math.Max(240, _item.MenuHeight);   // the caller clamps this to the screen edge
        Loaded   += OnLoaded;
    }

    /// <summary>
    /// Pins the panel's BOTTOM edge to <paramref name="bottomLogical"/> — used when the bar is at the
    /// bottom of the screen and the menu therefore opens upward. The panel is a fixed size, so this is
    /// a one-shot placement: nothing resizes afterwards, and the header can't bob.
    /// </summary>
    public void SetBottomAnchor(double bottomLogical) => Top = bottomLogical - Height;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowSignedInUser();
        BuildPowerRow();
        AllApps.Warm();   // crawl now, in the background, so the All Applications pane opens instantly
        Refresh();
        ShowPane(Pane.Favorites);   // Favorites is what the menu opens on
        SearchBox.Focus();
        SearchBox.SelectAll();

        // ListBox / Selector class handlers may mark mouse events as Handled before
        // a XAML-attribute handler would see them. AddHandler with handledEventsToo
        // lets us observe the event regardless. Hook DOWN, UP, and the bubble forms
        // so whichever phase fires first, we catch it.
        IconList.AddHandler(PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(OnAnyRightClick), handledEventsToo: true);
        IconList.AddHandler(PreviewMouseRightButtonUpEvent,
            new MouseButtonEventHandler(OnAnyRightClick),   handledEventsToo: true);
        IconList.AddHandler(MouseRightButtonDownEvent,
            new MouseButtonEventHandler(OnAnyRightClick),   handledEventsToo: true);
        IconList.AddHandler(MouseRightButtonUpEvent,
            new MouseButtonEventHandler(OnAnyRightClick),   handledEventsToo: true);

        // ── Type-to-find search wiring (always on) ──
        // Front layer = the one currently shown; back layer is rendered then faded in.
        _frontScroller = ResultsScrollerA; _frontList = ResultsListA;
        _backScroller  = ResultsScrollerB; _backList  = ResultsListB;

        _search.EnsureBuilding();
        _search.SnapshotChanged += OnIndexReady;
        _searchDebounce = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _searchDebounce.Tick += (_, _) => { _searchDebounce!.Stop(); RunSearch(); };
        SearchBox.TextChanged    += (_, _) => { UpdateSearchAdornments(); _searchDebounce!.Stop(); _searchDebounce!.Start(); };
        SearchBox.PreviewKeyDown += SearchBox_PreviewKeyDown;
        SearchBox.ContextMenu     = BuildSearchBoxMenu();
        UpdateSearchAdornments();

        // Arrow-key travel between the search box, the Favorites pane, the nav column and the
        // power row.
        IconList.PreviewKeyDown += IconList_NavKeyDown;
        NavPanel.PreviewKeyDown += Nav_KeyDown;
        PowerButtons.PreviewKeyDown += Power_KeyDown;

        // Favorites highlights the SELECTED tile, which would otherwise sit there looking active
        // after the arrow keys have carried focus off to the search box or the nav column. Drop the
        // selection whenever focus leaves the pane entirely. (IsKeyboardFocusWithin, not
        // LostKeyboardFocus: the latter also bubbles up from tile to tile while moving INSIDE it.)
        IconList.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (!(bool)e.NewValue) IconList.SelectedIndex = -1;
        };
    }

    // Search box right-click: standard editing commands + a manual index reload (spec §7.5).
    private System.Windows.Controls.ContextMenu BuildSearchBoxMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Cut",    Command = ApplicationCommands.Cut });
        menu.Items.Add(new MenuItem { Header = "Copy",   Command = ApplicationCommands.Copy });
        menu.Items.Add(new MenuItem { Header = "Paste",  Command = ApplicationCommands.Paste });
        menu.Items.Add(new Separator());
        var reload = new MenuItem { Header = "Reload search index" };
        reload.Click += (_, _) => _search.Reload();
        menu.Items.Add(reload);
        return menu;
    }

    private bool _menuShownForCurrentClick;

    private void OnAnyRightClick(object sender, MouseButtonEventArgs e)
    {
        if (_menuShownForCurrentClick) return;

        var node = e.OriginalSource as DependencyObject;
        while (node != null && node is not ListBoxItem)
            node = VisualTreeHelper.GetParent(node);
        if (node is not ListBoxItem lbi || lbi.DataContext is not IconEntry entry)
            return;

        _menuShownForCurrentClick = true;   // released when the menu closes (see NewItemMenu)
        e.Handled = true;
        ShowIconEntryMenu(entry, lbi);
    }

    /// <summary>
    /// Re-reads the item's settings, updates dependency properties (so the template
    /// re-binds), and rebuilds the icon list. Safe to call while the window is open.
    /// </summary>
    public void Refresh()
    {
        IconSize     = _item.IconSize;
        IconMargin   = new Thickness(_item.IconMargin);
        TextMargin   = new Thickness(_item.TextMargin);
        TextSize     = _item.TextSize;
        MaxTextWidth = _item.MaxTextWidth;
        Width        = Math.Max(360, _item.MenuWidth);
        BuildPowerRow();      // a toggled-off last action removes the row outright
        ApplyFavoritesView();
        BuildIconList();
    }

    // ── Icon list ────────────────────────────────────────────────────────────────

    public class IconEntry : INotifyPropertyChanged
    {
        public string Path { get; init; } = string.Empty;

        private BitmapSource? _icon;
        public BitmapSource? Icon
        {
            get => _icon;
            set { _icon = value; PropertyChanged?.Invoke(this, new(nameof(Icon))); }
        }

        private string _displayName = string.Empty;
        public string DisplayName
        {
            get => _displayName;
            set { _displayName = value; PropertyChanged?.Invoke(this, new(nameof(DisplayName))); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly List<IconEntry> _entries = [];

    private void BuildIconList()
    {
        _entries.Clear();
        IconList.ItemsSource = null;

        // A start button always has a quick-launch folder; one is allocated in app data on first use.
        if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();

        if (string.IsNullOrWhiteSpace(_item.SourceDirectory) ||
            !Directory.Exists(_item.SourceDirectory))
        {
            return;
        }

        MigrateLegacyMetadata();

        // Per-file name/hide lives in companion .bbr files (see IconSidecar). Skip
        // the .bbr files themselves and anything marked hidden.
        var allFiles  = Directory.GetFiles(_item.SourceDirectory)
            .Where(p => !IconSidecar.IsSidecar(p) && !IconSidecar.IsHidden(p))
            .ToList();
        var inOrder   = _item.IconOrder.Where(allFiles.Contains).ToList();
        var remainder = allFiles.Except(inOrder).OrderBy(System.IO.Path.GetFileName).ToList();

        foreach (var path in inOrder.Concat(remainder))
        {
            var entry = new IconEntry
            {
                Path        = path,
                DisplayName = ResolveDisplayName(path),
            };
            _entries.Add(entry);
            LoadIconSta(entry, path);
        }

        IconList.ItemsSource = _entries;
    }

    private void PersistOrder()
    {
        _item.IconOrder = _entries.Select(e => e.Path).ToList();
        SettingsService.Save();
    }

    private static string ResolveDisplayName(string path) =>
        IconSidecar.GetName(path) ?? System.IO.Path.GetFileNameWithoutExtension(path);

    // One-time move of pre-.bbr per-item overrides into companion files, so existing
    // renames/hides aren't lost. Clears the legacy fields and persists once.
    private void MigrateLegacyMetadata()
    {
        if (_item.NameOverrides.Count == 0 && _item.HiddenFiles.Count == 0) return;

        foreach (var (path, name) in _item.NameOverrides)
            if (!string.IsNullOrEmpty(name)) IconSidecar.SetName(path, name);
        foreach (var path in _item.HiddenFiles)
            IconSidecar.SetHide(path, true);

        _item.NameOverrides.Clear();
        _item.HiddenFiles.Clear();
        SettingsService.Save();
    }

    private void LoadIconSta(IconEntry entry, string path)
    {
        var dispatcher = Dispatcher;
        var sizePx     = Math.Max(16, _item.IconSize * 2); // request crisp icons for HiDPI
        var thread     = new Thread(() =>
        {
            BitmapSource? icon = null;
            try { icon = ShellIconService.GetIcon(path, sizePx); } catch { }
            if (icon != null)
                dispatcher.BeginInvoke(() => entry.Icon = icon);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    // ── Window dismissal ─────────────────────────────────────────────────────────

    private bool _closing;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;   // so a deactivation during close doesn't re-enter Close()
        _search.SnapshotChanged -= OnIndexReady;
        _iconCts?.Cancel();
        base.OnClosing(e);
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        // Launching an item (or any close) steals foreground, firing Deactivated
        // mid-close — calling Close() again throws "while a Window is closing".
        if (Pinned || _suppressClose || _closing) return;
        Close();
    }

    // ── Hooks ────────────────────────────────────────────────────────────────────

    private void IconList_SelectionChanged(object sender, SelectionChangedEventArgs e) { }


    // ── Type-to-find search ──────────────────────────────────────────────────────
    private System.Windows.Threading.DispatcherTimer? _searchDebounce;
    private List<SearchRow> _resultRows = [];
    private int _highlightIndex = -1;   // index into _resultRows of the highlighted item
    // Cancels in-flight icon loads when the result set changes (spec §9.4 / §13.4).
    private CancellationTokenSource? _iconCts;
    // Cancels an in-flight path enumeration when the query changes.
    private CancellationTokenSource? _pathCts;
    private bool   _pathMode;          // showing a filesystem listing (vs. the index)
    private string _pathDir = "";      // the folder currently being listed in path mode

    // Double-buffered result layers: _front is what's on screen; a new result set is
    // built into _back (still invisible), then we cross-fade so no empty frame shows.
    private System.Windows.Controls.ScrollViewer _frontScroller = null!, _backScroller = null!;
    private System.Windows.Controls.ItemsControl _frontList = null!, _backList = null!;
    private bool _showingResults;

    // Index finished building (raised off-thread): re-run if we're showing "loading".
    private void OnIndexReady() => Dispatcher.BeginInvoke(() =>
    {
        if (LoadingText.Visibility == Visibility.Visible && SearchBox.Text.Trim().Length > 0)
            RunSearch();
    });

    private void RunSearch()
    {
        if (string.IsNullOrWhiteSpace(SearchBox.Text)) { ShowBrowse(); return; }

        int max = Math.Max(1, _item.SearchMaxResults);

        // Path mode: if the text reads as a drive (C:\) or UNC (\\srv\) path, list the
        // files/folders there instead of the normal sources.
        if (PathSearch.TryParse(SearchBox.Text, out var dir, out var filter))
        {
            RunPathSearch(dir, filter, max);
            return;
        }
        _pathMode = false;
        _pathCts?.Cancel();   // leaving path mode → abandon any in-flight enumeration

        // The engine only built the sources this button enabled, so every source in
        // its snapshot is in scope — no per-query source filter needed here.
        var sections = _search.Search(SearchBox.Text, Math.Min(20, max), max);

        if (sections == null)   // index not ready yet → cold-start state (spec §10.1)
        {
            BrowseRoot.Visibility     = Visibility.Collapsed;
            _frontScroller.Visibility = Visibility.Collapsed;
            _backScroller.Visibility  = Visibility.Collapsed;
            LoadingText.Visibility    = Visibility.Visible;
            _showingResults           = false;
            return;
        }

        BrowseRoot.Visibility  = Visibility.Collapsed;
        LoadingText.Visibility = Visibility.Collapsed;
        _showingResults        = true;
        BuildResultRows(sections);
    }

    // Path mode: enumerate the typed folder off-thread (UNC shares can be slow), then
    // show just those entries — no other sources. Cancels if the query changes.
    private void RunPathSearch(string dir, string filter, int max)
    {
        BrowseRoot.Visibility  = Visibility.Collapsed;
        LoadingText.Visibility = Visibility.Collapsed;
        _showingResults        = true;
        _pathMode              = true;
        _pathDir               = dir;

        _pathCts?.Cancel();
        _pathCts = new CancellationTokenSource();
        var ct = _pathCts.Token;

        Task.Run(() =>
        {
            var entries = PathSearch.Enumerate(dir, filter, max, ct);
            if (ct.IsCancellationRequested) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (ct.IsCancellationRequested) return;
                // No auto-selection in path mode — the user selects by arrowing.
                BuildResultRows(new[] { new SearchSection("path", dir, entries) }, autoSelect: false);
            });
        }, ct);
    }

    /// <summary>Search text cleared: put the header's panes, and the power row, back.</summary>
    private void ShowBrowse()
    {
        _iconCts?.Cancel();
        _pathCts?.Cancel();
        _showingResults = false;
        _pathMode       = false;

        // Reset both layers to a clean, collapsed baseline.
        foreach (var sc in new[] { ResultsScrollerA, ResultsScrollerB })
        {
            sc.BeginAnimation(OpacityProperty, null);
            sc.Opacity          = 1;
            sc.Visibility       = Visibility.Collapsed;
            sc.IsHitTestVisible = true;
        }
        ResultsListA.ItemsSource = null;
        ResultsListB.ItemsSource = null;
        _frontScroller = ResultsScrollerA; _frontList = ResultsListA;
        _backScroller  = ResultsScrollerB; _backList  = ResultsListB;

        LoadingText.Visibility = Visibility.Collapsed;
        BrowseRoot.Visibility  = Visibility.Visible;
        _resultRows.Clear();
        _highlightIndex = -1;
    }

    private void BuildResultRows(IReadOnlyList<SearchSection> sections, bool autoSelect = true)
    {
        // New result set → abandon the previous set's in-flight icon loads.
        _iconCts?.Cancel();
        _iconCts = new CancellationTokenSource();
        var ct = _iconCts.Token;

        // Build the new rows and render them into the BACK (invisible) layer; the
        // cross-fade then reveals it without the on-screen list ever going empty.
        // The search box sits at the BOTTOM of the panel, so the list reads upward from it: the
        // strongest match is the row directly above the box. That means reversing the SECTION order
        // (best section nearest the box) and the ITEMS inside each one (best item at the bottom of
        // its block) — but each header is still emitted first, so it sits ABOVE the items it labels.
        //
        //     Apps          <- weakest section, furthest from the box
        //       D
        //       C
        //     Popular
        //       B
        //       A           <- strongest match, directly above the search box
        //
        // Arrowing up from A therefore walks A, B, C, D: the engine's ranking, exactly.
        var rows = new List<SearchRow>();
        foreach (var section in Enumerable.Reverse(sections))
        {
            rows.Add(new SearchRow { IsHeader = true, Text = section.DisplayName });
            foreach (var entry in Enumerable.Reverse(section.Items))
            {
                var row = new SearchRow { Entry = entry, Text = entry.DisplayName, Glyph = EntryGlyph.For(entry.Kind) };
                rows.Add(row);
                LoadResultIconSta(row, ct);
            }
        }

        if (rows.Count == 0)
            rows.Add(new SearchRow { IsHeader = true, Text = "No results" });

        _resultRows = rows;

        // Prepare the back layer: VISIBLE (so it actually lays out — a Collapsed element
        // doesn't measure/arrange) but fully transparent and inert. UpdateLayout realizes
        // the item containers now, so the fade reveals a complete list, not an empty box.
        _backScroller.IsHitTestVisible = false;
        _backScroller.BeginAnimation(OpacityProperty, null);
        _backScroller.Opacity    = 0;
        _backScroller.Visibility = Visibility.Visible;
        _backList.ItemsSource    = rows;
        _backScroller.UpdateLayout();
        _backScroller.ScrollToBottom();   // the list is anchored to the search box at the bottom

        _highlightIndex = -1;
        // Auto-select the best result (spec §9.3) — now the LAST row, next to the search box, so
        // Enter still launches the top hit and Up walks further into the list. In path-browsing mode
        // there is NO default selection: the user selects by arrowing.
        if (autoSelect) SetHighlight(NextItemRow(_resultRows.Count, -1));
        CrossFadeToBack();
    }

    // Cross-fade the freshly-rendered (transparent) back layer over the current front
    // layer, then swap roles. With fade = 0 it's an instant swap. Robust against rapid
    // retyping: a layer being faded out is only collapsed once it's *still* the back.
    private void CrossFadeToBack()
    {
        var newFront = _backScroller;   // populated + laid out at opacity 0 by the caller
        var oldFront = _frontScroller;

        int ms = _item.SearchFadeMs;
        if (ms <= 0)
        {
            newFront.BeginAnimation(OpacityProperty, null);
            oldFront.BeginAnimation(OpacityProperty, null);
            newFront.Opacity    = 1;
            oldFront.Opacity    = 0;
            oldFront.Visibility = Visibility.Collapsed;
        }
        else
        {
            var dur     = new Duration(TimeSpan.FromMilliseconds(ms));
            var fadeIn  = new System.Windows.Media.Animation.DoubleAnimation(0, 1, dur);
            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(oldFront.Opacity, 0, dur);
            // Collapse the old layer once faded out — unless a newer retype has made it
            // the front again (in which case it must stay visible).
            fadeOut.Completed += (_, _) =>
            {
                if (oldFront == _backScroller) oldFront.Visibility = Visibility.Collapsed;
            };
            newFront.BeginAnimation(OpacityProperty, fadeIn);
            oldFront.BeginAnimation(OpacityProperty, fadeOut);
        }

        newFront.IsHitTestVisible = true;
        oldFront.IsHitTestVisible = false;

        // Swap roles: the layer we revealed is now the front.
        _frontScroller = newFront; _backScroller = oldFront;
        (_frontList, _backList) = (_backList, _frontList);
    }

    // Next/previous row that is an actual item (skips section headers); -1 if none.
    private int NextItemRow(int from, int dir)
    {
        for (int i = from + dir; i >= 0 && i < _resultRows.Count; i += dir)
            if (_resultRows[i].Entry != null) return i;
        return -1;
    }

    private void SetHighlight(int index, bool scrollIntoView = false)
    {
        if (index == _highlightIndex) return;
        if (_highlightIndex >= 0 && _highlightIndex < _resultRows.Count)
            _resultRows[_highlightIndex].IsHighlighted = false;
        _highlightIndex = index;
        if (_highlightIndex >= 0 && _highlightIndex < _resultRows.Count)
            _resultRows[_highlightIndex].IsHighlighted = true;
        if (scrollIntoView) ScrollHighlightIntoView();
    }

    // Keep the keyboard-highlighted row visible: scroll the (visible) results layer so the selected
    // item comes into view when arrowing past the top or bottom edge. The results list uses a non-
    // virtualizing StackPanel, so every item container is realized; BringIntoView on it bubbles a
    // RequestBringIntoView that the wrapping ScrollViewer honors (minimal scroll, both directions).
    private void ScrollHighlightIntoView()
    {
        if (_highlightIndex < 0 || _highlightIndex >= _resultRows.Count) return;
        if (_frontList?.ItemContainerGenerator.ContainerFromIndex(_highlightIndex) is FrameworkElement fe)
            fe.BringIntoView();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool showingResults = _showingResults;
        switch (e.Key)
        {
            case Key.Down when showingResults:
                { int n = NextItemRow(_highlightIndex, +1); if (n >= 0) SetHighlight(n, scrollIntoView: true); e.Handled = true; break; }
            case Key.Up when showingResults:
                { int n = NextItemRow(_highlightIndex, -1); if (n >= 0) SetHighlight(n, scrollIntoView: true); e.Handled = true; break; }
            // Not searching: Up leaves the box and moves into what is on show above it.
            case Key.Up:
                if (_pane != Pane.Favorites || !FocusFavorites()) FocusNav(0);
                e.Handled = true;
                break;
            case Key.Enter:
                if (!showingResults) break;
                var hl = (_highlightIndex >= 0 && _highlightIndex < _resultRows.Count)
                    ? _resultRows[_highlightIndex].Entry : null;
                if (_pathMode)
                {
                    if (hl is { Kind: EntryKind.Folder })
                        DrillIntoFolder(hl);              // 1st Enter on a folder: descend
                    else if (hl != null)
                        LaunchSearchEntry(hl);            // a file: open it
                    else
                        OpenInExplorer(_pathDir);         // nothing selected: open the folder
                    e.Handled = true;
                }
                else if (hl != null)
                {
                    LaunchSearchEntry(hl);
                    e.Handled = true;
                }
                break;
            case Key.Escape:
                if (SearchBox.Text.Length > 0) { _searchDebounce?.Stop(); SearchBox.Clear(); ShowBrowse(); }
                else if (!Pinned) Close();
                e.Handled = true;
                break;
        }
    }

    private void ResultItem_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchRow { Entry: { } entry }) return;
        if (_pathMode && entry.Kind == EntryKind.Folder) DrillIntoFolder(entry);  // browse into it
        else LaunchSearchEntry(entry);
    }

    private void ResultItem_Hover(object sender, MouseEventArgs e)
    {
        // Mouse takes over the highlight (spec §11.3); guard avoids redundant churn.
        if ((sender as FrameworkElement)?.DataContext is SearchRow { IsHeader: false } row && !row.IsHighlighted)
            SetHighlight(_resultRows.IndexOf(row));
    }

    private void LaunchSearchEntry(SearchEntry entry)
    {
        try { Launcher.Launch(entry); _search.RecordLaunch(entry, SearchBox.Text); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not launch:\n" + ex.Message,
                "BetterBar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!Pinned) Close();
    }

    // Path mode: descend into the highlighted folder by appending it to the search box
    // and re-enumerating in place (no menu close, stays in path mode).
    private void DrillIntoFolder(SearchEntry folder)
    {
        var path = folder.LaunchTarget;
        if (!path.EndsWith("\\", StringComparison.Ordinal)) path += "\\";
        SearchBox.Text = path;
        SearchBox.CaretIndex = path.Length;
        _searchDebounce?.Stop();   // re-run immediately rather than after the debounce
        RunSearch();
    }

    // Path mode: open the current folder in Explorer (Enter with no item selected).
    private void OpenInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open:\n" + ex.Message,
                "BetterBar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!Pinned) Close();
    }

    // Loads the same icon Explorer would show. LaunchTarget is a file path or a
    // shell parsing name (AppsFolder / Control Panel) — both resolve via the shell
    // image factory. ms-settings: URIs return null and keep the category glyph.
    private void LoadResultIconSta(SearchRow row, CancellationToken ct)
    {
        var entry = row.Entry;
        if (entry == null) return;

        var target     = entry.LaunchTarget;
        var viaPidl    = entry.LaunchVia == LaunchKind.ShellItem;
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

    public sealed class SearchRow : INotifyPropertyChanged
    {
        public bool        IsHeader { get; init; }
        public string      Text     { get; init; } = "";
        public string      Glyph    { get; init; } = "";
        public SearchEntry? Entry   { get; init; }

        private bool _hl;
        public bool IsHighlighted { get => _hl; set { _hl = value; Notify(nameof(IsHighlighted)); } }

        private BitmapSource? _icon;
        public BitmapSource? Icon { get => _icon; set { _icon = value; Notify(nameof(Icon)); } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify(string n) => PropertyChanged?.Invoke(this, new(n));
    }

    // -- Identity, navigation, panes and the power row --------------------------

    /// <summary>Which browse pane the navigation column is currently showing.</summary>
    private enum Pane { Favorites, AllApps }

    private Pane _pane = Pane.Favorites;

    private void ShowSignedInUser()
    {
        var name = Environment.UserName;
        UserName.Text      = name;
        AvatarInitial.Text = string.IsNullOrEmpty(name) ? "?" : char.ToUpperInvariant(name[0]).ToString();
    }

    private void ShowPane(Pane pane)
    {
        _pane = pane;
        // The nav template keys its selected look off Tag, so only the two PANES ever light up --
        // Help and Settings are actions that leave the menu, not places you can be.
        NavFavorites.Tag = pane == Pane.Favorites ? "Selected" : null;
        NavAllApps.Tag   = pane == Pane.AllApps   ? "Selected" : null;

        IconList.Visibility        = pane == Pane.Favorites ? Visibility.Visible : Visibility.Collapsed;
        AllAppsScroller.Visibility = pane == Pane.AllApps   ? Visibility.Visible : Visibility.Collapsed;

        if (pane == Pane.AllApps) LoadAllApps();
        else AllAppsLoading.Visibility = Visibility.Collapsed;
    }

    private void NavFavorites_Click(object sender, RoutedEventArgs e) => ShowPane(Pane.Favorites);
    private void NavAllApps_Click(object sender, RoutedEventArgs e)   => ShowPane(Pane.AllApps);

    // Help and Settings act and dismiss, the way clicking a result does.
    private void NavHelp_Click(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(() => SettingsWindow.ShowPage(typeof(Pages.HelpPage)));
        if (!Pinned) Close();
    }

    private void NavSettings_Click(object sender, RoutedEventArgs e)
    {
        // Windows' own Settings. BetterBar's own settings stay on the bar's right-click menu.
        try { Process.Start(new ProcessStartInfo("ms-settings:") { UseShellExecute = true }); }
        catch { }
        if (!Pinned) Close();
    }

    /// <summary>
    /// Builds the bottom row from the enabled actions. With none enabled the row -- separator
    /// included -- is dropped entirely rather than left as an empty strip.
    /// </summary>
    private void BuildPowerRow()
    {
        PowerButtons.Children.Clear();


        if (_item.ShowSleep)     Add("Sleep",     Wpf.Ui.Controls.SymbolRegular.WeatherMoon24,    PowerActions.Sleep);
        // Hibernate is hidden outright on machines where it is turned off, rather than offered
        // as a button that would silently do nothing.
        if (_item.ShowHibernate &&
            PowerActions.HibernateAvailable)
                                 Add("Hibernate", Wpf.Ui.Controls.SymbolRegular.Sleep24,          PowerActions.Hibernate);
        if (_item.ShowRestart)   Add("Restart",   Wpf.Ui.Controls.SymbolRegular.ArrowClockwise24, PowerActions.Reboot);
        if (_item.ShowShutDown)  Add("Shut Down", Wpf.Ui.Controls.SymbolRegular.Power24,          PowerActions.Shutdown);
        if (_item.ShowLogOut)    Add("Log Out",   Wpf.Ui.Controls.SymbolRegular.SignOut24,        PowerActions.LogOff);
        if (_item.ShowLock)      Add("Lock",      Wpf.Ui.Controls.SymbolRegular.LockClosed24,     PowerActions.Lock);

        void Add(string label, Wpf.Ui.Controls.SymbolRegular symbol, Action action)
        {
            var icon = new Wpf.Ui.Controls.SymbolIcon
            {
                Symbol   = symbol,
                FontSize = 16,
                Margin   = new Thickness(0, 0, 8, 0),
            };
            icon.SetResourceReference(Control.ForegroundProperty, "TaskBtnFg");

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(icon);
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TaskBtnFg");
            content.Children.Add(text);

            var btn = new Button { Content = content, Margin = new Thickness(4, 0, 0, 0) };
            if (TryFindResource("PowerButton") is Style style) btn.Style = style;
            btn.Click += (_, _) =>
            {
                // Close first: the action tears the session down, and a menu left on screen through
                // that is the last thing the user sees.
                if (!Pinned) Close();
                action();
            };
            PowerButtons.Children.Add(btn);
        }

        // Nothing enabled (or the only thing enabled was an unavailable Hibernate) → no row at all.
        PowerRow.Visibility = PowerButtons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // -- All Applications --------------------------------------------------------
    // A flat A-Z list with letter headings. Windows exposes no application taxonomy to group by
    // (see AllApps for what the shell actually offers), which is also why Windows' own All apps
    // list is alphabetical.

    private bool _allAppsLoaded;
    private List<SearchRow> _allAppRows = [];
    private CancellationTokenSource? _allAppsCts;

    private void LoadAllApps()
    {
        if (_allAppsLoaded) return;
        _allAppsLoaded = true;

        AllAppsLoading.Visibility = Visibility.Visible;
        _ = AllApps.GetAsync().ContinueWith(t =>
        {
            var apps = t.IsCompletedSuccessfully ? t.Result : Array.Empty<SearchEntry>();
            Dispatcher.BeginInvoke(() =>
            {
                if (_closing) return;
                BuildAllAppRows(apps);
                AllAppsLoading.Visibility = Visibility.Collapsed;
            });
        });
    }

    private void BuildAllAppRows(IReadOnlyList<SearchEntry> apps)
    {
        _allAppsCts?.Cancel();
        _allAppsCts = new CancellationTokenSource();
        var ct = _allAppsCts.Token;

        var rows = new List<SearchRow>();
        string? group = null;
        foreach (var app in apps)
        {
            var key = AllApps.GroupKeyFor(app);
            if (key != group)
            {
                group = key;
                rows.Add(new SearchRow { IsHeader = true, Text = key });
            }
            var row = new SearchRow { Entry = app, Text = app.DisplayName, Glyph = EntryGlyph.For(app.Kind) };
            rows.Add(row);
            LoadResultIconSta(row, ct);
        }
        if (rows.Count == 0)
            rows.Add(new SearchRow { IsHeader = true, Text = "No applications found" });

        _allAppRows = rows;
        AllAppsList.ItemsSource = rows;
    }

    private void AppRow_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchRow { Entry: { } entry })
            LaunchSearchEntry(entry);
    }

    // Apps in this list can be pinned to Favorites, exactly like a search result.
    private void AppRow_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchRow { Entry: { } entry }) return;
        e.Handled = true;
        ShowSearchEntryMenu(entry, (UIElement)sender);
    }

    // -- Favorites view style ----------------------------------------------------

    /// <summary>
    /// Swaps the item template and items panel for the configured view. Reorder and the right-click
    /// menu key off the ListBoxItem containers, so both keep working across all three layouts.
    /// </summary>
    private void ApplyFavoritesView()
    {
        var (template, panel) = _item.FavoritesView switch
        {
            FavoritesView.LargeIcons => ("FavLargeTemplate",   "FavLargePanel"),
            FavoritesView.Details    => ("FavDetailsTemplate", "FavListPanel"),
            _                        => ("FavSmallTemplate",   "FavListPanel"),
        };
        if (TryFindResource(template) is DataTemplate dt)     IconList.ItemTemplate = dt;
        if (TryFindResource(panel) is ItemsPanelTemplate ipt) IconList.ItemsPanel   = ipt;
    }


    // -- Keyboard travel around the browse area ----------------------------------
    // The search box is the home position at the bottom of the panel. Up leaves it for the
    // Favorites pane; Left off the pane's left edge crosses into the nav column; Down off the
    // bottom of either comes back to the box. Nav entries only ACT on Enter, never on arrival.

    private List<Button> NavButtons() => [NavFavorites, NavHelp, NavSettings, NavAllApps];

    private void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    /// <summary>Moves focus into the Favorites pane. False when there is nothing there to focus.</summary>
    private bool FocusFavorites()
    {
        if (IconList.Visibility != Visibility.Visible || _entries.Count == 0) return false;
        if (IconList.SelectedIndex < 0) IconList.SelectedIndex = 0;
        IconList.UpdateLayout();
        return IconList.ItemContainerGenerator.ContainerFromIndex(IconList.SelectedIndex)
                   is ListBoxItem c && c.Focus();
    }

    private List<Button> PowerButtonList() => PowerButtons.Children.OfType<Button>().ToList();

    /// <summary>Moves focus to the power row. False when the row is hidden or empty.</summary>
    private bool FocusPowerRow()
    {
        if (PowerRow.Visibility != Visibility.Visible) return false;
        var buttons = PowerButtonList();
        return buttons.Count > 0 && buttons[0].Focus();
    }

    private void FocusNav(int index)
    {
        var buttons = NavButtons();
        buttons[Math.Clamp(index, 0, buttons.Count - 1)].Focus();
    }

    /// <summary>The selected tile's rectangle within the pane, or null if it has no container yet.</summary>
    private Rect? SlotOf(int index)
    {
        if (index < 0) return null;
        if (IconList.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement fe) return null;
        return new Rect(fe.TranslatePoint(new Point(0, 0), IconList),
                        new Size(fe.ActualWidth, fe.ActualHeight));
    }

    // Edge tests are geometric, not index arithmetic: the pane is a single column in two of the
    // three view styles and a wrapping grid in the third, and only the layout knows which.
    private bool AtLeftEdge(int index)
    {
        if (SlotOf(index) is not { } slot) return true;
        for (int i = 0; i < _entries.Count; i++)
            if (SlotOf(i) is { } other && other.X < slot.X - 1) return false;
        return true;
    }

    private bool OnTopRow(int index)
    {
        if (SlotOf(index) is not { } slot) return true;
        for (int i = 0; i < _entries.Count; i++)
            if (SlotOf(i) is { } other && other.Y < slot.Y - 1) return false;
        return true;
    }

    private bool OnBottomRow(int index)
    {
        if (SlotOf(index) is not { } slot) return true;
        for (int i = 0; i < _entries.Count; i++)
            if (SlotOf(i) is { } other && other.Y > slot.Y + 1) return false;
        return true;
    }

    private void IconList_NavKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (IconList.SelectedItem is IconEntry entry) LaunchEntry(entry);
                e.Handled = true;
                break;
            case Key.Left when AtLeftEdge(IconList.SelectedIndex):
                FocusNav(0);
                e.Handled = true;
                break;
            case Key.Up when OnTopRow(IconList.SelectedIndex):
                // Above the top row is the header. Consume the key only if something is enabled up
                // there to land on; otherwise leave it to the ListBox, which will simply hold.
                e.Handled = FocusPowerRow();
                break;
            case Key.Down when OnBottomRow(IconList.SelectedIndex):
                FocusSearch();
                e.Handled = true;
                break;
            case Key.Escape:
                FocusSearch();
                e.Handled = true;
                break;
        }
        // Anything else (Up/Down/Left/Right within the pane) is the ListBox's own business.
    }

    private void Nav_KeyDown(object sender, KeyEventArgs e)
    {
        var buttons = NavButtons();
        int i = buttons.FindIndex(b => b.IsKeyboardFocused);
        if (i < 0) return;

        switch (e.Key)
        {
            case Key.Down:
                // Past the last entry, back to where typing goes.
                if (i + 1 < buttons.Count) buttons[i + 1].Focus(); else FocusSearch();
                e.Handled = true;
                break;
            case Key.Up:
                // Past the first entry, carry on up into the header's power actions if there are any.
                if (i > 0) buttons[i - 1].Focus(); else FocusPowerRow();
                e.Handled = true;
                break;
            case Key.Right:
                if (!FocusFavorites()) FocusSearch();
                e.Handled = true;
                break;
            case Key.Enter:
                // Arrowing onto an entry only highlights it; this is the commit.
                buttons[i].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
                break;
            case Key.Space:
                // Swallowed so Enter really is the only thing that fires an entry: Button would
                // otherwise treat Space as a click, which is easy to hit while reaching for search.
                e.Handled = true;
                break;
            case Key.Escape:
                FocusSearch();
                e.Handled = true;
                break;
        }
    }

    // The power row runs horizontally along the header, so Left/Right walk it and Down drops back
    // into the browse area. Like the nav column, arriving on an entry must never fire it.
    private void Power_KeyDown(object sender, KeyEventArgs e)
    {
        var buttons = PowerButtonList();
        int i = buttons.FindIndex(b => b.IsKeyboardFocused);
        if (i < 0) return;

        switch (e.Key)
        {
            case Key.Right:
                if (i + 1 < buttons.Count) buttons[i + 1].Focus();
                e.Handled = true;
                break;
            case Key.Left:
                if (i > 0) buttons[i - 1].Focus();
                e.Handled = true;
                break;
            case Key.Down:
                if (!FocusFavorites()) FocusSearch();
                e.Handled = true;
                break;
            case Key.Up:
                // Top of the panel: swallow it. Left unhandled, WPF's own directional navigation
                // takes over and wraps focus round to the search box.
                e.Handled = true;
                break;
            case Key.Enter:
                buttons[i].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
                break;
            case Key.Space:
                e.Handled = true;   // Enter only — these actions end the session
                break;
            case Key.Escape:
                FocusSearch();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Typing anywhere in the menu belongs to search -- click, type, results is the primary
    /// interaction, and it must survive focus having wandered into the panes. Handling it here also
    /// stops the Favorites ListBox swallowing the keystroke as type-ahead selection.
    /// </summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (e.Handled || SearchBox.IsKeyboardFocused) return;
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;

        SearchBox.Focus();
        SearchBox.AppendText(e.Text);
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }

    // -- Search field adornments -------------------------------------------------

    private void UpdateSearchAdornments()
    {
        bool empty = SearchBox.Text.Length == 0;
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchClear.Visibility       = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        _searchDebounce?.Stop();
        SearchBox.Clear();
        ShowBrowse();
        FocusSearch();
    }

    // ── Item right-click menus ──────────────────────────────────────────────────
    // Both the quick-launch list and the search results use BetterBar's own themed menu (the same
    // one the Launcher shows) rather than the native shell menu, so the two look and behave alike.
    // The pinning commands are what differ: a quick-launch entry can be unpinned, and a search
    // result can be pinned — unless this button already has a shortcut for it.

    /// <summary>
    /// A themed, empty menu that keeps the start menu alive while it is open. Opening a context menu
    /// takes focus off this window, which would otherwise dismiss it via <c>Deactivated</c>; the flag
    /// is cleared at idle, i.e. after the chosen command's handler has already run.
    /// </summary>
    private System.Windows.Controls.ContextMenu NewItemMenu(UIElement target)
    {
        var menu = BarItemMenu.Create(this, target);
        // Rows are tall and the list scrolls; the cursor is a better anchor than the row's top edge.
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;

        // Set before the popup opens: the focus change that would dismiss this window can land
        // ahead of the Opened event.
        _suppressClose = true;
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _suppressClose            = false;
            _menuShownForCurrentClick = false;
            if (!_closing) Activate();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        return menu;
    }

    // A pinned shortcut in this button's own quick-launch folder.
    private void ShowIconEntryMenu(IconEntry entry, UIElement target)
    {
        var menu = NewItemMenu(target);
        var path = entry.Path;

        BarItemMenu.AddCommand(this, menu, "Open",               () => LaunchEntry(entry));
        BarItemMenu.AddCommand(this, menu, "Open file location", () => ShellFileActions.OpenLocation(path));
        BarItemMenu.AddCommand(this, menu, "Copy",               () => ShellFileActions.CopyToClipboard(path));
        BarItemMenu.AddCommand(this, menu, "Delete",             () => { if (ShellFileActions.Delete(path)) RemovePinnedRow(path); });
        BarItemMenu.AddCommand(this, menu, "Rename",             () => ShowRenameDialog(entry));
        BarItemMenu.AddCommand(this, menu, "Properties",         () => ShellFileActions.ShowProperties(path));

        menu.Items.Add(BarItemMenu.MakeSeparator(this));
        BarItemMenu.AddCommand(this, menu, "Remove from Favorites",
            () => { if (QuickLaunchPins.Unpin(path)) RemovePinnedRow(path); });
        BarItemMenu.AddCommand(this, menu, "Hide",  () => HideEntry(entry));

        menu.IsOpen = true;
    }

    private void ResultItem_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchRow { Entry: { } entry }) return;
        e.Handled = true;
        ShowSearchEntryMenu(entry, (UIElement)sender);
    }

    // A search result. Only the file-backed ones can offer the file commands — an app from the shell's
    // AppsFolder or an "ms-settings:" page has no path to open a location for, copy, or hide.
    private void ShowSearchEntryMenu(SearchEntry entry, UIElement target)
    {
        var menu = NewItemMenu(target);
        var file = QuickLaunchPins.FilePathOf(entry);

        BarItemMenu.AddCommand(this, menu, "Open", () => LaunchSearchEntry(entry));
        if (file != null)
        {
            BarItemMenu.AddCommand(this, menu, "Open file location", () => ShellFileActions.OpenLocation(file));
            BarItemMenu.AddCommand(this, menu, "Copy",               () => ShellFileActions.CopyToClipboard(file));
            BarItemMenu.AddCommand(this, menu, "Properties",         () => ShellFileActions.ShowProperties(file));
        }

        // Offered only for results this button has no shortcut for yet. A result that IS one of this
        // button's Favorites (they are searchable too) gets the removal command instead.
        var pinned = QuickLaunchPins.Find(_item.SourceDirectory, entry);
        menu.Items.Add(BarItemMenu.MakeSeparator(this));
        if (pinned == null)
            BarItemMenu.AddCommand(this, menu, "Add to Favorites", () => PinEntry(entry));
        else
            BarItemMenu.AddCommand(this, menu, "Remove from Favorites",
                () => { if (QuickLaunchPins.Unpin(pinned)) RemovePinnedRow(pinned); });

        // "Hide" is a per-file flag in a .bbr sidecar, so it only means anything for a real file.
        if (file != null)
        {
            menu.Items.Add(BarItemMenu.MakeSeparator(this));
            BarItemMenu.AddCommand(this, menu, "Hide", () => HideSearchResult(entry, file));
        }

        menu.IsOpen = true;
    }

    /// <summary>Adds a search result to this button's quick-launch folder as a shortcut.</summary>
    private void PinEntry(SearchEntry entry)
    {
        if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();

        var created = QuickLaunchPins.Pin(_item.SourceDirectory, entry);
        if (created == null)
        {
            MessageBox.Show(this, "Could not pin that item.", "BetterBar",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Put it at the end of the custom order so it lands where the user expects, then rebuild the
        // (currently hidden) icon list so it is there when the search box is cleared.
        _item.IconOrder.Add(created);
        SettingsService.Save();
        BuildIconList();
    }

    // Drops a row from the quick-launch list after its file went away (deleted or unpinned).
    private void RemovePinnedRow(string path)
    {
        _item.IconOrder.Remove(path);
        SettingsService.Save();
        BuildIconList();
    }

    private void HideSearchResult(SearchEntry entry, string file)
    {
        IconSidecar.SetHide(file, true);
        // The index picks the new .bbr up through its folder watcher; drop the row now so the result
        // disappears immediately instead of at the next re-enumeration.
        _resultRows.RemoveAll(r => r.Entry != null && r.Entry.Equals(entry));
        _frontList.ItemsSource = null;
        _frontList.ItemsSource = _resultRows;
    }

    private void HideEntry(IconEntry entry)
    {
        IconSidecar.SetHide(entry.Path, true);
        BuildIconList();    // refresh to drop the hidden row
    }

    private void ShowRenameDialog(IconEntry entry)
    {
        _suppressClose = true;
        try
        {
            var dlg = new StartMenuRenameDialog(entry.DisplayName, this);
            if (dlg.ShowDialog() == true && dlg.ResultName is { } newName)
            {
                IconSidecar.SetName(entry.Path, newName);   // blank clears the override
                entry.DisplayName = ResolveDisplayName(entry.Path);
            }
        }
        finally
        {
            _suppressClose = false;
            Activate();
        }
    }

    // ── Reorder + external drops ─────────────────────────────────────────────────
    // Reorder is driven straight from the mouse (press → drag past the threshold → capture → live
    // re-slot → release), exactly as the Launcher item does it, rather than through OLE drag-drop.
    // Taking capture on the list keeps every move event coming to us even when the cursor leaves the
    // row, and leaves OLE free for the other job this list has: accepting files dropped from Explorer
    // (DataFormats.FileDrop), which become new shortcuts in the quick-launch folder.

    private Point      _dragStart;
    private IconEntry? _dragSource;
    private bool       _reordering;

    private void IconList_LeftDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart  = e.GetPosition(IconList);
        _dragSource = FindEntryAt(e.OriginalSource as DependencyObject);
        _reordering = false;
    }

    private void IconList_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragSource == null) return;

        if (!_reordering)
        {
            var delta = e.GetPosition(IconList) - _dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _reordering = true;
            IconList.CaptureMouse();
        }

        // Live reorder: move the dragged row into the slot under the cursor and re-render.
        int target = IndexAt(e.GetPosition(IconList));
        int cur    = _entries.IndexOf(_dragSource);
        if (target < 0 || cur < 0 || target == cur) return;

        _entries.RemoveAt(cur);
        _entries.Insert(Math.Clamp(target, 0, _entries.Count), _dragSource);
        IconList.Items.Refresh();   // the backing List<T> doesn't notify
    }

    // A plain left click (press + release on the same row without crossing the drag threshold)
    // launches the item; a completed reorder must not also launch it.
    private void IconList_LeftUp(object sender, MouseButtonEventArgs e)
    {
        var entry = _dragSource;
        _dragSource = null;

        if (_reordering)
        {
            _reordering = false;          // before releasing, so LostMouseCapture sees a finished drag
            IconList.ReleaseMouseCapture();
            PersistOrder();
            e.Handled = true;
            return;
        }

        if (entry == null) return;
        if (FindEntryAt(e.OriginalSource as DependencyObject) != entry) return;
        LaunchEntry(entry);
    }

    // Capture can be taken away mid-drag (another window activating, an Alt-Tab). Treat that as the
    // end of the reorder and keep what the user had arranged, rather than leaving the list stuck in
    // dragging state.
    private void IconList_LostCapture(object sender, MouseEventArgs e)
    {
        if (!_reordering) return;
        _reordering = false;
        _dragSource = null;
        PersistOrder();
    }

    private void LaunchEntry(IconEntry entry)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName         = entry.Path,
                UseShellExecute  = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(entry.Path) ?? string.Empty,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not launch:\n" + ex.Message,
                "BetterBar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Real Start-menu behaviour: dismiss after launching (unless pinned open
        // by the settings preview).
        if (!Pinned) Close();
    }

    private void IconList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void IconList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            // External file(s) → create shortcut(s) in the source directory.
            if (string.IsNullOrWhiteSpace(_item.SourceDirectory) ||
                !Directory.Exists(_item.SourceDirectory))
                return;

            var paths    = (string[])e.Data.GetData(DataFormats.FileDrop)!;
            var failures = ShortcutService.AddToDirectory(paths, _item.SourceDirectory);
            BuildIconList();    // refresh to show the new shortcuts
            PersistOrder();

            if (failures.Count > 0)
                MessageBox.Show(this,
                    "Could not add:\n" + string.Join("\n", failures),
                    "BetterBar", MessageBoxButton.OK, MessageBoxImage.Warning);

            // If we were pinned open during a hover-launched drag, release it
            // now so the menu can dismiss normally once focus moves away.
            Pinned = false;
        }
        e.Handled = true;
    }

    private IconEntry? FindEntryAt(DependencyObject? src)
    {
        while (src != null && src is not ListBoxItem)
            src = VisualTreeHelper.GetParent(src);
        return src is ListBoxItem lbi ? lbi.DataContext as IconEntry : null;
    }

    // Returns the index in _entries closest to the given Y position in the ListBox.
    private int IndexAt(Point pt)
    {
        var hit = VisualTreeHelper.HitTest(IconList, pt);
        var dep = hit?.VisualHit as DependencyObject;
        while (dep != null && dep is not ListBoxItem)
            dep = VisualTreeHelper.GetParent(dep);
        if (dep is ListBoxItem lbi && lbi.DataContext is IconEntry e)
            return _entries.IndexOf(e);
        return _entries.Count > 0 ? _entries.Count - 1 : -1;
    }

}
