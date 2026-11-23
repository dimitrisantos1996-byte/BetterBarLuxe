using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace BetterBarApp.Pages;

/// <summary>
/// Makes the navigation pages scroll predictably even when WPF-UI's NavigationView measures its
/// content with infinite height. Limits the inner viewer to the visible window viewport, without
/// stealing keyboard focus away from textboxes, combos or colour pickers.
/// </summary>
internal static class PageScrolling
{
    private static readonly Dictionary<string, double> Offsets = new();
    private const double BottomPadding = 24;

    public static void Attach(ScrollViewer viewer, string key)
    {
        viewer.Focusable = false;
        viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

        Window? host = null;
        SizeChangedEventHandler? onWindowResized = null;

        void Resize()
        {
            if (host == null || !viewer.IsLoaded) return;
            try
            {
                // NavigationView may give the page unlimited height. Viewer's own Grid * row
                // is then also unlimited, so without MaxHeight its scrollbar never engages.
                double top = viewer.TransformToAncestor(host)
                                   .Transform(new Point(0, 0)).Y;
                double viewport = Math.Max(100, host.ActualHeight - top - BottomPadding);
                if (double.IsFinite(viewport) && Math.Abs(viewer.MaxHeight - viewport) > 0.5)
                    viewer.MaxHeight = viewport;
            }
            catch (InvalidOperationException)
            {
                // The page was removed from NavigationView while a resize was pending.
            }
            catch (ArgumentException)
            {
                // An ancestor has changed during page navigation.
            }
        }

        viewer.Loaded += (_, _) =>
        {
            if (host != null && onWindowResized != null)
                host.SizeChanged -= onWindowResized;
            host = Window.GetWindow(viewer);
            if (host != null)
            {
                onWindowResized = (_, _) => Resize();
                host.SizeChanged += onWindowResized;
            }
            viewer.Dispatcher.BeginInvoke(new Action(() =>
            {
                Resize();
                if (Offsets.TryGetValue(key, out var offset))
                    viewer.ScrollToVerticalOffset(offset);
            }), DispatcherPriority.Loaded);
        };

        viewer.Unloaded += (_, _) =>
        {
            Offsets[key] = viewer.VerticalOffset;
            if (host != null && onWindowResized != null)
                host.SizeChanged -= onWindowResized;
            host = null;
            onWindowResized = null;
        };

        // Handle wheel input on the actual page viewer, rather than relying on a nested
        // NavigationView/Frame scroll presenter to move the clipped page.
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (viewer.ScrollableHeight <= 0 ||
                (Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.None)
                return;
            viewer.ScrollToVerticalOffset(
                Math.Clamp(viewer.VerticalOffset - e.Delta / 3.0, 0, viewer.ScrollableHeight));
            e.Handled = true;
        };
    }
}
