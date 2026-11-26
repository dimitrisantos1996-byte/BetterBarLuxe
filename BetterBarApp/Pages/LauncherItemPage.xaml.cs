using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.IO;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;
using Microsoft.Win32;

namespace BetterBarApp.Pages;

public partial class LauncherItemPage : Page
{
    private readonly LauncherItem?  _item;
    private readonly BarDefinition? _def;
    private bool _loaded;

    public LauncherItemPage()
    {
        var ctx = SettingsWindow.TakeContext() as ItemEditContext;
        _item = ctx?.Item as LauncherItem;
        _def  = ctx?.Definition;
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);

        if (_item != null)
        {
            // A new launcher has no folder yet; allocate it now so the box shows a real path.
            if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();
            DirectoryBox.Text = _item.SourceDirectory;
            RowsBox.Value = _item.Rows;
            SpacingBox.Value = _item.IconSpacing;
            MarginBox.Value = _item.IconMargin;
            TooltipsBox.IsChecked = _item.ShowTooltips;
            TooltipDelayBox.Value = _item.TooltipDelayMs;
        }
        _loaded = true;
        PopulateRunningOptions();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select app shortcuts source folder" };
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
            // Blank means restore the launcher’s managed quick-launch directory.
            _item.SourceDirectory = "";
            QuickLaunchFolders.Ensure(_item);
            path = _item.SourceDirectory;
        }
        else if (!Directory.Exists(path))
        {
            MessageBox.Show(Window.GetWindow(this),
                "That folder does not exist or cannot be accessed. Choose an existing folder.",
                "BBL App Shortcuts", MessageBoxButton.OK, MessageBoxImage.Warning);
            DirectoryBox.Text = _item.SourceDirectory;
            return;
        }
        if (string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
        {
            DirectoryBox.Text = _item.SourceDirectory;
            return;
        }
        _item.SourceDirectory = path;
        _item.IconOrder.Clear(); // Old ordering belongs to the previous folder.
        PopulateRunningOptions();
        DirectoryBox.Text = path;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }

    private void PopulateRunningOptions()
    {
        RunningShortcutOptions.Children.Clear();
        if (_item == null || !Directory.Exists(_item.SourceDirectory)) return;
        string[] paths;
        try { paths = Directory.GetFiles(_item.SourceDirectory); }
        catch { return; }
        foreach (var path in paths.Where(p => !IconSidecar.IsSidecar(p)).OrderBy(Path.GetFileName))
        {
            var meta = IconSidecar.Read(path);
            if (meta.Hide && !meta.HideWhileRunning) continue;
            var target = ShortcutRunningPolicy.ResolveShortcut(path, meta.RunningExecutable);
            var check = new CheckBox
            {
                Content = Path.GetFileNameWithoutExtension(path),
                IsChecked = meta.HideWhileRunning,
                IsEnabled = meta.HideWhileRunning || target != null,
                Margin = new Thickness(0, 2, 0, 2),
            };
            check.ToolTip = target ?? "No unambiguous executable target. Use Match running app from the shortcut menu.";
            check.Click += (_, _) =>
            {
                if (IconSidecar.SetHideWhileRunning(path, check.IsChecked == true)) return;
                check.IsChecked = IconSidecar.Read(path).HideWhileRunning;
                MessageBox.Show(Window.GetWindow(this), "Could not save preference. Check that the shortcut folder is writable.",
                    "App Shortcuts", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            RunningShortcutOptions.Children.Add(check);
        }
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || _item == null) return;
        _item.Rows = RowsBox.Value;
        _item.IconSpacing = SpacingBox.Value;
        _item.IconMargin = MarginBox.Value;
        _item.ShowTooltips = TooltipsBox.IsChecked == true;
        _item.TooltipDelayMs = TooltipDelayBox.Value;
        SettingsService.Save();
        if (_def != null) PanelManager.RefreshDefinition(_def);
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(BarEditorPage), _def);
}
