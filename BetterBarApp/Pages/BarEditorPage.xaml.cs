using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Pages;

/// <summary>
/// In-window editor for a <see cref="BarDefinition"/> (name, height, placements, items),
/// replacing the old BarConfigWindow dialog. Changes apply live: every edit saves and
/// refreshes the affected panels.
/// </summary>
public partial class BarEditorPage : Page
{
    public sealed record ScreenOption(string Label, int Number)
    {
        public override string ToString() => Label;
    }

    private readonly BarDefinition _def;

    public List<ScreenOption> MonitorOptions  { get; } = [];
    public PanelPosition[]    PositionOptions { get; } = { PanelPosition.Bottom, PanelPosition.Top, PanelPosition.Left, PanelPosition.Right };

    private readonly ObservableCollection<PanelConfig> _placements = [];
    private bool _loaded;

    public BarEditorPage()
    {
        _def = SettingsWindow.TakeContext() as BarDefinition
               ?? PanelManager.Definitions.FirstOrDefault()
               ?? PanelManager.NewDefinition();
        InitializeComponent();
        PageScrolling.Attach(PageScroll, GetType().Name);

        foreach (var s in ScreenService.Screens)
            MonitorOptions.Add(new ScreenOption(s.Label, s.Number));

        TitleText.Text = _def.Name;
        NameBox.Text   = _def.Name;
        HeightBox.Value = _def.HeightPx;

        foreach (var p in PanelManager.PanelsFor(_def)) _placements.Add(p);
        PanelsList.ItemsSource = _placements;
        ItemsList.ItemsSource  = _def.Items;
        Unloaded += (_, _) => EndItemDrag();

        _loaded = true;
    }

    private void Apply() { SettingsService.Save(); PanelManager.RefreshDefinition(_def); }

