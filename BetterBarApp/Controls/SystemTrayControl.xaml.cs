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
    private DispatcherTimer? _contextMenuDismissTimer;
    private FrameworkElement? _dragOrigin;
    private Point? _dragStart;

    // A fresh tray snapshot does not imply a new visual tree. Keep current
    // Button instances, mouse capture, flyout anchoring and hover state intact
    // unless icon membership, order or cell geometry genuinely changes.
    private List<TrayIconSnapshot> _renderedPinned = [];
    private List<TrayIconSnapshot> _renderedHidden = [];
    private bool _hasRendered;
    private readonly List<Button> _barTiles = [];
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
        StopContextMenuDismiss();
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
        if (!OverflowPopup.IsOpen)
        {
            StopContextMenuDismiss();
            if (!_dragInProgress) OverflowPopup.StaysOpen = false;
        }
        if (Window.GetWindow(this) is BetterBarApp.Windows.PanelWindow panel)
            panel.RefreshAutoHideState();
    }

    // External tray menus take native mouse capture. Keep the overflow open
    // without trying to recapture the mouse from the application. While held,
    // retain left-click light-dismiss using a small, temporary input poll.
    private void KeepOverflowOpenForContextMenu()
    {
        if (!OverflowPopup.IsOpen) return;
        OverflowPopup.StaysOpen = true;
        if (_contextMenuDismissTimer != null) return;
        _contextMenuDismissTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        _contextMenuDismissTimer.Tick += OnContextMenuDismissTick;
        _contextMenuDismissTimer.Start();
    }

    private void StopContextMenuDismiss()
    {
        if (_contextMenuDismissTimer == null) return;
        _contextMenuDismissTimer.Stop();
        _contextMenuDismissTimer.Tick -= OnContextMenuDismissTick;
        _contextMenuDismissTimer = null;
    }

    private void OnContextMenuDismissTick(object? sender, EventArgs e)
    {
        if (!OverflowPopup.IsOpen)
        {
            StopContextMenuDismiss();
            return;
        }
        if (_dragInProgress ||
            (System.Windows.Forms.Control.MouseButtons & System.Windows.Forms.MouseButtons.Left) == 0)
            return;

        var cursor = System.Windows.Forms.Cursor.Position;
        var point = new Point(cursor.X, cursor.Y);
        // Let the icon/close/chevron handlers complete their own clicks;
        // closing on chevron mouse-down would make its Click reopen the popup.
        if (IsInsideScreenPoint(OverflowPopup.Child as FrameworkElement, point) ||
            IsInsideScreenPoint(_overflowButton, point)) return;
        OverflowPopup.IsOpen = false;
    }

    private static bool IsInsideScreenPoint(FrameworkElement? element, Point screenPoint)
    {
        if (element == null || !element.IsVisible ||
            PresentationSource.FromVisual(element) == null) return false;
        var local = element.PointFromScreen(screenPoint);
        return new Rect(0, 0, element.ActualWidth, element.ActualHeight).Contains(local);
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
        bool sameBarStructure = _hasRendered
            && _renderedRows == rows
            && Math.Abs(_renderedMargin - margin) < 0.1
            && Math.Abs(_renderedCell - cellSize) < 0.1
            && Math.Abs(_renderedIconSize - iconSize) < 0.1
            && SameIconSlots(_renderedPinned, pinned);
        bool samePinned = _hasRendered && SameIconSlots(_renderedPinned, pinned);
        bool sameHidden = _hasRendered && SameIconSlots(_renderedHidden, hidden);

        // A hidden icon appearing/disappearing must not replace the visible tray
        // or its overflow anchor (especially between a mouse-down and mouse-up).
        if (sameBarStructure)
        {
            RefreshExistingIconTiles(_barTiles, _renderedPinned, pinned);
        }
        else
        {
            LayoutBar(pinned, hidden.Count, rows, margin, cellSize, iconSize);
        }

        if (samePinned)
            RefreshExistingIconTiles(PinnedGrid.Children.OfType<Button>().ToList(), _renderedPinned, pinned);
        else
            FillGrid(PinnedGrid, pinned);
        if (sameHidden)
            RefreshExistingIconTiles(HiddenGrid.Children.OfType<Button>().ToList(), _renderedHidden, hidden);
        else
            FillGrid(HiddenGrid, hidden);

        PinnedCount.Text = pinned.Count.ToString();
        HiddenCount.Text = hidden.Count.ToString();
        if (_overflowButton != null)
            _overflowButton.ToolTip = OverflowToolTip(hidden.Count);
        _renderedPinned = pinned;
        _renderedHidden = hidden;

        _renderedRows = rows;
        _renderedMargin = margin;
        _renderedCell = cellSize;
        _renderedIconSize = iconSize;
        _hasRendered = true;
    }

    private void LayoutBar(IReadOnlyList<TrayIconSnapshot> pinned, int hiddenCount,
                           int rows, double margin, double cellSize, double iconSize)
    {
        OuterBorder.Padding = new Thickness(margin);
        int n = pinned.Count + 1;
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
        // The chevron is a permanent first cell, like Explorer. Keep its
        // instance attached even when the pinned list or cell size changes.
        if (_overflowButton == null)
        {
            _overflowButton = BuildOverflowButton(cellSize, hiddenCount);
            IconPanel.Children.Add(_overflowButton);
        }
        _overflowButton.Width = _overflowButton.Height = cellSize;
        if (_overflowButton.Content is FrameworkElement glyph)
            glyph.Width = glyph.Height = Math.Max(1, Math.Min(14, cellSize * .55));
        Canvas.SetLeft(_overflowButton, 0);
        Canvas.SetTop(_overflowButton, 0);
        Panel.SetZIndex(_overflowButton, 1);

        // Reuse live icon buttons by owner identity, even if another icon was
        // inserted/removed or the available width changed.
        var previous = _barTiles.ToArray();
        var next = new List<Button>();
        for (int i = 0; i < pinned.Count; i++)
        {
            var snap = pinned[i];
            int old = _renderedPinned.FindIndex(x =>
                ReferenceEquals(x.Source, snap.Source) &&
                string.Equals(x.Identifier, snap.Identifier, StringComparison.OrdinalIgnoreCase));
            var btn = old >= 0 && old < previous.Length && !next.Contains(previous[old])
                ? previous[old]
                : BuildIconButton(snap, cellSize, iconSize, draggable: true, onBar: true);
            btn.Width = btn.Height = cellSize;
            btn.ToolTip = snap.Title;
            if (btn.Content is Image image)
            {
                image.Width = image.Height = iconSize;
                if (old >= 0 && !ReferenceEquals(_renderedPinned[old].Icon, snap.Icon))
                    IconTintService.SetOriginal(image, snap.Icon, _item.BypassIconTint);
            }
            int slot = i + 1; // slot zero is never occupied by a notification icon
            Canvas.SetLeft(btn, (slot % numCols) * cellSize);
            Canvas.SetTop(btn, (slot / numCols) * cellSize);
            if (!IconPanel.Children.Contains(btn)) IconPanel.Children.Add(btn);
            next.Add(btn);
        }
        foreach (var old in previous)
            if (!next.Contains(old)) IconPanel.Children.Remove(old);
        _barTiles.Clear();
        _barTiles.AddRange(next);
        BarItemsPanel.InvalidateForChild(this);
    }

    private static bool SameIconSlots(
        IReadOnlyList<TrayIconSnapshot> previous,
        IReadOnlyList<TrayIconSnapshot> current) =>
        TrayVisualIdentity.SameSlots(previous, current,
            static icon => icon.Identifier, static icon => icon.Source);

    private void RefreshExistingIconTiles(
        IReadOnlyList<Button> children,
        IReadOnlyList<TrayIconSnapshot> previous,
        IReadOnlyList<TrayIconSnapshot> current)
    {
        // Only icon buttons are supplied; the stable chevron is independent.
        for (int i = 0; i < current.Count; i++)
        {
            var button = children[i];
            if (!string.Equals(previous[i].Title, current[i].Title,
                    StringComparison.Ordinal))
                button.ToolTip = current[i].Title;
            if (button.Content is Image image && current[i].Icon != null &&
                !ReferenceEquals(previous[i].Icon, current[i].Icon))
                IconTintService.SetOriginal(image, current[i].Icon, _item.BypassIconTint);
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

    private static string OverflowToolTip(int hiddenCount) =>
        hiddenCount == 0 ? "Manage notification icons" :
            $"Show {hiddenCount} hidden notification icons";

    private Button BuildOverflowButton(double cellSize, int hiddenCount)
    {
        // Vector chevron: no font fallback, baseline or text clipping.
        var glyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,65 L50,15 L100,65 L85,80 L50,45 L15,80 Z"),
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false,
        };
        glyph.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TaskBtnFg");
        var btn = new Button
        {
            Width = cellSize, Height = cellSize,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = OverflowToolTip(hiddenCount),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = glyph,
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
                OverflowPopup.StaysOpen = _contextMenuDismissTimer != null;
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
        IconTintService.SetOriginal(iconImage, snapshot.Icon, _item.BypassIconTint);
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
            if (e.ChangedButton == MouseButton.Right)
            {
                // Complete the right-click on release. The tray STA receives a
                // single transaction (placement + down + up) rather than two
                // callbacks which can be separated by a snapshot/hover update.
                e.Handled = true;
                return;
            }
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
                    if (!onBar) OverflowPopup.IsOpen = false;
                    e.Handled = true;
                    return;
                }
            }
            var p = MouseHelper.GetCursorPositionParam();
            var clicked = e.ChangedButton;
            if (clicked == MouseButton.Right)
            {
                // Grant the owner foreground permission while processing the
                // real user input, not only later on the background tray STA.
                // If the clicked secondary bar has not acquired activation,
                // retry from that bar, never from the primary monitor.
                if (!TrayHostService.GrantMenuForeground(snapshot.OwnerProcessId) && onBar &&
                    Window.GetWindow(button) is { IsActive: false } host)
                {
                    host.Activate();
                    TrayHostService.GrantMenuForeground(snapshot.OwnerProcessId);
                }

                var placement = CapturePlacement(button);
                if (!onBar) KeepOverflowOpenForContextMenu();
                if (Window.GetWindow(this) is BetterBarApp.Windows.PanelWindow panel)
                    panel.HoldForNativeTrayMenu(snapshot.OwnerThreadId);
                TrayHostService.Post(() =>
                {
                    if (placement.HasValue) owner.Placement = placement.Value;
                    owner.IconMouseDown(MouseButton.Right, p, doubleClickMs);
                    owner.IconMouseUp(MouseButton.Right, p, doubleClickMs);
                });
            }
            else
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
        var placement = CapturePlacement(control);
        if (placement.HasValue)
            TrayHostService.Post(() => icon.Placement = placement.Value);
    }

    private static NativeMethods.Rect? CapturePlacement(FrameworkElement control)
    {
        try
        {
            var topLeft = control.PointToScreen(new Point(0, 0));
            var bottomRight = control.PointToScreen(
                new Point(control.ActualWidth, control.ActualHeight));
            return new NativeMethods.Rect
            {
                Left = (int)topLeft.X, Top = (int)topLeft.Y,
                Right = (int)bottomRight.X, Bottom = (int)bottomRight.Y,
            };
        }
        catch { return null; /* control may have disappeared while the tray is updating */ }
    }
}
