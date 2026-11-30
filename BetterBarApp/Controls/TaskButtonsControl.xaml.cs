using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;
using ManagedShell.WindowsTasks;

namespace BetterBarApp.Controls;

/// <summary>
/// Renders one persistent button per taskbar window. Buttons are created/removed only as windows
/// come and go; focus / title / icon changes update the existing button in place (no teardown), so
/// clicks are never swallowed mid-rebuild and focus changes are reflected instantly — matching
/// RetroBar's responsiveness.
/// </summary>
public partial class TaskButtonsControl : UserControl
{
    private sealed class WindowButton
    {
        public required ApplicationWindow Window;
        public required Button    Button;
        public required Image     Icon;
        // Store the last non-null source. ManagedShell sometimes reports null
        // mid-window update; that is not a reason to blank a visible button.
        public ImageSource? LastSourceIcon;
        public ImageSource? HiResSource;
        public int RequestedIconPixels;
        public required TextBlock Label;
        public required Rectangle Accent;
        public required TextBlock Count;
        public IReadOnlyList<ApplicationWindow> Members = [];
        public ApplicationWindow.WindowState PressedState = ApplicationWindow.WindowState.Unknown;
        public double X, Y, W, H;   // current layout rect, so the accent can be re-placed cheaply
    }

    private static readonly ImageSource MissingAppIcon = CreateMissingAppIcon();

