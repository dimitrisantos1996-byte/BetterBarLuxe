using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public class TrayVisualIdentityTests
{
    private sealed record Slot(string Id, object Owner, string Title);

    private static bool Same(IReadOnlyList<Slot> before, IReadOnlyList<Slot> after) =>
        TrayVisualIdentity.SameSlots(before, after,
            x => x.Id, x => x.Owner);

    [Fact]
    public void Title_changes_do_not_rebuild_a_tray_or_lose_hover()
    {
        var app = new object();
        Assert.True(Same([new Slot("app1", app, "before")],
                         [new Slot("app1", app, "after")]));
    }

    [Fact]
    public void Equal_membership_and_order_keep_all_buttons_alive()
    {
        var one = new object();
        var two = new object();
        Assert.True(Same([new Slot("A", one, "name"), new Slot("B", two, "name")],
                         [new Slot("a", one, "new"), new Slot("b", two, "new")]));
    }

    [Fact]
    public void Reordered_icons_require_a_layout_change()
    {
        var one = new object();
        var two = new object();
        Assert.False(Same([new Slot("A", one, ""), new Slot("B", two, "")],
                          [new Slot("B", two, ""), new Slot("A", one, "")]));
    }

    [Fact]
    public void Replaced_owner_requires_new_mouse_callbacks()
    {
        Assert.False(Same([new Slot("A", new object(), "")],
                          [new Slot("A", new object(), "")]));
    }

    [Fact]
    public void Added_or_removed_icons_require_a_layout_change()
    {
        var one = new object();
        Assert.False(Same([new Slot("A", one, "")], []));
        Assert.False(Same([], [new Slot("A", one, "")]));
    }
}
