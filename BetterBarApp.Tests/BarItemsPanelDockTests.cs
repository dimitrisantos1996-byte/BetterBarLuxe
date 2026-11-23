using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterBarApp.Controls;
using BetterBarApp.Models;
using Xunit;

namespace BetterBarApp.Tests;

/// <summary>Exercise WPF layout itself on an STA thread. The Start button must
/// be anchored to the *viewport*, not to the running task count.</summary>
public class BarItemsPanelDockTests
{
    [Fact]
    public void Centered_Start_stays_at_the_screen_midpoint_as_tasks_change()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel();
            var before = new Border { Width = 65, Height = 40 };
            var start = new Border { Width = 40, Height = 40 };
            var tasks = new Border { Width = 115, Height = 40 };

            panel.Children.Add(before);
            panel.Children.Add(start);
            panel.Children.Add(tasks);
            BarItemsPanel.SetDock(start, StartButtonDock.Center);

            MeasureAndArrange(panel, 600, 48);
            Assert.InRange(VisualTreeHelper.GetOffset(start).X, 279.5, 280.5);

            panel.Children.Add(new Border { Width = 140, Height = 40 });
            MeasureAndArrange(panel, 600, 48);
            Assert.InRange(VisualTreeHelper.GetOffset(start).X, 279.5, 280.5);
        });
    }

    [Theory]
    [InlineData(StartButtonDock.Near, 0d)]
    [InlineData(StartButtonDock.Center, 280d)]
    [InlineData(StartButtonDock.Far, 560d)]
    public void Vertical_Start_lock_stays_fixed_when_task_count_changes(
        StartButtonDock dock, double expectedY)
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel { ItemOrientation = System.Windows.Controls.Orientation.Vertical };
            var start = new Border { Width = 48, Height = 40 };
            var tasks = new Border { Width = 48, Height = 90 };
            panel.Children.Add(start);
            panel.Children.Add(tasks);
            BarItemsPanel.SetDock(start, dock);

            MeasureAndArrange(panel, 48, 600);
            Assert.InRange(VisualTreeHelper.GetOffset(start).Y, expectedY - .5, expectedY + .5);

            panel.Children.Add(new Border { Width = 48, Height = 140 });
            MeasureAndArrange(panel, 48, 600);
            Assert.InRange(VisualTreeHelper.GetOffset(start).Y, expectedY - .5, expectedY + .5);
        });
    }

    [Fact]
    public void Unlocked_items_keep_their_natural_flow_order()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel();
            var first = new Border { Width = 40, Height = 40 };
            var second = new Border { Width = 80, Height = 40 };
            panel.Children.Add(first);
            panel.Children.Add(second);
            MeasureAndArrange(panel, 600, 48);

            Assert.InRange(VisualTreeHelper.GetOffset(first).X, -.5, .5);
            Assert.InRange(VisualTreeHelper.GetOffset(second).X, 39.5, 40.5);
        });
    }

    private static void MeasureAndArrange(BarItemsPanel panel, double width, double height)
    {
        panel.Measure(new System.Windows.Size(width, height));
        panel.Arrange(new Rect(0, 0, width, height));
    }

    private static void RunSta(Action test)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { exception = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA layout thread timed out");
        if (exception != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
    }
}
