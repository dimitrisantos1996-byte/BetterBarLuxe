using BetterBarApp.Controls;
using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class BarItemMenuPolicyTests
{
    [Fact]
    public void OnlyBarBackgroundAndStartButtonsHaveAppWideCommands()
    {
        Assert.True(BarItemMenu.IncludesAppCommands(null));
        foreach (var type in ItemTypeRegistry.Types)
        {
            var item = type.Factory();
            Assert.Equal(item is StartButtonItem, BarItemMenu.IncludesAppCommands(item));
        }
    }

    [Fact]
    public void MenuHitTestingHandlesTextRunsAndEmptyBackground()
    {
        RunSta(() =>
        {
            var background = new System.Windows.Controls.Grid();
            var label = new System.Windows.Controls.TextBlock();
            var run = new System.Windows.Documents.Run("Clock");
            label.Inlines.Add(run);
            background.Children.Add(label);
            var item = new ClockItem();
            BetterBarApp.Windows.PanelWindow.SetItem(label, item);
            Assert.Same(item, BetterBarApp.Windows.PanelWindow.FindItem(run));
            Assert.Same(item, BetterBarApp.Windows.PanelWindow.FindItem(label));
            Assert.Null(BetterBarApp.Windows.PanelWindow.FindItem(background));
            Assert.Null(BetterBarApp.Windows.PanelWindow.FindItem(new System.Windows.DependencyObject()));
        });
    }

    [Fact]
    public void MenuIconsAreIndependentAndShareFrozenImageSource()
    {
        RunSta(() =>
        {
            var first = AppImages.NewIcon();
            var second = AppImages.NewIcon();
            Assert.NotSame(first, second);
            Assert.NotNull(first.Source);
            Assert.Same(first.Source, second.Source);
            Assert.True(first.Source.IsFrozen);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
