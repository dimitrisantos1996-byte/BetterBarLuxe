using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using BetterBarApp.Windows;
using ManagedShell.WindowsTasks;

namespace BetterBarApp.Controls;

/// <summary>
/// A single hover preview for task buttons. A native DWM thumbnail is requested
/// for the source HWND; when Windows cannot supply one (including some minimized
/// windows), the title and app icon remain visible and the task button can still
/// restore that window.
/// </summary>
internal static class TaskPreview
{
    private static readonly DispatcherTimer Timer = new();
    private static readonly DispatcherTimer CursorWatch = new()
        { Interval = TimeSpan.FromMilliseconds(120) };
    private static FrameworkElement? _anchor;
    private static Func<IReadOnlyList<ApplicationWindow>>? _source;
    private static GroupTaskPreviewWindow? _groupWindow;
    private static long _lastInside;
    private static PanelWindow? _groupPanel;
    internal static bool IsGroupOpenFor(PanelWindow panel) => ReferenceEquals(_groupPanel,panel) && _groupWindow!=null;
    private static TaskPreviewWindow? _window;

    static TaskPreview()
    {
        Timer.Tick += (_, _) => ShowPending();
        CursorWatch.Tick += (_, _) =>
        {
            if (_anchor == null) return;
            if (_groupWindow != null)
            {
                if (IsCursorOverAnchor(_anchor) || IsCursorOverAnchor(_groupWindow))
                    _lastInside = Environment.TickCount64;
                else if (Environment.TickCount64 - _lastInside > 450)
                    DismissFor(_anchor);
            }
            else if (_window != null && !IsCursorOverAnchor(_anchor))
                DismissFor(_anchor);
        };
    }

    private static bool IsCursorOverAnchor(FrameworkElement anchor)
    {
        if (!anchor.IsLoaded || !anchor.IsVisible) return false;
        try
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var top = anchor.PointToScreen(new Point(0, 0));
            var bottom = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
            return cursor.X >= Math.Min(top.X, bottom.X) - 3 &&
                   cursor.X <= Math.Max(top.X, bottom.X) + 3 &&
                   cursor.Y >= Math.Min(top.Y, bottom.Y) - 3 &&
                   cursor.Y <= Math.Max(top.Y, bottom.Y) + 3;
        }
        catch { return false; }
    }

    private static bool IsInside(FrameworkElement element, FrameworkElement ancestor)
    {
        DependencyObject? node = element;
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    public static void Attach(FrameworkElement button, ApplicationWindow window, int delayMs)
        => Attach(button, () => new[] { window }, delayMs);

    public static void Attach(FrameworkElement button, Func<IReadOnlyList<ApplicationWindow>> windows, int delayMs)
    {
        button.MouseEnter += (_, _) =>
        {
            // Displaying a topmost DWM preview can produce a synthetic leave/enter
            // on the underlying button. Do not tear down a matching live preview.
            if (ReferenceEquals(_anchor, button)) return;
            DismissFor(null);
            _anchor = button;
            _source = windows;
            Timer.Interval = TimeSpan.FromMilliseconds(Math.Max(150, delayMs));
            Timer.Start();
        };
        button.MouseLeave += (_, _) =>
        {
            if (!ReferenceEquals(_anchor, button)) return;
            // Immediate dismissal caused the first-monitor flash loop. The watchdog
            // below verifies the PHYSICAL pointer has left the button first.
            if (_groupWindow == null && !IsCursorOverAnchor(button)) DismissFor(button);
        };
        button.PreviewMouseDown += (_, _) =>
        {
            if (ReferenceEquals(_anchor, button)) DismissFor(button);
        };
        button.Unloaded += (_, _) =>
        {
            if (ReferenceEquals(_anchor, button)) DismissFor(button);
        };
    }

    private static void ShowPending()
    {
        Timer.Stop();
        if (_anchor is not { IsVisible: true } anchor || _source is not { } source)
        { DismissFor(null); return; }
        try
        {
            var windows = source();
            if (windows.Count == 0) { DismissFor(anchor); return; }
            if (windows.Count > 1)
            {
                _lastInside = Environment.TickCount64;
                _groupWindow = new GroupTaskPreviewWindow(windows, anchor, () => DismissFor(anchor));
                _groupPanel=Window.GetWindow(anchor) as PanelWindow;
                _groupWindow.Show();
                _groupPanel?.RefreshAutoHideState();
            }
            else
            {
                _window = new TaskPreviewWindow(windows[0], anchor);
                _window.Show();
            }
            CursorWatch.Start();
        }
        catch
        {
            DismissFor(anchor);
        }
    }

    public static void ShowNow(FrameworkElement button, IReadOnlyList<ApplicationWindow> windows)
    {
        DismissFor(null);
        _anchor = button;
        _source = () => windows;
        ShowPending();
    }

    public static void DismissFor(FrameworkElement? source)
    {
        // A *different monitor's* TaskButtonsControl being rebuilt or unloaded
        // must not dismiss the live preview on the current bar.
        if (source != null &&
            !ReferenceEquals(source, _anchor) &&
            (_anchor == null || !IsInside(_anchor, source)))
            return;

        Timer.Stop();
        CursorWatch.Stop();
        _anchor = null;
        _source = null;
        var current = _window;
        _window = null;
        current?.Close();
        var group = _groupWindow;
        var panel = _groupPanel;
        _groupWindow = null;
        _groupPanel = null;
        group?.Close();
        panel?.RefreshAutoHideState();
    }
}

