using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterBarApp.Models;
using BetterBarApp.Services;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;

namespace BetterBarApp.Controls;

/// <summary>
/// BBL's real app notification-icon host: compact pinned icons on the taskbar
/// and two draggable, icon-only grids in the overflow (pinned and hidden).
/// Pin state is persisted by TrayHostService, independently of Explorer.
/// </summary>
public partial class SystemTrayControl : UserControl
{
    private const string TrayDragFormat = "BetterBarLuxe.TrayIconIdentifier";
    private const double OverflowCell = 32;
    private const double OverflowIcon = 18;

    private readonly SystemTrayItem _item;
    private readonly bool _verticalBar;
    private double _lastBuiltHeight = -1;
    private Button? _overflowButton;
    private bool _dragInProgress;
    private bool _rebuildPending;
    private bool _suppressLeftMouseUp;
    private FrameworkElement? _dragOrigin;
    private Point? _dragStart;

    // A fresh tray snapshot does not imply a new visual tree. Keep current
    // Button instances, mouse capture, flyout anchoring and hover state intact
    // unless icon membership, order or cell geometry genuinely changes.
    private List<TrayIconSnapshot> _renderedPinned = [];
    private List<TrayIconSnapshot> _renderedHidden = [];
    private bool _hasRendered;
    private int _renderedRows;
    private double _renderedMargin, _renderedCell, _renderedIconSize;

    private Brush DropRest => TryFindResource("TaskBtnHoverBg") as Brush
                              ?? Brushes.Transparent;
    private Brush DropHover => TryFindResource("Accent") as Brush
                               ?? Brushes.DodgerBlue;

    public bool IsOverflowOpen => OverflowPopup.IsOpen;