    private void TintBypass_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: BarItem item } box)
        {
            item.BypassIconTint = box.IsChecked == true;
            Apply();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.Navigate(typeof(BarsPage));

    // ── Basics ──
    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded) return;
        _def.Name = NameBox.Text.Trim() is { Length: > 0 } n ? n : "Bar";
        TitleText.Text = _def.Name;
        Apply();
    }

    private void HeightBox_ValueChanged(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        _def.HeightPx = HeightBox.Value;
        Apply();
    }

    // ── Placements ──
    private void AddPanel_Click(object sender, RoutedEventArgs e)
    {
        var panel = new PanelConfig { DefinitionId = _def.Id };
        PanelManager.AddPanel(panel);
        _placements.Add(panel);
        Apply();
    }

    private void RemovePanel_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PanelConfig panel)
        {
            PanelManager.RemovePanel(panel);   // closes its window if live
            _placements.Remove(panel);
            Apply();
        }
    }

    private void EnableToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PanelConfig panel)
        {
            if (panel.IsEnabled) PanelManager.EnablePanel(panel);
            else                 PanelManager.DisablePanel(panel);
            Apply();
        }
    }

    // Auto-hide is a per-placement property; recreate the AppBar to change registration
    // between a work-area-reserving normal bar and a non-reserving auto-hide bar.
    private void AutoHide_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        if ((sender as FrameworkElement)?.DataContext is PanelConfig panel)
        {
            PanelManager.RefreshPanel(panel);
            Apply();
        }
    }

    // Monitor / position changed on an existing placement → re-place it live.
    private void Placement_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if ((sender as FrameworkElement)?.DataContext is PanelConfig panel)
        {
            PanelManager.RefreshPanel(panel);
            Apply();
        }
    }

    // ── Items ──
    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ItemTypePicker(Window.GetWindow(this)!);
        if (picker.ShowDialog() != true || picker.CreatedItem == null) return;

        var item = picker.CreatedItem;
        _def.Items.Add(item);
        Apply();
        SettingsWindow.Navigate(ItemPages.PageTypeFor(item), new ItemEditContext(_def, item));
    }

    private void EditItem_Click(object sender, RoutedEventArgs e) => EditItem(sender);
    private void Item_DoubleClick(object sender, MouseButtonEventArgs e) => EditItem(sender);

    private void EditItem(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is BarItem item)
            SettingsWindow.Navigate(ItemPages.PageTypeFor(item), new ItemEditContext(_def, item));
    }

    private void ConvertItemLocks_Click(object sender,RoutedEventArgs e)
    {
        if(!_def.Items.Any(i=>i.HasFixedPosition)) return;
        if(MessageBox.Show(Window.GetWindow(this),
            "Convert this bar's universal exact position locks into automatic start, centre or end resting groups? Existing separator locks and Start button docking settings are not changed.",
            "BBL item positions",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        foreach(var item in _def.Items.Where(i=>i.HasFixedPosition))
        {
            item.PositionAnchor=item.PositionAnchor switch
            {
                ItemPositionAnchor.Start=>ItemPositionAnchor.RestStart,
                ItemPositionAnchor.Center=>ItemPositionAnchor.RestCenter,
                _=>ItemPositionAnchor.RestEnd
            };
            item.PositionOffset=0;
        }
        Apply();
    }

    private void PositionItem_Click(object sender,RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BarItem item)
            ItemPositionWindow.Open(_def,item,null,Window.GetWindow(this));
    }

    private void CloneItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BarItem item) return;

        var clone = SettingsService.CloneItem(item);
        // Only one grow-to-fill item is honoured per panel, so a clone never inherits it.
        if (clone is IGrowToFillItem g) g.GrowToFill = false;
        // A duplicate should not immediately collide with its original's new anchor.
        clone.PositionAnchor=ItemPositionAnchor.Automatic;
        clone.PositionOffset=0;
        // A copy is a separate widget: give it a fresh identity and its own quick-launch folder
        // rather than a second view of the original's shortcuts.
        QuickLaunchFolders.ResetForClone(clone);

        int i = _def.Items.IndexOf(item);
        _def.Items.Insert(i + 1, clone);   // place the copy right after the original
        Apply();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BarItem item)
        {
            _def.Items.Remove(item);
            Apply();
        }
    }

    private void MoveItemUp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BarItem item)
        {
            int i = _def.Items.IndexOf(item);
            if (i > 0) { _def.Items.Move(i, i - 1); Apply(); }
        }
    }

    private void MoveItemDown_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BarItem item)
        {
            int i = _def.Items.IndexOf(item);
            if (i >= 0 && i < _def.Items.Count - 1) { _def.Items.Move(i, i + 1); Apply(); }
        }
    }

    // Thumb provides real mouse capture, so leaving the small handle does
    // not interrupt the gesture. No OLE drag, serialized payload or hit-test
    // on nested CardControl content is needed for a same-list reorder.
    private BarItem? _draggedItem;
    private Point _dragOrigin;
    private bool _dragMoved;
    private DispatcherTimer? _dragScroll;
    private InsertionMarker? _marker;
    private AdornerLayer? _markerLayer;

    private void Items_DragStarted(object sender, DragStartedEventArgs e)
    {
        EndItemDrag();
        if ((sender as FrameworkElement)?.DataContext is not BarItem item ||
            !_def.Items.Contains(item)) return;
        _draggedItem = item;
        _dragOrigin = Mouse.GetPosition(PageScroll);
        _dragMoved = false;
        e.Handled = true;
    }

    private void Items_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_draggedItem == null) return;
        var delta = Mouse.GetPosition(PageScroll) - _dragOrigin;
        if (!_dragMoved && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragMoved = true;
        if (_dragScroll == null)
        {
            _dragScroll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
            _dragScroll.Tick += DragScroll_Tick;
            _dragScroll.Start();
        }
        UpdateInsertionMarker();
        e.Handled = true;
    }

    private void DragScroll_Tick(object? sender, EventArgs e)
    {
        if (_draggedItem == null || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            EndItemDrag();
            return;
        }
        var p = Mouse.GetPosition(PageScroll);
        if (p.X >= 0 && p.X <= PageScroll.ActualWidth &&
            p.Y >= 0 && p.Y <= PageScroll.ActualHeight)
        {
            const double edge = 30;
            double step = p.Y < edge ? -18 : p.Y > PageScroll.ActualHeight-edge ? 18 : 0;
            if (step != 0)
                PageScroll.ScrollToVerticalOffset(Math.Clamp(PageScroll.VerticalOffset+step,0,PageScroll.ScrollableHeight));
        }
        UpdateInsertionMarker();
    }

    // An insertion slot is between rows, including before the first and after
    // the last. Use generated containers, not the nested visual's DataContext.
    private bool TryGetInsertion(out int slot, out double lineY)
    {
        slot = 0; lineY = 0;
        if (_draggedItem == null || !_dragMoved || ItemsList.ActualWidth <= 0) return false;
        var p = Mouse.GetPosition(ItemsList);
        var viewport = Mouse.GetPosition(PageScroll);
        if (p.X < 0 || p.X > ItemsList.ActualWidth ||
            viewport.Y < 0 || viewport.Y > PageScroll.ActualHeight ||
            viewport.X < 0 || viewport.X > PageScroll.ActualWidth) return false;
        double lastBottom = 0;
        for (int i=0; i<ItemsList.Items.Count; i++)
        {
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row ||
                row.ActualHeight <= 0) return false;
            double top = row.TranslatePoint(new Point(0,0),ItemsList).Y;
            double bottom = top+row.ActualHeight;
            if (p.Y < top+row.ActualHeight/2)
            {
                slot=i; lineY=top; return true;
            }
            lastBottom=bottom;
        }
        slot=ItemsList.Items.Count;
        lineY=lastBottom;
        return true;
    }

    private void UpdateInsertionMarker()
    {
        if (!TryGetInsertion(out int slot,out double y) ||
            !BarItemReorder.TryGetDestination(_def.Items.Count,_def.Items.IndexOf(_draggedItem!),slot,out _))
        {
            RemoveInsertionMarker();
            return;
        }
        if (_marker == null)
        {
            _markerLayer=AdornerLayer.GetAdornerLayer(ItemsList);
            if (_markerLayer == null) return;
            _marker=new InsertionMarker(ItemsList);
            _markerLayer.Add(_marker);
        }
        _marker.LineY=y;
        _marker.InvalidateVisual();
    }

    private void Items_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var item=_draggedItem;
        int from=item == null ? -1 : _def.Items.IndexOf(item);
        int to=-1;
        bool move=!e.Canceled && TryGetInsertion(out int slot,out _) &&
            BarItemReorder.TryGetDestination(_def.Items.Count,from,slot,out to);
        EndItemDrag(); // release visual state before changing the collection
        if (move)
        {
            _def.Items.Move(from,to);
            Apply();
        }
        e.Handled=true;
    }

    private void RemoveInsertionMarker()
    {
        if (_marker != null) _markerLayer?.Remove(_marker);
        _marker=null;
        _markerLayer=null;
    }

    private void EndItemDrag()
    {
        if (_dragScroll != null)
        {
            _dragScroll.Stop();
            _dragScroll.Tick -= DragScroll_Tick;
            _dragScroll=null;
        }
        RemoveInsertionMarker();
        _draggedItem=null;
        _dragMoved=false;
    }

    private sealed class InsertionMarker : Adorner
    {
        public double LineY { get; set; }
        public InsertionMarker(UIElement element) : base(element) { IsHitTestVisible=false; }
        protected override void OnRender(DrawingContext dc)
        {
            double y=Math.Clamp(LineY,0,AdornedElement.RenderSize.Height);
            var brush=TryFindResource("Accent") as Brush ?? Brushes.DodgerBlue;
            dc.DrawLine(new Pen(brush,2),new Point(1,y),new Point(Math.Max(1,AdornedElement.RenderSize.Width-1),y));
        }
    }
}
