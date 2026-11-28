using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using BetterBarApp.Windows;
using ManagedShell.WindowsTasks;

namespace BetterBarApp.Controls;

/// <summary>Interactive, monitor-bounded grid of native DWM thumbnails.
/// Thumbnails are owned by this HWND and released on close.</summary>
internal sealed class GroupTaskPreviewWindow : Window
{
    private readonly List<(ApplicationWindow Window, Border Area)> _areas = [];
    private readonly List<IntPtr> _thumbnails = [];
    private bool _registered;

    public GroupTaskPreviewWindow(IReadOnlyList<ApplicationWindow> windows, FrameworkElement anchor, Action dismiss)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        Background = new SolidColorBrush(Color.FromRgb(28,30,36));
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000; Top = -10000;
        var point=anchor.PointToScreen(new Point(anchor.ActualWidth/2,anchor.ActualHeight/2));
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)point.X,(int)point.Y));
        var dpi = VisualTreeHelper.GetDpi(anchor);
        double availableWidth = Math.Max(180, screen.WorkingArea.Width / dpi.DpiScaleX - 30);
        double availableHeight = Math.Max(120, screen.WorkingArea.Height / dpi.DpiScaleY - 50);
        int columns = Math.Max(1, Math.Min(windows.Count, (int)(availableWidth / 230)));
        double cellWidth = Math.Min(300, availableWidth / columns);
        int rows = (windows.Count + columns - 1) / columns;
        // Fit every live thumbnail on the monitor; no scrolling DWM surfaces.
        double cellHeight = Math.Max(20, Math.Min(210, availableHeight / rows));
        Width = Math.Min(availableWidth, columns * cellWidth + 8);
        Height = Math.Min(availableHeight, rows * cellHeight + 8);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Rows = rows, Margin = new Thickness(4) };
        foreach (var window in windows)
        {
            var card = new DockPanel { Margin = new Thickness(4), Background = new SolidColorBrush(Color.FromRgb(39,42,49)) };
            var header = new DockPanel { Height = 26 };
            var close = new Button { Content = "×", Width = 25, Padding = new Thickness(0), ToolTip = "Close window" };
            close.Click += (_, _) =>
            {
                PostMessage(window.Handle, 0x0112, new IntPtr(0xF060), IntPtr.Zero);
                dismiss();
            };
            DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
            var icon = new Image { Source = window.Icon, Width = 18, Height = 18, Margin = new Thickness(3,0,5,0) };
            DockPanel.SetDock(icon, Dock.Left); header.Children.Add(icon);
            header.Children.Add(new TextBlock { Text = window.Title ?? "Window", Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(header, Dock.Top); card.Children.Add(header);
            var area = new Border { Background = Brushes.Black, Child = new TextBlock {
                Text = "Click to switch to window", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FontSize = 11 } };
            card.Children.Add(area);
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject node && (ReferenceEquals(node, close) || close.IsAncestorOf(node))) return;
                dismiss();
                window.BringToFront();
                e.Handled = true;
            };
            grid.Children.Add(card);
            _areas.Add((window,area));
        }
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            FlyoutPlacement.MoveToAnchorMonitor(this, anchor);
            var hwnd=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(NonActivatingWindowProc);
        };
        ContentRendered += (_, _) =>
        {
            if (_registered) return;
            _registered = true;
            FlyoutPlacement.Place(this, anchor, gap: 8);
            Register();
        };
        Closed += (_, _) => { foreach (var handle in _thumbnails) DwmUnregisterThumbnail(handle); _thumbnails.Clear(); };
    }

    private void Register()
    {
        var dest = new WindowInteropHelper(this).Handle;
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        foreach (var (window, area) in _areas)
        {
            if (area.ActualWidth < 1 || area.ActualHeight < 1 || window.Handle == IntPtr.Zero) continue;
            if (DwmRegisterThumbnail(dest, window.Handle, out var thumbnail) != 0) continue;
            _thumbnails.Add(thumbnail);
            var top = area.TranslatePoint(new Point(0,0),this);
            var tl = transform.Transform(top);
            var br = transform.Transform(new Point(top.X+area.ActualWidth,top.Y+area.ActualHeight));
            var target=new System.Drawing.Rectangle((int)Math.Round(tl.X),(int)Math.Round(tl.Y),
                Math.Max(0,(int)Math.Round(br.X)-(int)Math.Round(tl.X)),Math.Max(0,(int)Math.Round(br.Y)-(int)Math.Round(tl.Y)));
            if(DwmQueryThumbnailSourceSize(thumbnail,out var source)==0)
                target=TaskPreviewGeometry.Fit(target,source.Width,source.Height);
            if(target.Width<=0 || target.Height<=0)
            {
                DwmUnregisterThumbnail(thumbnail); _thumbnails.Remove(thumbnail); continue;
            }
            var props = new Properties { Flags = 1|4|8, Destination = new RectI {
                Left=target.Left,Top=target.Top,Right=target.Right,Bottom=target.Bottom },
                Opacity=255, Visible=true };
            // DWM occupies the fitted rectangle; don't render fallback text
            // through its letterboxed margins when a live thumbnail is available.
            if (DwmUpdateThumbnailProperties(thumbnail, ref props) != 0)
            {
                DwmUnregisterThumbnail(thumbnail);
                _thumbnails.Remove(thumbnail);
            }
            else if(area.Child is UIElement fallback) fallback.Visibility=Visibility.Hidden;
        }
    }

    private static IntPtr NonActivatingWindowProc(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(message==0x0021) // WM_MOUSEACTIVATE: allow click without taking focus.
        { handled=true; return new IntPtr(3); } // MA_NOACTIVATE
        return IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential)] private struct SIZEI { public int Width,Height; }
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail,out SIZEI size);
    [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Properties
    {
        public uint Flags;
        public RectI Destination,Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Properties props);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wparam,IntPtr lparam);
}
