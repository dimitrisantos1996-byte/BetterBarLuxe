using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class TaskGroupingTests
{
    [Fact]
    public void Groups_by_identity_case_insensitively_and_preserves_first_seen_order()
    {
        var input = new[] { ("a","Browser"), ("b","Editor"), ("c","browser") };
        var groups = TaskGrouping.Partition(input, w => w.Item2, true);
        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { "a", "c" }, groups[0].Select(w => w.Item1));
        Assert.Equal("b", groups[1][0].Item1);
    }

    [Fact]
    public void Unknown_identities_never_combine()
    {
        var groups = TaskGrouping.Partition(new[] { 1, 2 }, _ => null, true);
        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void Disabled_grouping_keeps_each_window_and_default_is_off()
    {
        Assert.False(new TaskButtonsItem().GroupByApplication);
        Assert.Equal(2, TaskGrouping.Partition(new[] { 1, 2 }, _ => "app", false).Count);
    }

    [Fact]
    public void Setting_survives_cloning()
    {
        Assert.True(Assert.IsType<TaskButtonsItem>(SettingsService.CloneItem(new TaskButtonsItem { GroupByApplication = true })).GroupByApplication);
    }
}