internal sealed class TaskPreviewWindow : Window
{
    private readonly FrameworkElement _anchor;
    private readonly IntPtr _sourceWindow;
    private readonly Border _thumbnailArea;
    private IntPtr _thumbnail;
    private bool _placed;

    public TaskPreviewWindow(ApplicationWindow window, FrameworkElement anchor)
    {
        _anchor = anchor;
        _sourceWindow = window.Handle;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;  // native DWM thumbnail requires a real HWND surface
        Background = new SolidColorBrush(Color.FromRgb(28, 30, 36));
        Width = 340;
        Height = 250;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;

        var shell = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(76, 83, 95)),
            CornerRadius = new CornerRadius(8),
            Background = Background,
            Padding = new Thickness(9),
        };
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var titleRow = new DockPanel { Height = 31 };
        var image = new Image
        {
            Source = window.Icon, Width = 22, Height = 22,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(image, Dock.Left);
        titleRow.Children.Add(image);
        titleRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(window.Title) ? "Window preview" : window.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });
        stack.Children.Add(titleRow);

        _thumbnailArea = new Border
        {
            Height = 183, Background = Brushes.Black,
            BorderBrush = new SolidColorBrush(Color.FromRgb(58, 61, 70)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = new TextBlock
            {
                Text = window.IsMinimized
                    ? "Minimized window — click its task button to restore"
                    : "Preview unavailable — click the task button to switch",
                Foreground = Brushes.LightGray,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16),
                FontSize = 12,
            },
        };
        stack.Children.Add(_thumbnailArea);
        shell.Child = stack;
        Content = shell;

        SourceInitialized += (_, _) =>
        {
            FlyoutPlacement.MoveToAnchorMonitor(this, anchor);
            // Do not let the preview HWND steal mouse hit-testing from the button
            // beneath it. The native thumbnail still renders in this non-layered HWND.
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(PreviewWindowProc);
        };
        ContentRendered += (_, _) => PlaceAndRegister();
        Closed += (_, _) => ReleaseThumbnail();
    }

    private void PlaceAndRegister()
    {
        if (_placed) return;
        _placed = true;
        FlyoutPlacement.Place(this, _anchor, gap: 8);
        if (_sourceWindow == IntPtr.Zero) return;
        IntPtr dest = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (dest == IntPtr.Zero || DwmRegisterThumbnail(dest, _sourceWindow, out _thumbnail) != 0)
        {
            _thumbnail = IntPtr.Zero;
            return;
        }
        try
        {
            // DWM uses physical client-area pixels; the WPF layout uses DIPs.
            var topLeft = _thumbnailArea.TranslatePoint(new Point(0, 0), this);
            var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice
                ?? Matrix.Identity;
            double scaleX = transform.M11, scaleY = transform.M22;
            var rect = new RECT
            {
                Left = (int)Math.Round(topLeft.X * scaleX),
                Top = (int)Math.Round(topLeft.Y * scaleY),
                Right = (int)Math.Round((topLeft.X + _thumbnailArea.ActualWidth) * scaleX),
                Bottom = (int)Math.Round((topLeft.Y + _thumbnailArea.ActualHeight) * scaleY),
            };
            var properties = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 0x1u | 0x4u | 0x8u,
                rcDestination = rect,
                opacity = 255,
                fVisible = true,
            };
            if (DwmUpdateThumbnailProperties(_thumbnail, ref properties) != 0)
                ReleaseThumbnail();
        }
        catch { ReleaseThumbnail(); }
    }

    private static IntPtr PreviewWindowProc(
        IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        const int HTTRANSPARENT = -1;
        if (message == WM_NCHITTEST)
        {
            handled = true;
            return new IntPtr(HTTRANSPARENT);
        }
        return IntPtr.Zero;
    }

    private void ReleaseThumbnail()
    {
        if (_thumbnail == IntPtr.Zero) return;
        try { DwmUnregisterThumbnail(_thumbnail); } catch { }
        _thumbnail = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(
        IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(
        IntPtr thumbnail, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
}
