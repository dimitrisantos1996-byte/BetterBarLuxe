using System.Windows;
using System.Windows.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using BetterBarApp.Windows;

namespace BetterBarApp.Controls;

public partial class StartButtonControl : UserControl
{
    private StartMenuWindow? _openMenu;

    private readonly StartButtonItem _item;
    private double _lastBuiltLength = -1;
    private readonly bool _verticalBar;

    public StartButtonControl(StartButtonItem item, bool verticalBar = false, double initialSpan = 0)
    {
        _item = item;
        _verticalBar = verticalBar;
        InitializeComponent();
        StartBtn.Content = StartButtonIcons.Create(_item);
        ApplySize(initialSpan);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SizeChanged += OnSizeChanged;
        if (StartBtn.Content is Image image)
        {
            IconTintService.Refresh(image);
            IconTintService.SettingsChanged += RefreshIconTint;
        }
        Rebuild();
        Start11MenuIntegration.Register(this);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Start11MenuIntegration.Unregister(this);
        SizeChanged -= OnSizeChanged;
        IconTintService.SettingsChanged -= RefreshIconTint;
    }

    internal bool IsNativeStart => _item.MenuMode != StartMenuMode.BetterBarMenu;

    private void RefreshIconTint()
    {
        if (StartBtn.Content is Image image) IconTintService.Refresh(image);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_verticalBar ? !e.WidthChanged : !e.HeightChanged) return;
        double length = _verticalBar ? ActualWidth : ActualHeight;
        if (Math.Abs(length - _lastBuiltLength) < 1.0) return;
        Rebuild();
    }

    private void Rebuild()
    {
        double span = _verticalBar ? ActualWidth : ActualHeight;
        ApplySize(span);
    }

    internal static (double Size, double Margin) ResolveIconSize(double span, int requestedWidth, int requestedMargin)
    {
        if (!double.IsFinite(span) || span <= 0) return (0, 0);
        double margin = Math.Clamp(requestedMargin, 0, Math.Max(0, (span - 12) / 2.0));
        double available = span - 2 * margin;
        return (requestedWidth > 0 ? Math.Min(requestedWidth, available) : available, margin);
    }

    internal static double ResolveHorizontalOffset(bool vertical, double span, double buttonSize, int requestedOffset)
    {
        if (!vertical || !double.IsFinite(span) || !double.IsFinite(buttonSize)) return 0;
        double limit = Math.Max(0, (span - buttonSize) / 2.0);
        return Math.Clamp((double)requestedOffset, -limit, limit);
    }

    private void ApplySize(double span)
    {
        if (!double.IsFinite(span) || span <= 0) return;
        _lastBuiltLength = span;
        var (buttonSize, margin) = ResolveIconSize(span, _item.ButtonIconWidth, _item.Margin);

        // Size the actual image or vector as well as its button. Centered
        // ContentPresenters otherwise keep the bitmap's intrinsic desired size.
        if (StartBtn.Content is FrameworkElement icon)
        {
            icon.Width = buttonSize;
            icon.Height = buttonSize;
        }

        // Same unrotated square on horizontal and vertical bars.
        if (_verticalBar) Height = 2 * margin + buttonSize;
        else Width = 2 * margin + buttonSize;

        StartBtn.Width = buttonSize;
        StartBtn.Height = buttonSize;
        StartBtn.Margin = new Thickness(margin);
        // Keep the click target and the hover surface aligned with the icon.
        // Translation affects rendering and hit-testing, not the stacking axis.
        StartBtn.HorizontalAlignment = HorizontalAlignment.Center;
        StartBtn.VerticalAlignment = VerticalAlignment.Center;
        StartBtn.RenderTransform = new System.Windows.Media.TranslateTransform(
            ResolveHorizontalOffset(_verticalBar, span, buttonSize, _item.VerticalHorizontalOffset), 0);
        BarItemsPanel.InvalidateForChild(this);
    }

    private void StartBtn_Click(object sender, RoutedEventArgs e) => OpenOrToggleMenu();

    /// <summary>Opens or closes the menu, as if the button were clicked (used by the Windows-key hook).</summary>
    public void ToggleMenu() => OpenOrToggleMenu();

    private void OpenOrToggleMenu()
    {
        if (_item.MenuMode != StartMenuMode.BetterBarMenu)
        {
            Start11MenuIntegration.NoteClick(this);
            NativeStartMenu.Open(_item.MenuMode);
            return;
        }

        // Click again while already open → close, like the real Start button toggle.
        if (_openMenu != null && _openMenu.IsLoaded)
        {
            _openMenu.Close();
            _openMenu = null;
            return;
        }

        var host = Window.GetWindow(this);
        if (host == null) return;

        var menu = new StartMenuWindow(_item, host);
        _openMenu = menu;
        menu.Closed += (_, _) => { if (_openMenu == menu) _openMenu = null; };

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (dpi <= 0) dpi = 1.0;

        if (_verticalBar && host is PanelWindow sideBar)
        {
            var bar = host.PointToScreen(new Point(0, 0));
            double barLeft = bar.X / dpi;
            double barRight = barLeft + host.ActualWidth;
            var monitor = System.Windows.Forms.Screen.FromPoint(
                new System.Drawing.Point((int)bar.X, (int)bar.Y));
            double workLeftSide = monitor.WorkingArea.Left / dpi;
            double workRightSide = monitor.WorkingArea.Right / dpi;
            double workTopSide = monitor.WorkingArea.Top / dpi;
            double workBottomSide = monitor.WorkingArea.Bottom / dpi;
            double itemTop = PointToScreen(new Point(0, 0)).Y / dpi;
            menu.Height = Math.Min(menu.Height, Math.Max(240, workBottomSide - workTopSide));
            menu.Left = sideBar.Panel.Position == PanelPosition.Left
                ? Math.Min(barRight, workRightSide - menu.Width)
                : Math.Max(workLeftSide, barLeft - menu.Width);
            menu.Top = Math.Max(workTopSide, Math.Min(itemTop, workBottomSide - menu.Height));
            menu.Show();
            menu.Activate();
            return;
        }

        // Horizontal anchor: the LEFT of the whole start-button item (this control, margin included),
        // not the inset icon — so a start button that's first in the bar puts the menu against the
        // monitor's left edge.
        double itemLeftPhys = PointToScreen(new Point(0, 0)).X;

        // Vertical anchor: the BAR's own edges (the host AppBar window), not the icon — so the menu
        // sits flush against the panel. Bottom bar → the menu's bottom meets the bar's top edge;
        // top bar → the menu's top meets the bar's bottom edge.
        var barTopLeft       = host.PointToScreen(new Point(0, 0));   // physical px
        double barTopPhys    = barTopLeft.Y;
        double barBottomPhys = barTopLeft.Y + host.ActualHeight * dpi;

        var screen = System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point((int)barTopLeft.X, (int)barTopPhys));
        bool openDown = barTopPhys < screen.Bounds.Top + screen.Bounds.Height / 2;   // top bar → open down

        // Edges and the monitor's usable bounds, in logical (WPF) units.
        double barTop     = barTopPhys    / dpi;
        double barBottom  = barBottomPhys / dpi;
        double workTop    = screen.WorkingArea.Top    / dpi;
        double workBottom = screen.WorkingArea.Bottom / dpi;

        // The panel is a fixed size; clamp it to the space available in the open direction (its own
        // regions scroll internally) so it never runs off the screen edge.
        double available = Math.Max(0, openDown ? workBottom - barBottom : barTop - workTop);
        menu.Height = Math.Max(240, Math.Min(_item.MenuHeight, available));

        // Keep the whole width on this monitor too: a start button near the right edge would
        // otherwise push the panel off-screen.
        double workLeft  = screen.WorkingArea.Left  / dpi;
        double workRight = screen.WorkingArea.Right / dpi;
        double left      = itemLeftPhys / dpi;
        menu.Left = Math.Max(workLeft, Math.Min(left, workRight - menu.Width));
        menu.Top  = openDown ? barBottom : barTop - menu.Height;
        menu.Show();

        // Opening upward (bottom bar): the menu's BOTTOM sits on the bar's top edge.
        if (!openDown)
            menu.SetBottomAnchor(barTop);

        menu.Activate();
    }

    /// <summary>
    /// Opens the start menu for a drag-in-progress and pins it so it survives
    /// the source app keeping foreground focus. Called by PanelWindow when an
    /// external file drag has dwelled over this control long enough.
    /// </summary>
    public void OpenMenuForDrag()
    {
        // Drag-to-open/pin is only supported by BBL's built-in menu.
        if (_item.MenuMode != StartMenuMode.BetterBarMenu) return;
        if (_openMenu != null && _openMenu.IsLoaded) return;
        OpenOrToggleMenu();
        if (_openMenu != null)
            _openMenu.Pinned = true;
    }
}
