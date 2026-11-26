using System.Drawing;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class Start11OverlayTests
{
    [Fact]
    public void UsesOnePhysicalPixelPerDistinctMonitorOriginAndRetainsUnchangedHandles()
    {
        var created = new List<Rectangle>();
        var destroyed = new List<IntPtr>();
        var set = new Start11OverlaySet(r => { created.Add(r); return new IntPtr(created.Count); }, destroyed.Add);
        var primary = new Rectangle(0, 0, 2560, 1440);
        var left = new Rectangle(-1920, -200, 1920, 1080);
        set.Reconcile(new[] { primary, left, primary, Rectangle.Empty });
        Assert.Equal(2, created.Count);
        Assert.Contains(new Rectangle(0, 0, 1, 1), created);
        Assert.Contains(new Rectangle(-1920, -200, 1, 1), created);
        set.Reconcile(new[] { left, primary });
        Assert.Equal(2, created.Count);
        Assert.Empty(destroyed);
        set.Reconcile(new[] { primary });
        Assert.Single(destroyed);
        set.Clear();
        set.Clear();
        Assert.Equal(2, destroyed.Distinct().Count());
        Assert.Equal(2, destroyed.Count);
    }

    [Fact]
    public void FailedCreationCanRetryAndZeroHandleIsNeverDestroyed()
    {
        int attempts = 0;
        var destroyed = new List<IntPtr>();
        var set = new Start11OverlaySet(_ => ++attempts == 1 ? IntPtr.Zero : new IntPtr(42), destroyed.Add);
        var screens = new[] { new Rectangle(0, 0, 1920, 1080) };
        set.Reconcile(screens);
        set.Reconcile(screens);
        set.Reconcile(screens);
        Assert.Equal(2, attempts);
        set.Clear();
        Assert.Equal(new IntPtr(42), Assert.Single(destroyed));
    }
}
