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

    [Fact]
    public void Separator_stays_at_captured_position_when_a_preceding_task_grows()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel();
            var tasks = new Border { Width = 90, Height = 40 };
            var separator = new Border { Width = 13, Height = 40 };
            var after = new Border { Width = 45, Height = 40 };
            panel.Children.Add(tasks);
            panel.Children.Add(separator);
            panel.Children.Add(after);
            BarItemsPanel.SetLockedPosition(separator, 215);

            MeasureAndArrange(panel, 600, 48);
            Assert.Equal(215, VisualTreeHelper.GetOffset(separator).X, 2);

            tasks.Width = 180;
            MeasureAndArrange(panel, 600, 48);
            Assert.Equal(215, VisualTreeHelper.GetOffset(separator).X, 2);

            tasks.Width = 300;
            MeasureAndArrange(panel, 600, 48);
            Assert.Equal(215, VisualTreeHelper.GetOffset(separator).X, 2);
        });
    }

    [Fact]
    public void Locked_separator_works_in_vertical_taskbar()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel { ItemOrientation = System.Windows.Controls.Orientation.Vertical };
            var before = new Border { Height = 80, Width = 40 };
            var separator = new Border { Height = 15, Width = 40 };
            var after = new Border { Height = 45, Width = 40 };
            panel.Children.Add(before);
            panel.Children.Add(separator);
            panel.Children.Add(after);
            BarItemsPanel.SetLockedPosition(separator, 225);

            MeasureAndArrange(panel, 48, 650);
            Assert.Equal(225, VisualTreeHelper.GetOffset(separator).Y, 2);
            before.Height = 150;
            MeasureAndArrange(panel, 48, 650);
            Assert.Equal(225, VisualTreeHelper.GetOffset(separator).Y, 2);
        });
    }

    [Fact]
    public void Two_locked_separators_hold_independent_positions()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel();
            var before = new Border { Width = 40, Height = 40 };
            var one = new Border { Width = 10, Height = 40 };
            var between = new Border { Width = 80, Height = 40 };
            var two = new Border { Width = 10, Height = 40 };
            panel.Children.Add(before);
            panel.Children.Add(one);
            panel.Children.Add(between);
            panel.Children.Add(two);
            BarItemsPanel.SetLockedPosition(one, 180);
            BarItemsPanel.SetLockedPosition(two, 410);

            MeasureAndArrange(panel, 700, 48);
            Assert.Equal(180, VisualTreeHelper.GetOffset(one).X, 2);
            Assert.Equal(410, VisualTreeHelper.GetOffset(two).X, 2);
            between.Width = 180;
            MeasureAndArrange(panel, 700, 48);
            Assert.Equal(180, VisualTreeHelper.GetOffset(one).X, 2);
            Assert.Equal(410, VisualTreeHelper.GetOffset(two).X, 2);
        });
    }

    [Fact]
    public void Separator_lock_does_not_displace_center_docked_Start()
    {
        RunSta(() =>
        {
            var panel = new BarItemsPanel();
            var before = new Border { Width = 80, Height = 40 };
            var start = new Border { Width = 40, Height = 40 };
            var separator = new Border { Width = 10, Height = 40 };
            panel.Children.Add(before);
            panel.Children.Add(start);
            panel.Children.Add(separator);
            BarItemsPanel.SetDock(start, StartButtonDock.Center);
            BarItemsPanel.SetLockedPosition(separator, 440);

            MeasureAndArrange(panel, 600, 48);
            Assert.Equal(280, VisualTreeHelper.GetOffset(start).X, 2);
            Assert.Equal(440, VisualTreeHelper.GetOffset(separator).X, 2);
        });
    }

    [Fact]
    public void Universal_start_lock_resists_variable_preceding_items()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var variable=new Border { Width=100,Height=40 };
            var locked=new Border { Width=40,Height=40 };
            panel.Children.Add(variable); panel.Children.Add(locked);
            BarItemsPanel.SetShrinkable(variable,true);
            BarItemsPanel.SetPositionAnchor(locked,ItemPositionAnchor.Start);
            BarItemsPanel.SetPositionOffset(locked,250);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(250,VisualTreeHelper.GetOffset(locked).X,2);
            variable.Width=400;
            BarItemsPanel.InvalidateForChild(variable);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(250,VisualTreeHelper.GetOffset(locked).X,2);
            Assert.True(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(variable).Right<=250);
        });
    }

    [Fact]
    public void Universal_end_anchor_keeps_trailing_edge_as_content_grows()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var tray=new Border { Width=40,Height=40 };
            panel.Children.Add(tray);
            BarItemsPanel.SetPositionAnchor(tray,ItemPositionAnchor.End);
            BarItemsPanel.SetPositionOffset(tray,20);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(540,VisualTreeHelper.GetOffset(tray).X,2);
            tray.Width=140;
            // Real variable-width widgets (launcher, tasks, tray, media, clock)
            // explicitly invalidate the parent because a constrained WPF measure
            // can otherwise return the same DesiredSize and hide natural growth.
            BarItemsPanel.InvalidateForChild(tray);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(440,VisualTreeHelper.GetOffset(tray).X,2);
        });
    }

    [Fact]
    public void Universal_center_offset_works_on_vertical_bars()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel { ItemOrientation=System.Windows.Controls.Orientation.Vertical };
            var item=new Border { Width=40,Height=40 };
            panel.Children.Add(item);
            BarItemsPanel.SetPositionAnchor(item,ItemPositionAnchor.Center);
            BarItemsPanel.SetPositionOffset(item,-25);
            MeasureAndArrange(panel,48,600);
            Assert.Equal(255,VisualTreeHelper.GetOffset(item).Y,2);
        });
    }

    [Fact]
    public void Universal_anchor_settings_survive_clone_and_default_to_automatic()
    {
        var source=new ClockItem { PositionAnchor=ItemPositionAnchor.End,PositionOffset=25 };
        var clone=Assert.IsType<ClockItem>(BetterBarApp.Services.SettingsService.CloneItem(source));
        Assert.Equal(ItemPositionAnchor.End,clone.PositionAnchor);
        Assert.Equal(25,clone.PositionOffset);
        Assert.False(new ClockItem().HasPositionOverride);
    }

    [Fact]
    public void Start_lock_near_end_clips_instead_of_moving_its_reference()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var item=new Border { Width=200,Height=40 };
            panel.Children.Add(item);
            BarItemsPanel.SetPositionAnchor(item,ItemPositionAnchor.Start);
            BarItemsPanel.SetPositionOffset(item,550);
            MeasureAndArrange(panel,600,48);
            var slot=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(item);
            Assert.Equal(550,slot.X,2);
            Assert.Equal(50,slot.Width,2);
        });
    }

    [Fact]
    public void Growing_end_anchor_does_not_displace_preceding_start_lock()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var first=new Border { Width=40,Height=40 };
            var last=new Border { Width=500,Height=40 };
            panel.Children.Add(first); panel.Children.Add(last);
            BarItemsPanel.SetPositionAnchor(first,ItemPositionAnchor.Start);
            BarItemsPanel.SetPositionOffset(first,200);
            BarItemsPanel.SetPositionAnchor(last,ItemPositionAnchor.End);
            BarItemsPanel.SetPositionOffset(last,20);
            MeasureAndArrange(panel,600,48);
            var left=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(first);
            var right=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(last);
            Assert.Equal(200,left.X,2);
            Assert.Equal(40,left.Width,2);
            Assert.Equal(580,right.Right,2);
            Assert.True(right.Left>=left.Right);
        });
    }

    [Fact]
    public void Rest_end_keeps_clock_and_show_desktop_adjacent_on_vertical_bar()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel { ItemOrientation=System.Windows.Controls.Orientation.Vertical };
            var apps=new Border { Width=48,Height=150 };
            var clock=new Border { Width=48,Height=60 };
            var desktop=new Border { Width=48,Height=20 };
            panel.Children.Add(apps); panel.Children.Add(clock); panel.Children.Add(desktop);
            BarItemsPanel.SetPositionAnchor(clock,ItemPositionAnchor.RestEnd);
            BarItemsPanel.SetPositionOffset(clock,999); // ignored for automatic resting
            MeasureAndArrange(panel,48,600);
            Assert.Equal(520,VisualTreeHelper.GetOffset(clock).Y,2);
            Assert.Equal(580,VisualTreeHelper.GetOffset(desktop).Y,2);
            apps.Height=300; BarItemsPanel.InvalidateForChild(apps);
            MeasureAndArrange(panel,48,600);
            Assert.Equal(520,VisualTreeHelper.GetOffset(clock).Y,2);
            Assert.Equal(580,VisualTreeHelper.GetOffset(desktop).Y,2);
        });
    }
    [Fact]
    public void Resting_groups_keep_list_order_and_shrink_tasks_before_static_widgets()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var tasks=new Border { Width=800,Height=40 };
            var clock=new Border { Width=80,Height=40 };
            var desktop=new Border { Width=20,Height=40 };
            panel.Children.Add(tasks); panel.Children.Add(clock); panel.Children.Add(desktop);
            BarItemsPanel.SetShrinkable(tasks,true);
            BarItemsPanel.SetPositionAnchor(clock,ItemPositionAnchor.RestEnd);
            BarItemsPanel.SetPositionAnchor(desktop,ItemPositionAnchor.RestStart);
            MeasureAndArrange(panel,600,48);
            var a=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(tasks);
            var b=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(clock);
            var c=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(desktop);
            Assert.Equal(500,a.Width,2); Assert.Equal(500,b.X,2);
            Assert.Equal(580,c.X,2); Assert.Equal(600,c.Right,2);
        });
    }
    [Fact]
    public void Rest_center_and_end_recompute_using_natural_sizes()
    {
        RunSta(() =>
        {
            var panel=new BarItemsPanel();
            var center=new Border { Width=80,Height=40 };
            var tail=new Border { Width=40,Height=40 };
            panel.Children.Add(center); panel.Children.Add(tail);
            BarItemsPanel.SetPositionAnchor(center,ItemPositionAnchor.RestCenter);
            BarItemsPanel.SetPositionAnchor(tail,ItemPositionAnchor.RestEnd);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(260,VisualTreeHelper.GetOffset(center).X,2);
            Assert.Equal(560,VisualTreeHelper.GetOffset(tail).X,2);
            center.Width=120; BarItemsPanel.InvalidateForChild(center);
            MeasureAndArrange(panel,600,48);
            Assert.Equal(240,VisualTreeHelper.GetOffset(center).X,2);
            Assert.Equal(560,VisualTreeHelper.GetOffset(tail).X,2);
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
