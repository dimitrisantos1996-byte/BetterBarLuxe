using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Services.Search;
using BetterBarApp.Windows;
using Microsoft.Win32;

namespace BetterBarApp.Pages;

/// <summary>
/// In-window editor for a <see cref="StartButtonItem"/>: appearance, this button's own
/// search sources / recency, and its custom folders. Applies live — basics refresh the
/// panels; source toggles rebuild the button's engine; folder edits reload its folders.
/// </summary>
public partial class StartButtonPage : Page
{
    private readonly StartButtonItem?   _item;
    private readonly BarDefinition?     _def;
    private readonly StartSearchService? _search;
    private readonly ObservableCollection<SearchFolderRow> _locations = [];
    private SearchFolderRow? _selected;
    private StartMenuWindow? _previewMenu;
    private bool _loaded;
    private bool _updatingButtonIcon;

    public StartButtonPage()
    {
        var ctx = SettingsWindow.TakeContext() as ItemEditContext;
        _item = ctx?.Item as StartButtonItem;
        _def  = ctx?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);

        if (_item != null)
        {
            _search = StartSearch.For(_item);

            // A new start button has no folder yet; allocate it now so the box shows a real path.
            if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();
            MenuModeBox.SelectedIndex = (int)_item.MenuMode;
            DockModeBox.SelectedIndex = (int)_item.DockMode;
            SyncButtonIcon();
            DirectoryBox.Text   = _item.SourceDirectory;
            MarginBox.Value = _item.Margin;
            ButtonIconWidthBox.Value = _item.ButtonIconWidth;
            VerticalHorizontalOffsetBox.Value = _item.VerticalHorizontalOffset;
            IconSizeBox.Value = _item.IconSize;
            IconMarginBox.Value = _item.IconMargin;
            TextMarginBox.Value = _item.TextMargin;
            TextSizeBox.Value = _item.TextSize;
            MaxTextWidthBox.Value = _item.MaxTextWidth;
            MenuWidthBox.Value     = _item.MenuWidth;
            MenuHeightBox.Value    = _item.MenuHeight;
            FavoritesViewBox.SelectedIndex = (int)_item.FavoritesView;
            ShowSleepBox.IsChecked     = _item.ShowSleep;
            ShowHibernateBox.IsChecked = _item.ShowHibernate;
            // Offer Hibernate only where the machine actually supports it.
            ShowHibernateBox.Visibility = PowerActions.HibernateAvailable
                ? Visibility.Visible : Visibility.Collapsed;
            ShowRestartBox.IsChecked  = _item.ShowRestart;
            ShowShutDownBox.IsChecked = _item.ShowShutDown;
            ShowLogOutBox.IsChecked   = _item.ShowLogOut;
            ShowLockBox.IsChecked     = _item.ShowLock;
            SearchMaxBox.Value = _item.SearchMaxResults;
            SearchFadeBox.Value = _item.SearchFadeMs;

            SearchQuickLaunchBox.IsChecked = _item.SearchQuickLaunch;
            SearchAppsBox.IsChecked        = _item.SearchApps;
            SearchSettingsBox.IsChecked    = _item.SearchSettings;
            SearchDocumentsBox.IsChecked   = _item.SearchDocuments;

            RecencyQuickLaunchBox.IsChecked = _item.FrecencyQuickLaunch;
            RecencyAppsBox.IsChecked        = _item.FrecencyApps;
            RecencySettingsBox.IsChecked    = _item.FrecencySettings;
            RecencyDocumentsBox.IsChecked   = _item.FrecencyDocuments;

            AliasesBox.Text = string.Join(Environment.NewLine,
                _item.SearchAliases.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                                   .Select(kv => $"{kv.Key} = {kv.Value}"));

            foreach (var loc in _item.SearchLocations)
                _locations.Add(new SearchFolderRow
                {
                    Name = loc.Name, Path = loc.Path, Cascade = loc.Cascade,
                    Frecency = loc.Frecency, IncludeRegex = loc.IncludeRegex, ExcludeRegex = loc.ExcludeRegex,
                });
            LocationsList.ItemsSource = _locations;

            _search.SnapshotChanged += OnSearchSnapshot;
            RefreshLocationStatuses();
        }