    public SystemTrayControl(SystemTrayItem item, bool verticalBar = false)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        OverflowPopup.Opened += OnPopupChanged;
        OverflowPopup.Closed += OnPopupChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SizeChanged += OnSizeChanged;
        TrayHostService.Ensure();
        TrayHostService.SnapshotChanged += OnSnapshotChanged;
        ThemeService.PaletteChanged += OnPaletteChanged;
        IconTintService.SettingsChanged += OnIconTintChanged;
        Rebuild();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SizeChanged -= OnSizeChanged;
        TrayHostService.SnapshotChanged -= OnSnapshotChanged;
        ThemeService.PaletteChanged -= OnPaletteChanged;
        IconTintService.SettingsChanged -= OnIconTintChanged;
        OverflowPopup.IsOpen = false;
        OverflowPopup.StaysOpen = false;
        _dragInProgress = false;
        _dragOrigin = null;
        _dragStart = null;
        _hasRendered = false;
        _renderedPinned.Clear();
        _renderedHidden.Clear();
    }

    private void OnIconTintChanged()
    {
        // Refresh the ORIGINAL sources rather than recolouring already-tinted
        // images. Both overflow grids and pinned bar buttons update immediately.
        foreach (var button in IconPanel.Children.OfType<Button>())
            if (button.Content is Image image) IconTintService.Refresh(image);
        foreach (var button in PinnedGrid.Children.OfType<Button>())
            if (button.Content is Image image) IconTintService.Refresh(image);
        foreach (var button in HiddenGrid.Children.OfType<Button>())
            if (button.Content is Image image) IconTintService.Refresh(image);
    }

    private void OnPaletteChanged()
    {
        if (!_dragInProgress)
            ResetDropHighlight();
    }

    private void OnPopupChanged(object? sender, EventArgs e)
    {
        if (!OverflowPopup.IsOpen && !_dragInProgress)
            OverflowPopup.StaysOpen = false;
        if (Window.GetWindow(this) is BetterBarApp.Windows.PanelWindow panel)
            panel.RefreshAutoHideState();
    }

    private void CloseOverflow_Click(object sender, RoutedEventArgs e) =>
        OverflowPopup.IsOpen = false;

    // The service publishes from its STA tray thread, so UI updates are dispatched.
    private void OnSnapshotChanged() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Rebuild));

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_verticalBar ? !e.WidthChanged : !e.HeightChanged) return;
        if (Math.Abs((_verticalBar ? ActualWidth : ActualHeight) - _lastBuiltHeight) < 1.0)
            return;
        Rebuild();
    }

    private IEnumerable<TrayIconSnapshot> Icons()
    {
        foreach (var icon in TrayHostService.Snapshot)
        {
            if (_item.ExcludeSound && icon.Guid == NotificationArea.VOLUME_GUID) continue;
            if (_item.ExcludeMicrophone && icon.Guid == NotificationArea.MICROPHONE_GUID) continue;
            yield return icon;
        }
    }

    private void Rebuild()
    {
        if (_dragInProgress)
        {
            _rebuildPending = true;
            return;
        }

        double span = _verticalBar ? ActualWidth : ActualHeight;
        if (span <= 0) return;
        _lastBuiltHeight = span;

        var icons = Icons().ToList();
        var pinned = icons.Where(x => x.IsPinned).OrderBy(x => x.PinOrder).ToList();
        var hidden = icons.Where(x => !x.IsPinned).OrderBy(x => x.Title).ToList();

        int n = pinned.Count + 1; // Always show the chevron to manage both grids.
        int rows = _verticalBar ? 1 : Math.Min(Math.Max(1, _item.Rows), n);
        double spacing = Math.Max(0, _item.IconSpacing);
        double iconRequested = Math.Clamp(_item.IconSize, 8, 32);
        const double minCell = 9;

        double margin = Math.Clamp(_item.IconMargin, 0,
            Math.Max(0, (span - rows * minCell) / 2));
        double rowSpace = Math.Max(1, (span - 2 * margin) / rows);
        // Do NOT stretch small tray icons to the entire bar thickness.
        double cellSize = Math.Max(1,
            Math.Min(Math.Floor(rowSpace), iconRequested + spacing + 4));
        double iconSize = Math.Max(1, Math.Min(iconRequested, cellSize - 4));

        // On icon/title/mouse updates do NOT Clear() and recreate Button and
        // Image elements. That was causing the chevron and pinned icons to
        // flicker, generating another MouseLeave/Enter and yet more snapshots.
        bool sameStructure = _hasRendered
            && _renderedRows == rows
            && Math.Abs(_renderedMargin - margin) < 0.1
            && Math.Abs(_renderedCell - cellSize) < 0.1
            && Math.Abs(_renderedIconSize - iconSize) < 0.1
            && SameIconSlots(_renderedPinned, pinned)
            && SameIconSlots(_renderedHidden, hidden);

        if (sameStructure)
        {
            RefreshExistingIconTiles(IconPanel.Children, _renderedPinned, pinned);
            RefreshExistingIconTiles(PinnedGrid.Children, _renderedPinned, pinned);
            RefreshExistingIconTiles(HiddenGrid.Children, _renderedHidden, hidden);
            _renderedPinned = pinned;
            _renderedHidden = hidden;
            return;
        }

        _renderedRows = rows;
        _renderedMargin = margin;
        _renderedCell = cellSize;
        _renderedIconSize = iconSize;
        _hasRendered = true;

        OuterBorder.Padding = new Thickness(margin);
        int numCols = _verticalBar ? 1 : (int)Math.Ceiling((double)n / rows);
        double innerW = numCols * cellSize;
        double innerH = (_verticalBar ? n : rows) * cellSize;

        if (_verticalBar)
        {
            Height = 2 * margin + innerH;
            Width = double.NaN;
        }
        else
        {
            Width = 2 * margin + innerW;
            Height = double.NaN;
        }
        IconPanel.Width = innerW;
        IconPanel.Height = innerH;
        IconPanel.Children.Clear();

        for (int i = 0; i < n; i++)
        {
            var btn = i == pinned.Count
                ? BuildOverflowButton(cellSize, hidden.Count)
                : BuildIconButton(pinned[i], cellSize, iconSize, draggable: true, onBar: true);
            int row = i / numCols;
            int col = i % numCols;
            Canvas.SetLeft(btn, col * cellSize);
            Canvas.SetTop(btn, row * cellSize);
            IconPanel.Children.Add(btn);
        }

        FillGrid(PinnedGrid, pinned);
        FillGrid(HiddenGrid, hidden);
        PinnedCount.Text = pinned.Count.ToString();
        HiddenCount.Text = hidden.Count.ToString();
        _renderedPinned = pinned;
        _renderedHidden = hidden;

        BarItemsPanel.InvalidateForChild(this);
    }

    private static bool SameIconSlots(
        IReadOnlyList<TrayIconSnapshot> previous,
        IReadOnlyList<TrayIconSnapshot> current)
    {
        if (previous.Count != current.Count) return false;
        for (int i = 0; i < current.Count; i++)
        {
            if (!string.Equals(previous[i].Identifier, current[i].Identifier,
                    StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(previous[i].Source, current[i].Source))
                return false;
        }
        return true;
    }

    private static void RefreshExistingIconTiles(
        UIElementCollection children,
        IReadOnlyList<TrayIconSnapshot> previous,
        IReadOnlyList<TrayIconSnapshot> current)
    {
        // The taskbar collection has an extra chevron at the end; the grid
        // collections have exactly the icon slots. Both start at index zero.
        for (int i = 0; i < current.Count; i++)
        {
            if (children[i] is not Button button) continue;
            if (!string.Equals(previous[i].Title, current[i].Title,
                    StringComparison.Ordinal))
                button.ToolTip = current[i].Title;
            if (button.Content is Image image && current[i].Icon != null &&
                !ReferenceEquals(previous[i].Icon, current[i].Icon))
                IconTintService.SetOriginal(image, current[i].Icon);
        }
    }

    private void FillGrid(UniformGrid grid, IReadOnlyList<TrayIconSnapshot> icons)
    {
        grid.Children.Clear();
        // Empty sections stay as clean, hit-testable boxes (see MinHeight and
        // AllowDrop on the parent Border). Text placeholders would be squeezed
        // into one 32px UniformGrid cell and break the Windows-like icon layout.
        foreach (var snap in icons)
            grid.Children.Add(BuildIconButton(snap, OverflowCell, OverflowIcon,
                draggable: true, onBar: false));
    }

    private Button BuildOverflowButton(double cellSize, int hiddenCount)
    {
        var btn = new Button
        {
            Width = cellSize, Height = cellSize,
            ToolTip = hiddenCount == 0 ? "Manage notification icons" :
                $"Show {hiddenCount} hidden notification icons",
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new TextBlock
            {
                Text = "⌃", FontSize = Math.Min(16, cellSize * .7),
                TextAlignment = TextAlignment.Center,
            },
        };
        if (TryFindResource("BarIconButton") is Style style) btn.Style = style;
        btn.Click += (_, _) =>
        {
            if (OverflowPopup.IsOpen)
                OverflowPopup.IsOpen = false;
            else
                OpenOverflow(btn);
        };
        _overflowButton = btn;
        // Dropping on the chevron/visible bar always pins an icon.
        btn.AllowDrop = true;
        btn.PreviewDragOver += Pinned_DragOver;
        btn.PreviewDrop += Pinned_Drop;
        return btn;
    }

    private void OpenOverflow(FrameworkElement source)
    {
        OverflowPopup.PlacementTarget = _overflowButton ?? source;
        var position = (Window.GetWindow(this) as BetterBarApp.Windows.PanelWindow)?.Panel.Position
                       ?? (_verticalBar ? PanelPosition.Left : PanelPosition.Bottom);
        OverflowPopup.Placement = position switch
        {
            PanelPosition.Left => PlacementMode.Right,
            PanelPosition.Right => PlacementMode.Left,
            PanelPosition.Top => PlacementMode.Bottom,
            _ => PlacementMode.Top,
        };
        OverflowPopup.IsOpen = true;
    }

    private void StartIconDrag(FrameworkElement source, string identifier, bool onBar)
    {
        if (_dragInProgress || string.IsNullOrWhiteSpace(identifier)) return;
        _dragInProgress = true;
        _suppressLeftMouseUp = true;
        _dragOrigin = null;
        _dragStart = null;
        try
        {
            // The drop target must survive the OLE drag's mouse capture change.
            OverflowPopup.StaysOpen = true;
            // Dragging an icon straight off the bar also exposes the two grids.
            if (onBar && !OverflowPopup.IsOpen)
                OpenOverflow(source);
            DragDrop.DoDragDrop(source,
                new DataObject(TrayDragFormat, identifier),
                DragDropEffects.Move);
        }
        finally
        {
            _dragInProgress = false;
            _dragOrigin = null;
            _dragStart = null;
            // Drop callbacks run before DoDragDrop returns. Restore light-dismiss
            // and render the updated pinning only after drag is completely over.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                OverflowPopup.StaysOpen = false;
                ResetDropHighlight();
                if (_rebuildPending) { _rebuildPending = false; Rebuild(); }
            }));
        }
    }

    private Button BuildIconButton(TrayIconSnapshot snapshot, double cellSize,
                                   double iconSize, bool draggable, bool onBar)
    {
        var iconImage = new Image
        {
            Width = iconSize, Height = iconSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false,
        };
        IconTintService.SetOriginal(iconImage, snapshot.Icon);
        var button = new Button
        {
            Width = cellSize, Height = cellSize,
            Content = iconImage,
            ToolTip = snapshot.Title,
            MinHeight = 0, MinWidth = 0, Padding = new Thickness(0),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
        };
        if (TryFindResource("BarIconButton") is Style style) button.Style = style;

        var owner = snapshot.Source;
        // Explicit source identity: taskbar cells may happen to be 32px too.
        int doubleClickMs = System.Windows.Forms.SystemInformation.DoubleClickTime;

        button.MouseEnter += (_, _) =>
        {
            var position = MouseHelper.GetCursorPositionParam();
            SetPlacement(button, owner);
            TrayHostService.Post(() => owner.IconMouseEnter(position));
        };
        button.MouseLeave += (_, _) =>
        {
            var position = MouseHelper.GetCursorPositionParam();
            TrayHostService.Post(() => owner.IconMouseLeave(position));
        };
        button.MouseMove += (_, _) =>
        {
            if (_dragInProgress) return;
            var position = MouseHelper.GetCursorPositionParam();
            TrayHostService.Post(() => owner.IconMouseMove(position));
        };

        button.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _suppressLeftMouseUp = false;
                if (draggable)
                {
                    _dragOrigin = button;
                    _dragStart = e.GetPosition(button);
                    // Left-click forwarding is deferred until release to avoid
                    // triggering the app when the gesture becomes a drag.
                    return;
                }
            }
            SetPlacement(button, owner);
            var position = MouseHelper.GetCursorPositionParam();
            var clicked = e.ChangedButton;
            TrayHostService.Post(() => owner.IconMouseDown(clicked, position, doubleClickMs));
        };

        button.PreviewMouseMove += (_, e) =>
        {
            if (!draggable || !_dragStart.HasValue ||
                !ReferenceEquals(_dragOrigin, button) ||
                e.LeftButton != MouseButtonState.Pressed)
                return;
            var point = e.GetPosition(button);
            if (Math.Abs(point.X - _dragStart.Value.X) <
                    SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(point.Y - _dragStart.Value.Y) <
                    SystemParameters.MinimumVerticalDragDistance)
                return;
            e.Handled = true;
            StartIconDrag(button, snapshot.Identifier, onBar);
        };

        button.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _dragOrigin = null;
                _dragStart = null;
                if (_suppressLeftMouseUp)
                {
                    _suppressLeftMouseUp = false;
                    e.Handled = true;
                    return;
                }
                if (draggable)
                {
                    var position = MouseHelper.GetCursorPositionParam();
                    SetPlacement(button, owner);
                    TrayHostService.Post(() =>
                    {
                        owner.IconMouseDown(MouseButton.Left, position, doubleClickMs);
                        owner.IconMouseUp(MouseButton.Left, position, doubleClickMs);
                    });
                    e.Handled = true;
                    return;
                }
            }
            var p = MouseHelper.GetCursorPositionParam();
            var clicked = e.ChangedButton;
            TrayHostService.Post(() => owner.IconMouseUp(clicked, p, doubleClickMs));
            e.Handled = true;
        };

        return button;
    }

    private static void AcceptDrag(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(TrayDragFormat)
            ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Highlight(Border zone, DragEventArgs e)
    {
        AcceptDrag(e);
        zone.Background = e.Effects == DragDropEffects.Move ? DropHover : DropRest;
    }

    private void Pinned_DragEnter(object sender, DragEventArgs e) =>
        Highlight(PinnedDropZone, e);

    private void Hidden_DragEnter(object sender, DragEventArgs e) =>
        Highlight(HiddenDropZone, e);

    private void Pinned_DragOver(object sender, DragEventArgs e)
    {
        AcceptDrag(e);
        if (OverflowPopup.IsOpen)
            PinnedDropZone.Background = e.Effects == DragDropEffects.Move ? DropHover : DropRest;
    }

    private void Hidden_DragOver(object sender, DragEventArgs e)
    {
        Highlight(HiddenDropZone, e);
    }

    private void DropZone_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border zone)
            zone.Background = DropRest;
    }

    private void ResetDropHighlight()
    {
        PinnedDropZone.Background = DropRest;
        HiddenDropZone.Background = DropRest;
    }

    private void Pinned_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TrayDragFormat) is string id)
            TrayHostService.SetPinned(id, true);
        ResetDropHighlight();
        e.Handled = true;
    }

    private void Hidden_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TrayDragFormat) is string id)
            TrayHostService.SetPinned(id, false);
        ResetDropHighlight();
        e.Handled = true;
    }

    private static void SetPlacement(FrameworkElement control, NotifyIcon icon)
    {
        try
        {
            var topLeft = control.PointToScreen(new Point(0, 0));
            var bottomRight = control.PointToScreen(
                new Point(control.ActualWidth, control.ActualHeight));
            var rectangle = new NativeMethods.Rect
            {
                Left = (int)topLeft.X, Top = (int)topLeft.Y,
                Right = (int)bottomRight.X, Bottom = (int)bottomRight.Y,
            };
            TrayHostService.Post(() => icon.Placement = rectangle);
        }
        catch { /* owner may have disappeared while the tray is updating */ }
    }
}