    private static ImageSource CreateMissingAppIcon()
    {
        // Distinct neutral fallback; never substitute BBL's logo for another app.
        var drawing = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(90, 102, 118)),
            new Pen(new SolidColorBrush(Color.FromRgb(185, 195, 207)), 1),
            new RectangleGeometry(new Rect(1, 1, 14, 14), 2, 2));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private readonly TaskButtonsItem _item;
    private readonly bool _verticalBar;
    private readonly Dictionary<ApplicationWindow, WindowButton> _buttons = [];
    private List<ApplicationWindow> _order = [];
    private List<ApplicationWindow> _visibleWindows = [];
    private Brush _accentBrush = Brushes.DodgerBlue;             // focused/selected accent bar
    private Brush _unselectedAccentBrush = Brushes.DodgerBlue;   // running (unfocused) accent bar

    private double HGap => Math.Max(0, _item.HorizontalSpacing);   // configurable gap between columns
    private double VGap => Math.Max(0, _item.VerticalSpacing);      // independent vertical gap
    private const double Pad = 2;

    // A tiny button may need to display an even smaller icon. Keep the requested
    // size as the upper bound and scale it down when the available button content
    // rectangle is smaller; never let the icon force a button above MaxButtonWidth.
    private double ConfiguredIconSize => Math.Clamp(_item.IconSize, 4, 64);
    private double VerticalButtonSize(double barWidth) =>
        Math.Max(1, Math.Min(Math.Min(52, Math.Max(10, _item.MaxButtonWidth)),
                             Math.Max(1, barWidth - 2 * Pad)));

    private void FitIcon(WindowButton button)
    {
        if (button.Icon.Visibility != Visibility.Visible) return;
        // TaskButton's ContentPresenter consumes Padding on all sides.
        double inset = button.Button.Padding.Left + button.Button.Padding.Right;
        double availableWidth = Math.Max(1, button.W - inset);
        double availableHeight = Math.Max(1, button.H -
            button.Button.Padding.Top - button.Button.Padding.Bottom);
        if (button.Count.Visibility==Visibility.Visible)
            availableWidth=Math.Max(1,availableWidth-button.Count.DesiredSize.Width);
        if (button.Icon.Margin.Right > 0)
            availableWidth = Math.Max(1, availableWidth - button.Icon.Margin.Right);
        double size = Math.Max(1, Math.Min(ConfiguredIconSize,
            Math.Min(availableWidth, availableHeight)));
        button.Icon.Width = size;
        button.Icon.Height = size;
    }

    private double _lastWidth  = -1;
    private double _lastHeight = -1;
    private bool   _syncQueued;
    private bool   _layoutQueued;

    // ManagedShell can miss a monitor-change notification on some Win11 builds,
    // especially during the transition into the minimized state. Reconcile
    // membership at a low frequency, but no-op when the window set is unchanged.
    private readonly DispatcherTimer _monitorRecheck = new()
        { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly Dictionary<ApplicationWindow, IntPtr> _lastKnownMonitors = [];

    // Windows we've hooked for monitor moves — ALL windows, not just displayed ones, so we notice a
    // window arriving on this bar's monitor (its button isn't here yet to be hooked otherwise).
    private readonly HashSet<ApplicationWindow> _monitorHooked = [];

    public TaskButtonsControl(TaskButtonsItem item, bool verticalBar = false)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Loaded   += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        TaskbarService.EnsureInitialized();
        if (TaskbarService.Windows is INotifyCollectionChanged incc)
            incc.CollectionChanged += OnWindowsChanged;
        SizeChanged += OnSizeChanged;
        ThemeService.PaletteChanged += OnPaletteChanged;
        IconTintService.SettingsChanged += OnIconTintChanged;
        SyncMonitorHooks();
        Sync();
        _monitorRecheck.Tick += OnMonitorRecheck;
        _monitorRecheck.Start();
    }

    private void OnIconTintChanged()
    {
        foreach (var windowButton in _buttons.Values)
            IconTintService.Refresh(windowButton.Icon);
    }

    private void OnPaletteChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnPaletteChanged);
            return;
        }
        _accentBrush = AccentBrush();
        _unselectedAccentBrush = UnselectedAccentBrush();
        foreach (var button in _buttons.Values)
            ApplyAccent(button);
    }

    private void OnMonitorRecheck(object? sender, EventArgs e)
    {
        SyncMonitorHooks();
        QueueSync();
        // Some shell apps update an icon without a reliable Icon notification,
        // or briefly return null during HWND transitions. Reconcile cheaply
        // using the existing 750ms watchdog, without rebuilding the buttons.
        foreach (var (window, button) in _buttons)
            if (button.LastSourceIcon == null)
                UpdateButtonIconIfAvailable(button, window.Icon);
    }

    private static void UpdateButtonIconIfAvailable(WindowButton button, ImageSource? next)
    {
        if (next == null || ReferenceEquals(button.LastSourceIcon, next))
            return;
        button.LastSourceIcon = next;
        // A transient 16/32px ManagedShell refresh must not replace a
        // sharper 64–128px Shell icon that was already loaded for this HWND.
        if (button.HiResSource != null &&
            TaskIconService.NeedsUpgrade(next, button.RequestedIconPixels))
            return;
        IconTintService.SetOriginal(button.Icon, next);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        RunningShortcutWindows.Remove(this);
        _monitorRecheck.Stop();
        _monitorRecheck.Tick -= OnMonitorRecheck;
        TaskPreview.DismissFor(this);
        _lastKnownMonitors.Clear();
        if (TaskbarService.Windows is INotifyCollectionChanged incc)
            incc.CollectionChanged -= OnWindowsChanged;
        SizeChanged -= OnSizeChanged;
        ThemeService.PaletteChanged -= OnPaletteChanged;
        IconTintService.SettingsChanged -= OnIconTintChanged;
        foreach (var w in _monitorHooked) w.PropertyChanged -= OnWindowMonitorChanged;
        _monitorHooked.Clear();
        foreach (var w in _buttons.Keys) w.PropertyChanged -= OnWindowPropertyChanged;
        _buttons.Clear();
        _order = [];
        _visibleWindows = [];
        ButtonCanvas.Children.Clear();
    }

    private void OnWindowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncMonitorHooks();
        QueueSync();
    }

    // Watch every window for monitor / taskbar-visibility changes (add new, drop gone). We hook ALL
    // windows, not just displayed ones, so a window arriving on this bar's monitor is noticed.
    private void SyncMonitorHooks()
    {
        var current = TaskbarService.Windows?.Cast<ApplicationWindow>().ToHashSet() ?? [];
        foreach (var w in _monitorHooked.Where(w => !current.Contains(w)).ToList())
        {
            w.PropertyChanged -= OnWindowMonitorChanged;
            _monitorHooked.Remove(w);
            _lastKnownMonitors.Remove(w);
        }
        foreach (var w in current)
            if (_monitorHooked.Add(w)) w.PropertyChanged += OnWindowMonitorChanged;
    }

    // A window changed monitor (or taskbar visibility) → re-evaluate which windows belong on this bar.
    private void OnWindowMonitorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ApplicationWindow.HMonitor) or nameof(ApplicationWindow.ShowInTaskbar) or nameof(ApplicationWindow.Category))
            QueueSync();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if ((e.HeightChanged && Math.Abs(ActualHeight - _lastHeight) >= 1.0) ||
            (e.WidthChanged  && Math.Abs(ActualWidth  - _lastWidth)  >= 1.0))
            Layout();
    }

    // ── Window source / ordering ─────────────────────────────────────────────────

    // Visible windows in display order: same-app instances clustered together (stable, first-seen),
    // then priority-list matches pulled to the front (earlier entry = higher priority).
    private List<ApplicationWindow> ComputeOrderedWindows()
    {
        if (TaskbarService.Windows == null) return [];

        IntPtr panelMonitor = _item.ShowAllMonitors ? IntPtr.Zero : GetHostMonitor();

        var visible = TaskbarService.Windows
            .Cast<ApplicationWindow>()
            .Where(w => w.ShowInTaskbar)
            .Where(w => _item.ShowAllMonitors || MonitorForWindow(w) == panelMonitor ||
                panelMonitor == IntPtr.Zero)
            .ToList();

        var clusters = new List<List<ApplicationWindow>>();
        var byKey = new Dictionary<string, List<ApplicationWindow>>();
        foreach (var w in visible)
        {
            string key = w.Category ?? w.Title ?? string.Empty;
            if (!byKey.TryGetValue(key, out var cluster))
            {
                cluster = []; byKey[key] = cluster; clusters.Add(cluster);
            }
            cluster.Add(w);
        }

        var priority = ParsePriorityList();
        if (priority.Count > 0)
            clusters = [.. clusters.OrderBy(c => PriorityIndex(c, priority))];   // OrderBy is stable

        return [.. clusters.SelectMany(c => c)];
    }

    private IntPtr MonitorForWindow(ApplicationWindow window)
    {
        // Minimized windows can have transient/off-screen coordinates. Retain the
        // last monitor seen while they were visible so they remain recoverable
        // from their taskbar rather than disappearing from both taskbars.
        if (window.IsMinimized && _lastKnownMonitors.TryGetValue(window, out var previous))
            return previous;
        IntPtr monitor = window.HMonitor;
        if (monitor != IntPtr.Zero)
            _lastKnownMonitors[window] = monitor;
        return monitor;
    }

    private List<string> ParsePriorityList() =>
        [.. _item.PriorityOrder.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static int PriorityIndex(List<ApplicationWindow> cluster, List<string> priority)
    {
        for (int i = 0; i < priority.Count; i++)
        {
            string term = priority[i];
            if (cluster.Any(w =>
                    (w.Title?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (w.Category?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)))
                return i;
        }
        return int.MaxValue;
    }

    // Coalesce structural bursts (windows opening/closing, reorders) into one Sync per frame.
    private void QueueSync()
    {
        if (_syncQueued) return;
        _syncQueued = true;
        Dispatcher.BeginInvoke(() => { _syncQueued = false; Sync(); });
    }

    // Re-run Layout after the current measure/arrange pass completes, so it uses the settled width.
    // Loaded priority is below Render (the layout pass), so the panel has finished re-arranging us.
    private void QueueLayout()
    {
        if (_layoutQueued) return;
        _layoutQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _layoutQueued = false; Layout(); });
    }

    // ── Structural sync: add/remove/reorder buttons without recreating survivors ──
    private void Sync()
    {
        if (!IsLoaded) return;
        var desired = ComputeOrderedWindows();

        var groups = TaskGrouping.Partition(desired, w => w.Category, _item.GroupByApplication);
        var representatives = groups.Select(g => g[0]).ToList();
        // Keep every member tracked (including hidden buttons) for launcher visibility and state.
        bool membershipChanged = !_visibleWindows.SequenceEqual(desired);
        bool groupingChanged = !_order.SequenceEqual(representatives) ||
            groups.Any(g => !_buttons.TryGetValue(g[0], out var b) || !b.Members.SequenceEqual(g));
        if (!membershipChanged && !groupingChanged) return;
        TaskPreview.DismissFor(this);

        bool changed = false;
        foreach (var w in _buttons.Keys.Where(w => !desired.Contains(w)).ToList())
        {
            RemoveButton(w);
            changed = true;
        }
        foreach (var w in desired)
            if (!_buttons.ContainsKey(w)) { AddButton(w); changed = true; }

        _visibleWindows = desired;
        _order = representatives;
        foreach (var group in groups)
        {
            var b = _buttons[group[0]];
            b.Members = group;
            b.Count.Text = group.Count.ToString();
            b.Count.Visibility = group.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            RefreshGroup(b);
        }
        if (membershipChanged) RunningShortcutWindows.Publish(this, _visibleWindows);
        // Button count → natural width changed. Invalidate the PANEL (not just ourselves): re-measuring
        // ourselves hits BarItemsPanel's cached finite constraint and reports the stale width, so the
        // bar never reflows until a settings change recreates us. See BarItemsPanel.InvalidateForChild.
        if (changed || groupingChanged)
        {
            // The desired main-axis length depends on the displayed group count,
            // not the Canvas children (Canvas reports zero natural size).
            // Invalidate both levels so an unchanged finite constraint cannot
            // leave either the item's or its parent's measurement cached.
            InvalidateMeasure();
            BarItemsPanel.InvalidateForChild(this);
        }
        Layout();
        // ...and re-lay out once more AFTER the panel re-measures/arranges (the Render-priority layout
        // pass), so positioning uses the settled width rather than the stale one we may have now.
        QueueLayout();
    }

    private TaskButtonDisplayMode EffectiveDisplayMode =>
        _item.DisplayMode == TaskButtonDisplayMode.Auto
            ? (_verticalBar ? TaskButtonDisplayMode.IconsOnly : TaskButtonDisplayMode.IconAndText)
            : _item.DisplayMode;

    private void AddButton(ApplicationWindow w)
    {
        var mode = EffectiveDisplayMode;
        bool iconVisible = mode != TaskButtonDisplayMode.TextOnly;
        bool labelVisible = mode != TaskButtonDisplayMode.IconsOnly;
        var icon = new Image
        {
            Width = ConfiguredIconSize, Height = ConfiguredIconSize,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, iconVisible && labelVisible ? 6 : 0, 0),
            Visibility = iconVisible ? Visibility.Visible : Visibility.Collapsed,
        };

        // ManagedShell supplies an immediate task-switcher bitmap, but it may
        // be just 16/32px. LauncherControl obtains 64px+ icons from Shell.
        // Use HighQuality interpolation for both, and asynchronously replace
        // the low-resolution one with the exe's real shell icon when possible.
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var initialIcon = w.Icon;
        IconTintService.SetOriginal(icon, initialIcon ?? MissingAppIcon);

        var label = new TextBlock
        {
            Text = w.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = labelVisible ? Visibility.Visible : Visibility.Collapsed,
        };
        // Explicit (the global implicit TextBlock style forces a near-black Foreground); a resource
        // *reference* keeps it tracking live theme swaps.
        label.SetResourceReference(TextBlock.ForegroundProperty, "TaskBtnFg");

        var content = new DockPanel
        {
            LastChildFill = true,
            HorizontalAlignment = labelVisible ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var count = new TextBlock { FontSize = 10, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2,0,2,0),
            Visibility = Visibility.Collapsed };
        count.SetResourceReference(TextBlock.ForegroundProperty, "TaskBtnFg");
        DockPanel.SetDock(count, Dock.Right);
        DockPanel.SetDock(icon, Dock.Left);
        content.Children.Add(count);
        content.Children.Add(icon);
        content.Children.Add(label);

        var btn = new Button
        {
            Style   = (Style)FindResource("TaskButton"),
            Content = content,
            Padding = mode == TaskButtonDisplayMode.IconsOnly
                ? new Thickness(2)
                : new Thickness(_item.TextMargin),
            Visibility = Visibility.Collapsed,           // hidden until Layout gives it a slot + width
            HorizontalContentAlignment = labelVisible
                ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            ClipToBounds = true,
        };
        TaskButtonState.SetIsActive(btn, w.State == ApplicationWindow.WindowState.Active);

        var accent = new Rectangle { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        var wb = new WindowButton
        {
            Window = w, Button = btn, Icon = icon, Label = label, Accent = accent, Count = count, Members = new[] { w },
            LastSourceIcon = initialIcon,
            RequestedIconPixels = TaskIconService.PreferredPixels(
                ConfiguredIconSize, VisualTreeHelper.GetDpi(this).DpiScaleX),
        };

        if (_item.ShowWindowPreviews)
            TaskPreview.Attach(btn, () => wb.Members, _item.TooltipDelayMs);
        else
            HoverTip.Attach(btn, () => wb.Members.Count > 1 ? $"{w.Category} ({wb.Members.Count} windows)" : w.Title,
                _item.ShowTooltips, _item.TooltipDelayMs);

        // RetroBar's activation logic exactly: capture the window's state on mouse-DOWN (before the
        // asynchronous shell-hook foreground update, so it's still accurate), then on Click minimize
        // if it was active (and can be), else bring it to front (restoring a minimized window).
        btn.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
                wb.PressedState = w.State;
        };
        btn.Click += (_, _) =>
        {
            if (wb.Members.Count > 1)
            {
                TaskPreview.ShowNow(btn, wb.Members);
                return;
            }
            if (wb.PressedState == ApplicationWindow.WindowState.Active && w.CanMinimize)
                w.Minimize();
            else
                w.BringToFront();
        };
        // WindowStyle=None windows don't get WM_CONTEXTMENU, so handle right-click explicitly.
        btn.PreviewMouseRightButtonUp += (_, e) => { ShowButtonMenu(wb, btn); e.Handled = true; };

        w.PropertyChanged += OnWindowPropertyChanged;

        ButtonCanvas.Children.Add(btn);
        ButtonCanvas.Children.Add(accent);
        _buttons[w] = wb;
        QueueHighResolutionIcon(wb);
    }

    private void QueueHighResolutionIcon(WindowButton button)
    {
        // Never block UI/appbar initialization for Shell COM; the shared
        // launcher STA icon worker handles retries and returns frozen bitmaps.
        // System/UWP/browser hosts retain their own per-window icons instead
        // of incorrectly displaying a generic process-host or browser logo.
        if (!TaskIconService.NeedsUpgrade(
                button.LastSourceIcon, button.RequestedIconPixels))
            return;
        string? path = TaskIconService.TryResolveExecutablePath(button.Window.Handle);
        if (path == null) return;

        var originalWindow = button.Window;
        int pixels = button.RequestedIconPixels;
        IconLoader.Queue(path, pixels, Dispatcher, highRes =>
        {
            // The window may have closed, moved monitors, or been replaced
            // before the asynchronous Shell request finished.
            if (!_buttons.TryGetValue(originalWindow, out var active) ||
                !ReferenceEquals(active, button) || !IsLoaded)
                return;

            if (!TaskIconService.NeedsUpgrade(active.LastSourceIcon, pixels))
                return;

            active.HiResSource = highRes;
            IconTintService.SetOriginal(active.Icon, highRes);
        });
    }

    private void RemoveButton(ApplicationWindow w)
    {
        if (!_buttons.TryGetValue(w, out var wb)) return;
        w.PropertyChanged -= OnWindowPropertyChanged;
        ButtonCanvas.Children.Remove(wb.Button);
        ButtonCanvas.Children.Remove(wb.Accent);
        _buttons.Remove(w);
    }

    // ── Layout (positions + sizes; no button creation) ────────────────────────────

    // Width we'd like at full size (all columns at MaxButtonWidth); the panel may grant us less.
    private double ComputeNaturalWidth()
    {
        int n = _order.Count;
        if (n == 0) return 0;
        int rows    = Math.Max(1, _item.Rows);
        int numCols = (int)Math.Ceiling((double)n / rows);
        double maxBtnW = Math.Max(10, _item.MaxButtonWidth);
        return numCols * maxBtnW + (numCols - 1) * HGap + 2 * Pad;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);
        if (_verticalBar)
        {
            double w = double.IsInfinity(constraint.Width) ? 48 : constraint.Width;
            double button = VerticalButtonSize(w);
            double desired = TaskButtonSizing.NaturalLength(_order.Count,button,VGap,Pad);
            return new Size(w, double.IsInfinity(constraint.Height) ? desired : constraint.Height);
        }
        double h = double.IsInfinity(constraint.Height) ? 0 : constraint.Height;
        double width = double.IsInfinity(constraint.Width) ? ComputeNaturalWidth() : constraint.Width;
        return new Size(width, h);
    }

    private void Layout()
    {
        // Need a real arranged size. Laying out at zero/unknown width would fall back to full
        // MaxButtonWidth and overflow buttons into each other; OnSizeChanged / QueueLayout re-runs
        // us once the panel has settled.
        _lastWidth  = ActualWidth;
        _lastHeight = ActualHeight;

        int n = _order.Count;
        if (n == 0 || ActualHeight <= 0 || ActualWidth <= 0)
        {
            foreach (var wb in _buttons.Values)
            {
                wb.Button.Visibility=Visibility.Collapsed;
                wb.Accent.Visibility=Visibility.Collapsed;
            }
            return;
        }

        if (_verticalBar)
        {
            _accentBrush = AccentBrush();
            _unselectedAccentBrush = UnselectedAccentBrush();
            var fit=TaskButtonSizing.Fit(n,VerticalButtonSize(ActualWidth),VGap,Pad,ActualHeight);
            double buttonSize=fit.Button;
            for (int i = 0; i < _order.Count; i++)
            {
                if (!_buttons.TryGetValue(_order[i], out var wb)) continue;
                wb.W = buttonSize;
                wb.H = buttonSize;
                // Centre a compact task in the bar's thickness rather than
                // stretching an invisible hit target across the whole bar.
                wb.X = Math.Max(0, (ActualWidth - buttonSize) / 2);
                wb.Y = fit.Padding + i * (buttonSize + fit.Gap);
                wb.Button.Width = wb.W;
                wb.Button.Height = wb.H;
                wb.Button.Visibility = buttonSize>=1 ? Visibility.Visible : Visibility.Collapsed;
                FitIcon(wb);
                Canvas.SetLeft(wb.Button, wb.X);
                Canvas.SetTop(wb.Button, wb.Y);
                ApplyAccent(wb);
            }
            var displayed = new HashSet<ApplicationWindow>(_order);
            foreach (var (win, wb) in _buttons)
                if (!displayed.Contains(win))
                {
                    wb.Button.Visibility = Visibility.Collapsed;
                    wb.Accent.Visibility = Visibility.Collapsed;
                }
            return;
        }

        int rows = Math.Max(1, _item.Rows);
        double availH    = ActualHeight - 2 * Pad;
        double rowHeight = Math.Max(8, Math.Floor((availH - (rows - 1) * VGap) / rows));
        int    numCols   = (int)Math.Ceiling((double)n / rows);
        double maxBtnW   = Math.Max(10, _item.MaxButtonWidth);
        double gaps      = (numCols - 1) * HGap;

        // MaxButtonWidth is a ceiling; if the granted width is smaller, shrink uniformly (no minimum).
        double availableW = ActualWidth;
        double naturalW   = numCols * maxBtnW + gaps + 2 * Pad;
        double btnW = (availableW <= 0 || naturalW <= availableW)
            ? maxBtnW
            : Math.Max(1, Math.Floor((availableW - 2 * Pad - gaps) / numCols));

        _accentBrush           = AccentBrush();
        _unselectedAccentBrush = UnselectedAccentBrush();

        // ── Reconcile the canvas so a stale/orphaned button can never render at full width over a
        //    neighbour (the cause of overlapping labels on first load). ──
        // 1. Drop any orphaned canvas children (their window is no longer tracked).
        var live = new HashSet<UIElement>();
        foreach (var b in _buttons.Values) { live.Add(b.Button); live.Add(b.Accent); }
        for (int j = ButtonCanvas.Children.Count - 1; j >= 0; j--)
            if (!live.Contains(ButtonCanvas.Children[j])) ButtonCanvas.Children.RemoveAt(j);
        // 2. Hide any tracked button that isn't in the current order (so it gets no slot and can't show
        //    un-sized). Anything in the order is shown + sized + positioned below.
        var shown = new HashSet<ApplicationWindow>(_order);
        foreach (var (win, b) in _buttons)
            if (!shown.Contains(win)) { b.Button.Visibility = Visibility.Collapsed; b.Accent.Visibility = Visibility.Collapsed; }

        for (int i = 0; i < n; i++)
        {
            if (!_buttons.TryGetValue(_order[i], out var wb)) continue;   // never throw on a transient desync
            int row = i / numCols, col = i % numCols;
            wb.X = Pad + col * (btnW + HGap);
            wb.Y = Pad + row * (rowHeight + VGap);
            wb.W = btnW;
            wb.H = rowHeight;

            wb.Button.Visibility = Visibility.Visible;
            wb.Button.Width  = btnW;
            wb.Button.Height = rowHeight;
            FitIcon(wb);
            Canvas.SetLeft(wb.Button, wb.X);
            Canvas.SetTop(wb.Button, wb.Y);

            ApplyAccent(wb);
        }
    }

    // Windows 11-style accent pill along the button's bottom: width a configurable % of the button,
    // wider when focused, narrower when just running. Re-placed cheaply from the stored rect.
    private void ApplyAccent(WindowButton wb)
    {
        double accentH = _item.AccentThickness;   // 0 = no bar
        if (wb.Button.Visibility != Visibility.Visible)
        {
            wb.Accent.Visibility = Visibility.Collapsed;
            return;
        }
        bool active = wb.Members.Any(w => w.State == ApplicationWindow.WindowState.Active);
        double frac = (active ? _item.SelectedPillPercent : _item.UnselectedPillPercent);
        frac = Math.Clamp(frac, 0, 100) / 100.0;

        accentH=Math.Min(accentH,wb.H);
        if (accentH < 1 || frac <= 0 || wb.W <= 0)
        {
            wb.Accent.Visibility = Visibility.Collapsed;
            return;
        }

        double barW = Math.Max(1, wb.W * frac);
        wb.Accent.Visibility = Visibility.Visible;
        wb.Accent.Width   = barW;
        wb.Accent.Height  = accentH;
        wb.Accent.RadiusX = accentH / 2;
        wb.Accent.RadiusY = accentH / 2;
        wb.Accent.Fill    = active ? _accentBrush : _unselectedAccentBrush;
        Canvas.SetLeft(wb.Accent, wb.X + (wb.W - barW) / 2);
        Canvas.SetTop(wb.Accent, wb.Y + wb.H - accentH);
    }

    private Brush AccentBrush()
    {
        if (!string.IsNullOrWhiteSpace(_item.AccentColor))
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(_item.AccentColor)!); }
            catch { /* fall through to theme accent */ }
        }
        return TryFindResource("Accent") as Brush ?? Brushes.DodgerBlue;
    }

    // Accent-bar colour for running (unfocused) buttons; "" falls back to the theme's default grey
    // (TaskBtnUnselectedAccent — a grey that suits the active theme's panel).
    private Brush UnselectedAccentBrush()
    {
        if (!string.IsNullOrWhiteSpace(_item.UnselectedAccentColor))
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(_item.UnselectedAccentColor)!); }
            catch { /* fall through to the theme grey */ }
        }
        return TryFindResource("TaskBtnUnselectedAccent") as Brush
               ?? new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x6E));
    }

    // ── Live per-window updates (no rebuild) ───────────────────────────────────────
    private void OnWindowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // ManagedShell raises some of these (e.g. Icon) on a background thread — marshal to the UI
        // thread before touching any WPF object. Same-thread events stay synchronous (instant).
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnWindowPropertyChanged(sender, e));
            return;
        }

        if (sender is not ApplicationWindow w || !_buttons.TryGetValue(w, out var wb)) return;

        switch (e.PropertyName)
        {
            case nameof(ApplicationWindow.State):
                var representative = _order.Select(key => _buttons[key]).FirstOrDefault(b => b.Members.Contains(w));
                if (representative != null)
                {
                    RefreshGroup(representative);
                    ApplyAccent(representative);
                }
                break;
            case nameof(ApplicationWindow.Icon):
                // Keep the last good image if the shell transiently supplies null.
                // Never swap a visible task button's source for an empty bitmap.
                UpdateButtonIconIfAvailable(wb, w.Icon);
                break;
            case nameof(ApplicationWindow.Title):
                if (wb.Members.Count <= 1) wb.Label.Text = w.Title;
                if (!string.IsNullOrWhiteSpace(_item.PriorityOrder)) QueueSync();   // title may change order
                break;
            case nameof(ApplicationWindow.ShowInTaskbar):
                QueueSync();
                break;
        }
    }

    // ── Right-click menu — styled like the Windows window menu (RetroBar-style), with BetterBar's
    //    own items at the TOP above a divider, then the standard Marlett window-action commands. ──
    private static void RefreshGroup(WindowButton b)
    {
        var active = b.Members.Any(w => w.State == ApplicationWindow.WindowState.Active);
        TaskButtonState.SetIsActive(b.Button, active);
        b.Label.Text = b.Members.Count > 1 ? b.Window.Category ?? b.Window.Title : b.Window.Title;
    }

    private void ShowButtonMenu(WindowButton wb, Button btn)
    {
        var menu = BarItemMenu.Create(this, btn);

        if (Window.GetWindow(this) is PanelWindow pw)
        {
            menu.Items.Add(BarItemMenu.MakeConfigureItem(this, pw.Definition, _item));
            menu.Items.Add(BarItemMenu.MakePositionItem(this, pw.Definition, _item));
        }
        BarItemMenu.AddBetterBarCommands(this, menu);   // BetterBar's items at the TOP
        menu.Items.Add(MakeSeparator());
        if (wb.Members.Count == 1) AddSystemCommands(menu, wb.Window);
        else
        {
            foreach (var window in wb.Members)
            {
                var member = MakeItem(window.Title ?? "Window", null, true);
                member.Click += (_, _) => window.BringToFront();
                menu.Items.Add(member);
            }
        }

        NativeJumpListMenu.AttachWindow(this, menu, wb.Window.Handle);
        menu.IsOpen = true;
    }

    // Replicates the window's system menu, driving each command via WM_SYSCOMMAND. Marlett glyphs
    // match the classic window controls: Restore '2', Minimize '0', Maximize '1', Close 'r'.
    private void AddSystemCommands(ContextMenu menu, ApplicationWindow w)
    {
        var h     = w.Handle;
        bool min  = IsIconic(h);
        bool max  = IsZoomed(h);
        int  style = GetWindowLong(h, GWL_STYLE);
        bool canMax  = (style & WS_MAXIMIZEBOX) != 0;
        bool canMin  = (style & WS_MINIMIZEBOX) != 0;
        bool canSize = (style & WS_THICKFRAME)  != 0;

        menu.Items.Add(SysItem("Restore",  SC_RESTORE,  h, min || max,             "2"));
        menu.Items.Add(SysItem("Move",     SC_MOVE,     h, !min && !max,           null));
        menu.Items.Add(SysItem("Size",     SC_SIZE,     h, canSize && !min && !max, null));
        menu.Items.Add(SysItem("Minimize", SC_MINIMIZE, h, canMin && !min,         "0"));
        menu.Items.Add(SysItem("Maximize", SC_MAXIMIZE, h, canMax && !max,         "1"));
        menu.Items.Add(MakeSeparator());
        menu.Items.Add(SysItem("Close",    SC_CLOSE,    h, true,                   "r"));
    }

    private MenuItem SysItem(string header, int sysCommand, IntPtr hwnd, bool enabled, string? marlett)
    {
        var mi = MakeItem(header, marlett, enabled);
        mi.Click += (_, _) => PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)sysCommand, IntPtr.Zero);
        return mi;
    }

    private MenuItem MakeItem(string header, string? marlettGlyph, bool enabled)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled };
        if (TryFindResource("SystemMenuItem") is Style s) mi.Style = s;
        if (marlettGlyph != null)
        {
            var glyph = new TextBlock
            {
                Text = marlettGlyph,
                FontFamily = new FontFamily("Marlett"),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            // Icon presenter doesn't inherit the menu foreground reliably — set it explicitly so the
            // glyph is light on the dark menu surface (tracks the theme).
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "TaskBtnFg");
            mi.Icon = glyph;
        }
        return mi;
    }

    private Separator MakeSeparator()
    {
        var sep = new Separator();
        if (TryFindResource("SystemMenuSeparator") is Style s) sep.Style = s;
        return sep;
    }


    // ── Win32 ──────────────────────────────────────────────────────────────────────
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int  GetWindowLong(IntPtr hwnd, int nIndex);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint MONITOR_DEFAULTTONEAREST = 0x2;
    private const int  GWL_STYLE      = -16;
    private const int  WS_MAXIMIZEBOX = 0x10000;
    private const int  WS_MINIMIZEBOX = 0x20000;
    private const int  WS_THICKFRAME  = 0x40000;
    private const uint WM_SYSCOMMAND  = 0x0112;
    private const int  SC_SIZE     = 0xF000;
    private const int  SC_MOVE     = 0xF010;
    private const int  SC_MINIMIZE = 0xF020;
    private const int  SC_MAXIMIZE = 0xF030;
    private const int  SC_CLOSE    = 0xF060;
    private const int  SC_RESTORE  = 0xF120;

    private IntPtr GetHostMonitor()
    {
        var host = Window.GetWindow(this);
        // AppBar windows can have transitional coordinates during docking,
        // auto-hide and display changes. Use the placement's configured screen
        // rather than guessing from its HWND whenever we have a stable screen.
        if (host is PanelWindow bar &&
            ScreenService.ForNumber(bar.Panel.MonitorNumber) is { } screen)
        {
            var b = screen.Bounds;
            return MonitorFromPoint(
                new POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 },
                MONITOR_DEFAULTTONEAREST);
        }
        if (host == null) return IntPtr.Zero;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(host).Handle;
        return hwnd == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    }
}
