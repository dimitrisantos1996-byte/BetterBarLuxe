using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BetterBarApp.Models;
using BetterBarApp.Services;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;

namespace BetterBarApp.Controls;

/// <summary>
/// Renders the Windows notification-area (system tray) icons, laid out exactly like the Launcher
/// (rows / spacing / margin). The clock never appears here; the sound icon is excluded by default.
///
/// This control is a pure CONSUMER: <see cref="TrayHostService"/> hosts the tray on its own thread
/// and publishes a frozen <see cref="TrayIconSnapshot"/> list (batched to ≤2/sec). We just re-flow the
/// grid whenever a new snapshot arrives, and forward mouse interaction back to the live icon via
/// <see cref="TrayHostService.Post"/> so the owning app's click/menu behaviour works as in Explorer.
/// </summary>
public partial class SystemTrayControl : UserControl
{
    private readonly SystemTrayItem _item;
    private readonly bool _verticalBar;
    private double _lastBuiltHeight = -1;

    public bool IsOverflowOpen => OverflowPopup.IsOpen;

    private void OverflowPopup_StateChanged(object? sender, EventArgs e)
    {
        if (Window.GetWindow(this) is BetterBarApp.Windows.PanelWindow panel)
            panel.RefreshAutoHideState();
    }

    public SystemTrayControl(SystemTrayItem item, bool verticalBar = false)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        Loaded   += OnLoaded;
        Unloaded += OnUnloaded;
        OverflowPopup.Opened += OverflowPopup_StateChanged;
        OverflowPopup.Closed += OverflowPopup_StateChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SizeChanged += OnSizeChanged;
        TrayHostService.Ensure();
        TrayHostService.SnapshotChanged += OnSnapshotChanged;
        Rebuild();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SizeChanged -= OnSizeChanged;
        TrayHostService.SnapshotChanged -= OnSnapshotChanged;
    }

    // Fires on the tray thread → marshal to the UI thread before touching WPF.
    private void OnSnapshotChanged() => Dispatcher.BeginInvoke(Rebuild);

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_verticalBar ? !e.WidthChanged : !e.HeightChanged) return;
        if (Math.Abs((_verticalBar ? ActualWidth : ActualHeight) - _lastBuiltHeight) < 1.0) return;
        Rebuild();
    }

    private IEnumerable<TrayIconSnapshot> Icons()
    {
        foreach (var snap in TrayHostService.Snapshot)
        {
            if (_item.ExcludeSound      && snap.Guid == NotificationArea.VOLUME_GUID)     continue;
            if (_item.ExcludeMicrophone && snap.Guid == NotificationArea.MICROPHONE_GUID) continue;
            yield return snap;
        }
    }

    private void Rebuild()
    {
        double span = _verticalBar ? ActualWidth : ActualHeight;
        if (span <= 0) return;
        _lastBuiltHeight = span;

        int    rows    = _verticalBar ? 1 : Math.Max(1, _item.Rows);
        double spacing = _item.IconSpacing;
        double panelH  = span;
        const double minIcon = 8.0;

        // Same clamping as the Launcher: a cell (icon + spacing) is the highlightable container;
        // the margin is reduced if needed so every row keeps a usable icon size.
        double minCell   = minIcon + spacing;
        double maxMargin = Math.Max(0, (panelH - rows * minCell) / 2.0);
        double margin    = Math.Clamp(_item.IconMargin, 0, maxMargin);

        double availH   = panelH - 2 * margin;
        double cellSize = Math.Floor(availH / rows);
        double iconSize = Math.Max(minIcon, cellSize - spacing);

        OuterBorder.Padding = new Thickness(margin);

        var icons = Icons().ToList();
        var pinnedIcons = icons.Where(x => x.IsPinned).OrderBy(x => x.PinOrder).ToList();
        var hiddenIcons = icons.Where(x => !x.IsPinned).OrderBy(x => x.Title).ToList();
        IconPanel.Children.Clear();

        // Always provide the chevron: users need a way to manage pinned icons even
        // when there are currently no hidden ones.
        int n = pinnedIcons.Count + 1;
        if (n == 0)
        {
            if (_verticalBar) { Height = 2 * margin; Width = double.NaN; }
            else Width = 2 * margin;
            IconPanel.Width = 0;
            IconPanel.Height = 0;
            InvalidatePanelMeasure();
            return;
        }

        int numCols   = _verticalBar ? 1 : (int)Math.Ceiling((double)n / rows);
        double innerW = numCols * cellSize;
        double innerH = (_verticalBar ? n : rows) * cellSize;

        if (_verticalBar) { Height = 2 * margin + innerH; Width = double.NaN; }
        else Width = 2 * margin + innerW;
        IconPanel.Width  = innerW;
        IconPanel.Height = innerH;

        for (int i = 0; i < n; i++)
        {
            var btn = i == pinnedIcons.Count
                ? BuildOverflowButton(cellSize, hiddenIcons.Count)
                : BuildIconButton(pinnedIcons[i], cellSize, iconSize);
            int row = i / numCols;
            int col = i % numCols;
            Canvas.SetLeft(btn, col * cellSize);
            Canvas.SetTop(btn,  row * cellSize);
            IconPanel.Children.Add(btn);
        }

        BuildOverflowRows(pinnedIcons, hiddenIcons);
        InvalidatePanelMeasure();
    }

    private const string TrayDragFormat = "BetterBarLuxe.TrayIconIdentifier";

    private Button BuildOverflowButton(double cellSize, int hiddenCount)
    {
        var btn = new Button
        {
            Width = cellSize, Height = cellSize,
            ToolTip = hiddenCount == 0 ? "Manage notification icons" : $"Show {hiddenCount} hidden notification icons",
            Content = new TextBlock { Text = "⌃", FontSize = 19, TextAlignment = TextAlignment.Center },
        };
        if (TryFindResource("BarIconButton") is Style style) btn.Style = style;
        btn.Click += (_, _) =>
        {
            OverflowPopup.PlacementTarget = btn;
            // Open toward the usable desktop area on all four taskbar edges.
            var position = (Window.GetWindow(this) as BetterBarApp.Windows.PanelWindow)?.Panel.Position
                           ?? (_verticalBar ? PanelPosition.Left : PanelPosition.Bottom);
            OverflowPopup.Placement = position switch
            {
                PanelPosition.Left => PlacementMode.Right,
                PanelPosition.Right => PlacementMode.Left,
                PanelPosition.Top => PlacementMode.Bottom,
                _ => PlacementMode.Top,
            };
            OverflowPopup.IsOpen = !OverflowPopup.IsOpen;
        };
        btn.AllowDrop = true;
        btn.DragOver += Overflow_DragOver;
        btn.Drop += Overflow_Drop;
        return btn;
    }

    private void BuildOverflowRows(
        IReadOnlyList<TrayIconSnapshot> pinned,
        IReadOnlyList<TrayIconSnapshot> hidden)
    {
        OverflowRows.Children.Clear();
        AddGroupHeading("Hidden icons", hidden.Count);
        foreach (var icon in hidden) AddIconRow(icon, pinned: false);
        AddGroupHeading("Visible on BBL", pinned.Count);
        foreach (var icon in pinned) AddIconRow(icon, pinned: true);
    }

    private void AddGroupHeading(string title, int count)
    {
        OverflowRows.Children.Add(new TextBlock
        {
            Text = $"{title} ({count})", FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 8, 0, 5),
        });
    }

    private void AddIconRow(TrayIconSnapshot snap, bool pinned)
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };

        var action = new Button
        {
            Content = pinned ? "Hide" : "Pin",
            Padding = new Thickness(7, 3, 7, 3),
            MinWidth = 44,
            ToolTip = pinned ? "Move to BBL overflow" : "Show on this BBL taskbar",
        };
        action.Click += (_, _) => TrayHostService.SetPinned(snap.Identifier, !pinned);
        DockPanel.SetDock(action, Dock.Right);
        line.Children.Add(action);

        var dragHandle = new TextBlock
        {
            Text = "⋮⋮", FontSize = 18, Padding = new Thickness(6, 3, 6, 3),
            Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Drag to move this notification icon",
        };
        AttachDragHandle(dragHandle, snap.Identifier);
        DockPanel.SetDock(dragHandle, Dock.Left);
        line.Children.Add(dragHandle);

        var icon = BuildIconButton(snap, 28, 22);
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);

        line.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(snap.Title) ? "Notification icon" : snap.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 5, 0),
            MaxWidth = 190,
            ToolTip = snap.Title,
        });
        OverflowRows.Children.Add(line);
    }

    private static void AttachDragHandle(FrameworkElement handle, string identifier)
    {
        Point? start = null;
        handle.PreviewMouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(null);
            e.Handled = true;
        };
        handle.PreviewMouseMove += (_, e) =>
        {
            if (start == null || e.LeftButton != MouseButtonState.Pressed) return;
            Point now = e.GetPosition(null);
            if (Math.Abs(now.X - start.Value.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y - start.Value.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            DragDrop.DoDragDrop(handle,
                new DataObject(TrayDragFormat, identifier), DragDropEffects.Move);
        };
        handle.PreviewMouseLeftButtonUp += (_, _) => start = null;
    }

    private static void AcceptDrag(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(TrayDragFormat)
            ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Pinned_DragOver(object sender, DragEventArgs e) => AcceptDrag(e);
    private void Overflow_DragOver(object sender, DragEventArgs e) => AcceptDrag(e);

    private void Pinned_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TrayDragFormat) is string id)
            TrayHostService.SetPinned(id, true);
        e.Handled = true;
    }

    private void Overflow_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TrayDragFormat) is string id)
            TrayHostService.SetPinned(id, false);
        e.Handled = true;
    }

    // Our Width changed in place; make the owning panel re-discover it (see BarItemsPanel.InvalidateForChild).
    private void InvalidatePanelMeasure() => BarItemsPanel.InvalidateForChild(this);

    private Button BuildIconButton(TrayIconSnapshot snap, double cellSize, double iconSize)
    {
        var img = new Image
        {
            Width = iconSize, Height = iconSize,
            Stretch = Stretch.Uniform, SnapsToDevicePixels = true,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Source = snap.Icon,
        };

        var btn = new Button { Width = cellSize, Height = cellSize, Content = img, ToolTip = snap.Title };
        if (TryFindResource("BarIconButton") is Style style) btn.Style = style;

        var ni = snap.Source;
        int DblTime() => System.Windows.Forms.SystemInformation.DoubleClickTime;

        // Capture cursor position / hit rect on the UI thread, then run the interaction on the tray
        // thread where the live NotifyIcon lives.
        btn.MouseEnter += (_, _) =>
        {
            var p = MouseHelper.GetCursorPositionParam();
            SetPlacement(btn, ni);
            TrayHostService.Post(() => ni.IconMouseEnter(p));
        };
        btn.MouseLeave += (_, _) =>
        {
            var p = MouseHelper.GetCursorPositionParam();
            TrayHostService.Post(() => ni.IconMouseLeave(p));
        };
        btn.MouseMove += (_, _) =>
        {
            var p = MouseHelper.GetCursorPositionParam();
            TrayHostService.Post(() => ni.IconMouseMove(p));
        };
        btn.PreviewMouseDown += (_, e) =>
        {
            var p = MouseHelper.GetCursorPositionParam();
            var button = e.ChangedButton;
            int dt = DblTime();
            SetPlacement(btn, ni);
            TrayHostService.Post(() => ni.IconMouseDown(button, p, dt));
        };
        btn.PreviewMouseUp += (_, e) =>
        {
            var p = MouseHelper.GetCursorPositionParam();
            var button = e.ChangedButton;
            int dt = DblTime();
            TrayHostService.Post(() => ni.IconMouseUp(button, p, dt));
            e.Handled = true;   // don't bubble to the panel's own right-click menu
        };

        return btn;
    }

    // Tell the icon's owner where the icon sits on screen (physical px) so its menu/flyout appears
    // next to it. The rect is computed on the UI thread; the assignment is marshalled to the tray thread.
    private static void SetPlacement(FrameworkElement el, NotifyIcon ni)
    {
        try
        {
            var tl = el.PointToScreen(new Point(0, 0));
            var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
            var rect = new NativeMethods.Rect
            {
                Left = (int)tl.X, Top = (int)tl.Y, Right = (int)br.X, Bottom = (int)br.Y,
            };
            TrayHostService.Post(() => ni.Placement = rect);
        }
        catch { }
    }
}