        _loaded = true;
        Unloaded += OnUnloaded;
    }

    private void RefreshPanels()
    {
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
        // Keep an open preview in sync with config edits (icon size, margins, min height, folder…).
        if (_previewMenu is { IsLoaded: true }) _previewMenu.Refresh();
    }

    private void MenuMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || _item == null || MenuModeBox.SelectedIndex < 0) return;
        _item.MenuMode = (StartMenuMode)MenuModeBox.SelectedIndex;
        RefreshPanels();
    }

    private void DockMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || _item == null || DockModeBox.SelectedIndex < 0) return;
        _item.DockMode = (StartButtonDock)DockModeBox.SelectedIndex;
        RefreshPanels();
    }

    private void SyncButtonIcon()
    {
        if (_item == null) return;
        _updatingButtonIcon = true;
        try
        {
            ButtonIconBox.SelectedIndex = Enum.IsDefined(_item.ButtonIcon)
                ? (int)_item.ButtonIcon : (int)StartButtonIconKind.Bbl;
            TintBypassBox.IsChecked = _item.BypassIconTint;
            ButtonIconPreview.Content = StartButtonIcons.Create(_item);
            CustomIconStatus.Text = _item.ButtonIcon == StartButtonIconKind.Custom
                ? (StartButtonIcons.Decode(_item.CustomIconPng) != null
                    ? _item.CustomIconName : "Image unavailable — using the default icon.")
                : "";
        }
        finally { _updatingButtonIcon = false; }
    }

    private void TintBypass_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _updatingButtonIcon || _item == null) return;
        _item.BypassIconTint = TintBypassBox.IsChecked == true;
        SyncButtonIcon();
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }

    private void ButtonIcon_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || _updatingButtonIcon || _item == null || ButtonIconBox.SelectedIndex < 0) return;
        var kind = (StartButtonIconKind)ButtonIconBox.SelectedIndex;
        if (kind == StartButtonIconKind.Custom && StartButtonIcons.Decode(_item.CustomIconPng) == null)
        {
            BrowseButtonIcon_Click(sender, new RoutedEventArgs());
            SyncButtonIcon(); // restore the previous selection if browsing was cancelled
            return;
        }
        _item.ButtonIcon = kind;
        SyncButtonIcon();
        RefreshPanels();
    }

    private void BrowseButtonIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        var dlg = new OpenFileDialog
        {
            Title = "Choose Start button icon",
            Filter = "Icon and image files|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            string png = StartButtonIcons.Import(dlg.FileName);
            _item.CustomIconPng = png;
            _item.CustomIconName = Path.GetFileName(dlg.FileName);
            _item.ButtonIcon = StartButtonIconKind.Custom;
            SyncButtonIcon();
            RefreshPanels();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this),
                "The image could not be imported. Choose a valid icon or image (up to 16 MB and 4096 pixels per side).\n" + ex.Message,
                "BBL Start button", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ── Basics + search max/fade (no engine impact) ──
    private void Basics_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.Margin = MarginBox.Value;
        _item.ButtonIconWidth = ButtonIconWidthBox.Value;
        _item.VerticalHorizontalOffset = VerticalHorizontalOffsetBox.Value;
        _item.IconSize = IconSizeBox.Value;
        _item.IconMargin = IconMarginBox.Value;
        _item.TextMargin = TextMarginBox.Value;
        _item.TextSize = TextSizeBox.Value;
        _item.MaxTextWidth = MaxTextWidthBox.Value;
        _item.MenuWidth     = MenuWidthBox.Value;
        _item.MenuHeight    = MenuHeightBox.Value;
        _item.ShowSleep     = ShowSleepBox.IsChecked     == true;
        _item.ShowHibernate = ShowHibernateBox.IsChecked == true;
        _item.ShowRestart   = ShowRestartBox.IsChecked  == true;
        _item.ShowShutDown  = ShowShutDownBox.IsChecked == true;
        _item.ShowLogOut    = ShowLogOutBox.IsChecked   == true;
        _item.ShowLock      = ShowLockBox.IsChecked     == true;
        _item.SearchMaxResults = SearchMaxBox.Value;
        _item.SearchFadeMs = SearchFadeBox.Value;
        RefreshPanels();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Quick Launch folder" };
        if (Directory.Exists(DirectoryBox.Text)) dlg.InitialDirectory = DirectoryBox.Text;
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            DirectoryBox.Text = dlg.FolderName;
            CommitDirectory();
        }
    }

    private void DirectoryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CommitDirectory();
        e.Handled = true;
        Keyboard.ClearFocus();
    }

    private void DirectoryBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        CommitDirectory();

    private void CommitDirectory()
    {
        if (!_loaded || _item == null) return;
        string previous = _item.SourceDirectory;
        string path = Environment.ExpandEnvironmentVariables(DirectoryBox.Text.Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(path))
        {
            _item.SourceDirectory = "";
            QuickLaunchFolders.Ensure(_item);
            path = _item.SourceDirectory;
        }
        else if (!Directory.Exists(path))
        {
            MessageBox.Show(Window.GetWindow(this),
                "That folder does not exist or cannot be accessed. Choose an existing folder.",
                "BBL Quick Launch", MessageBoxButton.OK, MessageBoxImage.Warning);
            DirectoryBox.Text = _item.SourceDirectory;
            return;
        }
        if (string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
        {
            DirectoryBox.Text = _item.SourceDirectory;
            return;
        }
        _item.SourceDirectory = path;
        _item.IconOrder.Clear();
        DirectoryBox.Text = path;
        RefreshPanels();
        _search?.Reload();
    }

    // ── Which built-in sources are searched → rebuild the engine ──
    private void Sources_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.SearchQuickLaunch = SearchQuickLaunchBox.IsChecked == true;
        _item.SearchApps        = SearchAppsBox.IsChecked == true;
        _item.SearchSettings    = SearchSettingsBox.IsChecked == true;
        _item.SearchDocuments   = SearchDocumentsBox.IsChecked == true;
        SettingsService.Save();
        _search?.Reload();
    }

    // ── Per-source recency (live predicate, no reload) ──
    private void Recency_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.FrecencyQuickLaunch = RecencyQuickLaunchBox.IsChecked == true;
        _item.FrecencyApps        = RecencyAppsBox.IsChecked == true;
        _item.FrecencySettings    = RecencySettingsBox.IsChecked == true;
        _item.FrecencyDocuments   = RecencyDocumentsBox.IsChecked == true;
        SettingsService.Save();
    }

    // ── Search aliases ── (parsed from "alias = expansion" lines; applied live, no engine reload)
    private void Aliases_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in AliasesBox.Text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var alias     = line[..eq].Trim();
            var expansion = line[(eq + 1)..].Trim();
            if (alias.Length == 0 || expansion.Length == 0) continue;
            dict[alias] = expansion;   // duplicate alias → last line wins
        }
        _item.SearchAliases = dict;
        SettingsService.Save();   // engine reads SearchAliases live on the next keystroke
    }

    // ── Custom folders ──
    private void AddLocation_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Add a folder to search" };
        if (dlg.ShowDialog() != true) return;
        var path = PathUtil.ToUnc(dlg.FolderName);
        if (_locations.Any(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        _locations.Add(new SearchFolderRow
        {
            Path = path,
            Name = Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar)),
            Cascade = true,
        });
        PersistFolders(reload: true);
        RefreshLocationStatuses();
    }

    private void RemoveLocation_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        _locations.Remove(_selected);
        _selected = null;
        UpdateFolderButtons();
        PersistFolders(reload: true);
    }

    private void EditLocation_Click(object sender, RoutedEventArgs e) => Configure(_selected);

    private void Location_Click(object sender, MouseButtonEventArgs e)
    {
        _selected = (sender as FrameworkElement)?.DataContext as SearchFolderRow;
        UpdateFolderButtons();
    }

    private void Location_DoubleClick(object sender, MouseButtonEventArgs e) =>
        Configure((sender as FrameworkElement)?.DataContext as SearchFolderRow);

    private void Configure(SearchFolderRow? row)
    {
        if (row == null) return;
        var dlg = new FolderConfigWindow(row, Window.GetWindow(this)!);
        if (dlg.ShowDialog() == true) { PersistFolders(reload: true); RefreshLocationStatuses(); }
    }

    // Inline recency toggle: persist so the live predicate sees it, but no re-crawl.
    private void FolderRecency_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        PersistFolders(reload: false);
    }

    private void UpdateFolderButtons()
    {
        RemoveLocationBtn.IsEnabled = _selected != null;
        EditLocationBtn.IsEnabled   = _selected != null;
    }

    // Rebuild the item's folder list from the working copy; optionally re-crawl them.
    private void PersistFolders(bool reload)
    {
        if (_item == null) return;
        _item.SearchLocations = _locations
            .Select(l => new SearchLocation
            {
                Name = l.Name, Path = l.Path, Cascade = l.Cascade,
                Frecency = l.Frecency, IncludeRegex = l.IncludeRegex, ExcludeRegex = l.ExcludeRegex,
            })
            .ToList();
        SettingsService.Save();
        if (reload) _search?.ReloadLocations();
    }

    private void OnSearchSnapshot() => Dispatcher.BeginInvoke(RefreshLocationStatuses);

    private void RefreshLocationStatuses()
    {
        if (_search == null) return;
        foreach (var row in _locations)
        {
            var count = _search.CountFor(StartSearchService.LocationSourceId(row.Path));
            row.Status = count.HasValue
                ? (count.Value > 0 ? $"{count.Value} files" : "0 files (check access)")
                : (Directory.Exists(PathUtil.ToUnc(row.Path)) ? "Indexing…" : "Not accessible");
        }
    }

    private void FavoritesView_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_item == null || FavoritesViewBox.SelectedIndex < 0) return;
        _item.FavoritesView = (FavoritesView)FavoritesViewBox.SelectedIndex;
        Basics_Changed(sender, new RoutedEventArgs());
    }

    // ── Preview (toggles the preview menu on/off) ──
    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_item == null) return;

        // Already open → toggle it closed.
        if (_previewMenu is { IsLoaded: true })
        {
            _previewMenu.Pinned = false;
            _previewMenu.Close();
            _previewMenu = null;
            return;
        }

        var owner = Window.GetWindow(this)!;
        _previewMenu = new StartMenuWindow(_item, owner) { Pinned = true };
        _previewMenu.Closed += (_, _) => _previewMenu = null;   // user closed it some other way
        _previewMenu.Left = Math.Max(0, owner.Left - _previewMenu.Width - 12);
        _previewMenu.Top  = owner.Top;
        _previewMenu.Show();
        owner.Activate();
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(BarEditorPage), _def);

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_search != null) _search.SnapshotChanged -= OnSearchSnapshot;
        if (_previewMenu is { IsLoaded: true }) { _previewMenu.Pinned = false; _previewMenu.Close(); }
        _previewMenu = null;
    }
}
