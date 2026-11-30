using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Controls;

public partial class LauncherControl : UserControl
{
    private readonly LauncherItem _item;
    private readonly bool _verticalBar;
    private readonly List<string> _orderedPaths = []; // visible order only
    private readonly List<string> _allOrderedPaths = []; // stable order, including dynamically hidden
    private readonly Dictionary<string, string> _runningTargets = new(StringComparer.OrdinalIgnoreCase);
    private bool _watchingRunning;
    private bool _runningUpdateQueued;
    private bool _preferenceUpdateQueued;
    private double _layoutMargin;
    private readonly Dictionary<string, Button> _buttons = [];

    private string? _dragSource;
    private Point   _dragStart;

    // Layout state shared between Rebuild and the drag handlers.
    private double _cellSize = 1;   // icon + spacing; the highlightable container size
    private int    _numCols  = 1;
    private int    _rows     = 1;

    // Loaded can deliver the wrong height (window still at its default size before
    // RegisterAppBar resizes it). SizeChanged catches the settled height.
    private double _lastBuiltHeight = -1;

    public LauncherControl(LauncherItem item, bool verticalBar = false)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SizeChanged += OnSizeChanged;
        IconTintService.SettingsChanged += OnIconTintChanged;
        IconSidecar.RunningPreferenceChanged += OnRunningPreferenceChanged;
        Rebuild();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SizeChanged -= OnSizeChanged;
        IconTintService.SettingsChanged -= OnIconTintChanged;
        IconSidecar.RunningPreferenceChanged -= OnRunningPreferenceChanged;
        SetRunningSubscription(false);
    }

    private void OnIconTintChanged()
    {
        foreach (var button in _buttons.Values)
            if (button.Content is Image image)
                IconTintService.Refresh(image);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_verticalBar ? !e.WidthChanged : !e.HeightChanged) return;
        if (Math.Abs((_verticalBar ? ActualWidth : ActualHeight) - _lastBuiltHeight) < 1.0) return;
        Rebuild();
    }

    public void Rebuild()
    {
        double span = _verticalBar ? ActualWidth : ActualHeight;
        if (span <= 0) return;
        _lastBuiltHeight = span;

        // A launcher always has a folder to show; one is allocated in app data the first time.
        if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();

        // Side taskbars stack launcher icons vertically; horizontal bars keep user-defined rows.
        _rows           = _verticalBar ? 1 : Math.Max(1, _item.Rows);
        double spacing  = _item.IconSpacing;
        double panelH   = span;
        const double minIcon = 8.0;

        // Cell = icon + spacing (the full highlightable container, tiled edge-to-edge).
        // rows cells must fit the available height, so clamp the margin to guarantee
        // a usable icon size no matter what the user configured.
        double minCell  = minIcon + spacing;
        double maxMargin = Math.Max(0, (panelH - _rows * minCell) / 2.0);
        double margin    = Math.Clamp(_item.IconMargin, 0, maxMargin);

        double availH   = panelH - 2 * margin;
        _cellSize       = Math.Floor(availH / _rows);
        double iconSize = Math.Max(minIcon, _cellSize - spacing);

        _layoutMargin = margin;
        OuterBorder.Padding = new Thickness(margin);

        // Resolve ordered file list: stored order first, then alphabetical remainder.
        _allOrderedPaths.Clear();
        _orderedPaths.Clear();
        _runningTargets.Clear();
        if (Directory.Exists(_item.SourceDirectory))
        {
            // Skip companion .bbr files and anything hidden via its sidecar.
            var allFiles  = Directory.GetFiles(_item.SourceDirectory)
                .Where(p => !IconSidecar.IsSidecar(p) && !IconSidecar.IsHidden(p))
                .ToList();
            var inOrder   = _item.IconOrder.Where(allFiles.Contains).ToList();
            var remainder = allFiles.Except(inOrder).OrderBy(Path.GetFileName).ToList();
            _allOrderedPaths.AddRange(inOrder);
            _allOrderedPaths.AddRange(remainder);
            foreach (var path in _allOrderedPaths)
            {
                var meta = IconSidecar.Read(path);
                if (meta.HideWhileRunning && ShortcutRunningPolicy.ResolveShortcut(path, meta.RunningExecutable) is { } target)
                    _runningTargets[path] = target;
            }
        }

        SetRunningSubscription(IsLoaded && _runningTargets.Count != 0);
        int numFiles = _allOrderedPaths.Count;

        IconPanel.Children.Clear();
        _buttons.Clear();

        if (numFiles == 0)
        {
            // An empty launcher shows one synthetic "add" tile rather than a sliver of dead bar: it
            // gives the widget a visible, clickable presence and makes adding the first item obvious,
            // instead of leaving the context menu as the only (and hard to hit) way in.
            double innerH0 = _rows * _cellSize;
            var add = BuildAddButton(_cellSize, iconSize);
            IconPanel.Children.Add(add);
            Canvas.SetLeft(add, 0);
            Canvas.SetTop(add, (innerH0 - _cellSize) / 2);   // centred when the launcher has several rows

            if (_verticalBar) { Height = 2 * margin + _cellSize; Width = double.NaN; }
            else Width = 2 * margin + _cellSize;
            IconPanel.Width  = _cellSize;
            IconPanel.Height = innerH0;
            BarItemsPanel.InvalidateForChild(this);
            return;
        }

        var dpi        = VisualTreeHelper.GetDpi(this);
        int sizePixels = Math.Max(16, (int)Math.Round(iconSize * dpi.DpiScaleX));

        foreach (var path in _allOrderedPaths)
        {
            var btn = BuildIconButton(path, _cellSize, iconSize);
            _buttons[path] = btn;
            IconPanel.Children.Add(btn);
            LoadIcon(btn, path, sizePixels);
        }

        ApplyRunningVisibility(force: true);
    }

    private void SetRunningSubscription(bool enabled)
    {
        if (_watchingRunning == enabled) return;
        _watchingRunning = enabled;
        if (enabled) RunningShortcutWindows.Changed += QueueRunningUpdate;
        else RunningShortcutWindows.Changed -= QueueRunningUpdate;
    }

    private void OnRunningPreferenceChanged(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(path), _item.SourceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                           StringComparison.OrdinalIgnoreCase) && !_allOrderedPaths.Contains(path)) return;
        if (_preferenceUpdateQueued) return;
        _preferenceUpdateQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _preferenceUpdateQueued = false;
            if (IsLoaded) Rebuild();
        });
    }

    private void QueueRunningUpdate()
    {
        if (_runningUpdateQueued) return;
        _runningUpdateQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _runningUpdateQueued = false;
            if (IsLoaded && !_reordering) ApplyRunningVisibility();
        });
    }

    private void ApplyRunningVisibility(bool force = false)
    {
        if (_allOrderedPaths.Count == 0) return; // keep the real empty-folder Add tile
        // App Shortcuts is an independent module and can live on another bar or monitor.
        // Use the union of windows actually selected by the Running Apps modules.
        var running = _runningTargets.Count != 0 ? RunningShortcutWindows.GetPaths() : null;
        var visible = _allOrderedPaths.Where(path => running == null ||
            !_runningTargets.TryGetValue(path, out var target) || !running.Contains(target)).ToList();
        if (!force && _orderedPaths.SequenceEqual(visible)) return;
        _orderedPaths.Clear();
        _orderedPaths.AddRange(visible);
        var shown = new HashSet<string>(visible, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, button) in _buttons)
            button.Visibility = shown.Contains(path) ? Visibility.Visible : Visibility.Collapsed;

        int count = visible.Count;
        _numCols = _verticalBar ? 1 : Math.Max(1, (int)Math.Ceiling((double)count / _rows));
        double innerW = count == 0 ? 0 : _numCols * _cellSize;
        double innerH = (_verticalBar ? count : _rows) * _cellSize;
        // If all shortcuts are temporarily hidden, reclaim the entire launcher footprint.
        // Settings still exposes every shortcut's preference.
        if (_verticalBar) { Height = count == 0 ? 0 : 2 * _layoutMargin + innerH; Width = double.NaN; }
        else Width = count == 0 ? 0 : 2 * _layoutMargin + innerW;
        IconPanel.Width = innerW;
        IconPanel.Height = innerH;
        LayoutButtons();
        BarItemsPanel.InvalidateForChild(this);
    }

    // Positions every button at its row-major grid slot based on _orderedPaths.
    private void LayoutButtons()
    {
        for (int i = 0; i < _orderedPaths.Count; i++)
        {
            if (!_buttons.TryGetValue(_orderedPaths[i], out var btn)) continue;
            int row = i / _numCols;
            int col = i % _numCols;
            Canvas.SetLeft(btn, col * _cellSize);
            Canvas.SetTop(btn,  row * _cellSize);
        }
    }

    private Button BuildIconButton(string path, double cellSize, double iconSize)
    {
        // Image is the actual icon; it is centered inside the larger cell-sized button
        // so the spacing becomes part of the (highlightable) button, not dead gaps.
        var img = new Image
        {
            Width               = iconSize,
            Height              = iconSize,
            Stretch             = Stretch.Uniform,
            SnapsToDevicePixels = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment   = VerticalAlignment.Center,
        };

        var btn = new Button
        {
            // Container is the full cell — the (fading) hover highlight covers icon + spacing.
            Width     = cellSize,
            Height    = cellSize,
            Content   = img,
            Tag       = path,
        };
        if (TryFindResource("BarIconButton") is Style style) btn.Style = style;

        // Optional cursor-trailing hover tip (the file name, without its extension).
        HoverTip.Attach(btn, () => Path.GetFileNameWithoutExtension(path), _item.ShowTooltips, _item.TooltipDelayMs);

        btn.Click += (_, _) => LaunchFile(path);   // reorder vs. launch is decided by the control's mouse handlers

        // Right-click → BetterBar's themed menu (matches the task-button menu).
        // WindowStyle=None panels don't fire ContextMenuService automatically, and
        // the panel's own right-click handler would otherwise swallow the event, so
        // open it manually and mark it handled.
        btn.MouseRightButtonUp += (_, e) =>
        {
            ShowLauncherMenu(path, btn);
            e.Handled = true;
        };


        return btn;
    }

    // Stands in for the icons when the folder is empty. Deliberately NOT registered in _buttons and
    // carrying no Tag, so the reorder handlers (which key off a button's file path) ignore it.
    private Button BuildAddButton(double cellSize, double iconSize)
    {
        var glyph = new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol              = Wpf.Ui.Controls.SymbolRegular.Add24,
            FontSize            = Math.Max(10, iconSize * 0.7),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment   = VerticalAlignment.Center,
            Opacity             = 0.65,   // reads as a placeholder, not a real launcher icon
        };
        glyph.SetResourceReference(Control.ForegroundProperty, "BBLIconForeground");

        var btn = new Button { Width = cellSize, Height = cellSize, Content = glyph };
        if (TryFindResource("BarIconButton") is Style style) btn.Style = style;

        HoverTip.Attach(btn, () => "Add item", _item.ShowTooltips, _item.TooltipDelayMs);
        btn.Click += (_, _) => AddItem();
        btn.MouseRightButtonUp += (_, e) => { ShowLauncherMenu(null, btn); e.Handled = true; };
        return btn;
    }

    private static void LaunchFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { }
    }

    // A right-click that misses every icon — an empty slot in a partly-filled row, or an empty
    // launcher — still belongs to the launcher, so show its menu (minus the per-file commands)
    // rather than letting the event bubble to the bar's own menu. Icon buttons mark their own
    // right-click handled, so this only ever runs for genuinely empty space.
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (e.Handled) return;   // an icon under the cursor already showed its own menu
        ShowLauncherMenu(null, this);
        e.Handled = true;
    }

    // ── Themed right-click menu (same look as the task-button menu): BetterBar items at the top,
    //    then "Add Item", then — over an icon — a standard set of file actions and "Hide". ──
    private void ShowLauncherMenu(string? path, UIElement placementTarget)
    {
        var menu = BarItemMenu.Create(this, placementTarget);

        if (Window.GetWindow(this) is PanelWindow pw)
        {
            menu.Items.Add(BarItemMenu.MakeConfigureItem(this, pw.Definition, _item));
            menu.Items.Add(BarItemMenu.MakePositionItem(this, pw.Definition, _item));
        }
        BarItemMenu.AddBetterBarCommands(this, menu);     // BetterBar's items at the TOP
        menu.Items.Add(BarItemMenu.MakeSeparator(this));

        BarItemMenu.AddCommand(this, menu, "Add Item", AddItem);

        if (path != null)
        {
            menu.Items.Add(BarItemMenu.MakeSeparator(this));
            BarItemMenu.AddCommand(this, menu, "Open",               () => LaunchFile(path));
            BarItemMenu.AddCommand(this, menu, "Open file location", () => ShellFileActions.OpenLocation(path));
            BarItemMenu.AddCommand(this, menu, "Copy",               () => ShellFileActions.CopyToClipboard(path));
            BarItemMenu.AddCommand(this, menu, "Delete",             () => { if (ShellFileActions.Delete(path)) Rebuild(); });
            BarItemMenu.AddCommand(this, menu, "Rename",             () => RenameFile(path));
            BarItemMenu.AddCommand(this, menu, "Properties",         () => ShellFileActions.ShowProperties(path));

            menu.Items.Add(BarItemMenu.MakeSeparator(this));
            BarItemMenu.AddCommand(this, menu, "Hide", () => { IconSidecar.SetHide(path, true); Rebuild(); });
            var meta = IconSidecar.Read(path);
            var target = ShortcutRunningPolicy.ResolveShortcut(path, meta.RunningExecutable);
            var hideRunning = BarItemMenu.MakeItem(this, "Hide while running");
            hideRunning.IsCheckable = true;
            hideRunning.IsChecked = meta.HideWhileRunning;
            if (meta.HideWhileRunning) hideRunning.Icon = new TextBlock { Text = "✓", TextAlignment = TextAlignment.Center };
            hideRunning.IsEnabled = hideRunning.IsChecked || target != null;
            hideRunning.ToolTip = target ?? "Choose a matching running app below";
            hideRunning.Click += (_, _) =>
            {
                if (!IconSidecar.SetHideWhileRunning(path, hideRunning.IsChecked))
                {
                    hideRunning.IsChecked = IconSidecar.Read(path).HideWhileRunning;
                    ShowPreferenceWriteError();
                }
            };
            menu.Items.Add(hideRunning);
            BarItemMenu.AddCommand(this, menu, "Match running app…",
                () => Dispatcher.BeginInvoke(() => ShowRunningMatchMenu(path, placementTarget)));
        }

        if (path != null) NativeJumpListMenu.AttachShortcut(this, menu, path);
        menu.IsOpen = true;
    }

    // "Add Item": pick an app / setting / document (or browse for any file) and drop a shortcut to it
    // into this launcher's folder. Deferred off the menu's click callstack — opening a modal dialog
    // while the context menu is still tearing down leaves the dialog behind the bar.
    // SystemMenuItem's flat template has no submenu popup. Open a second flat
    // themed menu after the first closes instead of creating an unreachable submenu.
    private void ShowRunningMatchMenu(string path, UIElement placementTarget)
    {
        if (!IsLoaded) return;
        var meta = IconSidecar.Read(path);
        var menu = BarItemMenu.Create(this, placementTarget);
        var auto = BarItemMenu.AddCommand(this, menu, "Automatic (shortcut target)",
            () => { if (!IconSidecar.SetRunningExecutable(path, null)) ShowPreferenceWriteError(); });
        if (meta.RunningExecutable == null) auto.Icon = new TextBlock { Text = "✓", TextAlignment = TextAlignment.Center };
        var paths = RunningShortcutWindows.GetPaths();
        if (paths.Count == 0)
            menu.Items.Add(BarItemMenu.MakeItem(this, "No matching executable windows currently listed", false));
        foreach (var executable in paths.OrderBy(Path.GetFileName))
        {
            var choice = BarItemMenu.AddCommand(this, menu, Path.GetFileName(executable),
                () => { if (!IconSidecar.SetRunningExecutable(path, executable)) ShowPreferenceWriteError(); });
            choice.ToolTip = executable;
            if (string.Equals(meta.RunningExecutable, executable, StringComparison.OrdinalIgnoreCase))
                choice.Icon = new TextBlock { Text = "✓", TextAlignment = TextAlignment.Center };
        }
        menu.IsOpen = true;
    }

    private void ShowPreferenceWriteError() => MessageBox.Show(Window.GetWindow(this),
        "BBL could not save the shortcut preference in its source folder. Check that the folder is writable.",
        "App Shortcuts", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void AddItem() => Dispatcher.BeginInvoke(() =>
    {
        if (QuickLaunchFolders.Ensure(_item)) SettingsService.Save();

        var dlg = new AddLauncherItemDialog(Window.GetWindow(this));
        if (dlg.ShowDialog() != true) return;   // cancelled — change nothing

        var created = dlg.SelectedFilePath != null
            ? QuickLaunchPins.PinFile(_item.SourceDirectory, dlg.SelectedFilePath)
            : dlg.SelectedEntry != null
                ? QuickLaunchPins.Pin(_item.SourceDirectory, dlg.SelectedEntry)
                : null;

        if (created == null)
        {
            MessageBox.Show("Could not add that item to App Shortcuts.", "Add Item",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Land the new icon at the end of the custom order rather than wherever the alphabetical
        // remainder puts it — the user just chose it, so it should be findable.
        _item.IconOrder.Add(created);
        SettingsService.Save();
        Rebuild();
    });

    // Renames the underlying file (and its companion .bbr), keeping its place in the custom order.
    private void RenameFile(string path)
    {
        var dlg = new StartMenuRenameDialog(Path.GetFileName(path), Window.GetWindow(this));
        if (dlg.ShowDialog() != true) return;

        var newName = dlg.ResultName?.Trim();
        if (string.IsNullOrEmpty(newName)) return;

        var dir     = Path.GetDirectoryName(path)!;
        var newPath = Path.Combine(dir, newName);
        if (string.Equals(newPath, path, StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            if (File.Exists(newPath) || Directory.Exists(newPath))
            {
                MessageBox.Show("A file with that name already exists.", "Rename",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            File.Move(path, newPath);
            // Keep the icon/hide override with the file.
            var oldSide = IconSidecar.PathFor(path);
            if (File.Exists(oldSide)) File.Move(oldSide, IconSidecar.PathFor(newPath));
            // Preserve the custom order: swap the path in place.
            int idx = _item.IconOrder.IndexOf(path);
            if (idx >= 0) _item.IconOrder[idx] = newPath;
            SettingsService.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Rename failed:\n" + ex.Message, "Rename",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Rebuild();
    }

    // Shell icon APIs use COM internally and must run on an STA thread. Loads are funnelled through
    // the shared IconLoader (one serialized STA worker + retry) rather than a thread per icon, which
    // at startup overwhelmed the shell and left icons blank — a "black spot" on the bar.
    private void LoadIcon(Button btn, string path, int sizePixels)
    {
        IconLoader.Queue(path, sizePixels, Dispatcher, icon =>
        {
            if (btn.Content is Image img) IconTintService.SetOriginal(img, icon);
        });
    }

    #region Drag-and-drop reorder (mouse capture)

    // The panel window registers a NATIVE OLE IDropTarget on its HWND (for external file drags onto
    // start buttons), which replaces WPF's managed drop target — so WPF DragOver/Drop no longer fire
    // here. Reorder is therefore driven directly by the mouse (press → drag past threshold → capture →
    // live re-slot → release), independent of WPF/OLE drag-drop.
    private bool _reordering;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragStart  = e.GetPosition(this);
        _dragSource = FindButtonPath(e.OriginalSource as DependencyObject);
        _reordering = false;
        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (e.LeftButton != MouseButtonState.Pressed || _dragSource == null) return;

        if (!_reordering)
        {
            var delta = e.GetPosition(this) - _dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _reordering = true;
            CaptureMouse();   // takes capture from the Button, which cancels its pending Click
        }

        // Live reorder: drop the dragged icon into the slot under the cursor and re-lay out.
        if (_cellSize <= 0) return;
        var pos    = e.GetPosition(IconPanel);
        int col    = Math.Clamp((int)(pos.X / _cellSize), 0, Math.Max(0, _numCols - 1));
        int row    = Math.Clamp((int)(pos.Y / _cellSize), 0, Math.Max(0, _rows - 1));
        int target = Math.Clamp(row * _numCols + col, 0, _orderedPaths.Count - 1);
        int cur    = _orderedPaths.IndexOf(_dragSource);
        if (cur < 0 || cur == target) return;

        _orderedPaths.RemoveAt(cur);
        _orderedPaths.Insert(Math.Clamp(target, 0, _orderedPaths.Count), _dragSource);
        LayoutButtons();
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_reordering)
        {
            ReleaseMouseCapture();
            PersistOrder();
            e.Handled = true;   // a completed reorder must not also launch the icon
        }
        _reordering = false;
        _dragSource = null;
        if (_runningTargets.Count != 0) QueueRunningUpdate();
        base.OnPreviewMouseLeftButtonUp(e);
    }

    // Walk up from the hit element to the icon Button and return its file path (its Tag), or null.
    private static string? FindButtonPath(DependencyObject? node)
    {
        while (node != null && node is not Button) node = VisualTreeHelper.GetParent(node);
        return (node as Button)?.Tag as string;
    }

    private void PersistOrder()
    {
        var merged = ShortcutRunningPolicy.MergeVisibleOrder(_allOrderedPaths, _orderedPaths);
        _allOrderedPaths.Clear();
        _allOrderedPaths.AddRange(merged);
        _item.IconOrder.Clear();
        foreach (var p in _allOrderedPaths) _item.IconOrder.Add(p);
        // Persist to disk immediately so the custom order survives a restart.
        SettingsService.Save();
    }

    #endregion
}
