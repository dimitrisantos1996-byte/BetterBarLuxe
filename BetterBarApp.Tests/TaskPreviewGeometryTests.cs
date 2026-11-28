using System.Drawing;
using BetterBarApp.Controls;
using Xunit;

namespace BetterBarApp.Tests;

public class TaskPreviewGeometryTests
{
    [Fact] public void Wide_preview_is_letterboxed_without_stretching()
    {
        Assert.Equal(new Rectangle(10,45,200,100),TaskPreviewGeometry.Fit(new Rectangle(10,20,200,150),1920,960));
    }
    [Fact] public void Portrait_preview_is_pillarboxed()
    {
        Assert.Equal(new Rectangle(75,0,50,100),TaskPreviewGeometry.Fit(new Rectangle(0,0,200,100),600,1200));
    }
    [Fact] public void Invalid_dimensions_keep_fallback_bounds()
    {
        var target=new Rectangle(10,20,200,150);
        Assert.Equal(target,TaskPreviewGeometry.Fit(target,0,0));
    }
}
