using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;
public class BarItemReorderTests
{
    [Theory]
    [InlineData(4,0,4,3)]
    [InlineData(4,3,0,0)]
    [InlineData(4,0,2,1)]
    [InlineData(4,2,1,1)]
    [InlineData(4,1,3,2)]
    public void InsertionSlotsResolveToFinalCollectionIndex(int count,int from,int slot,int expected)
    {
        Assert.True(BarItemReorder.TryGetDestination(count,from,slot,out int to));
        Assert.Equal(expected,to);
    }
    [Theory]
    [InlineData(4,2,2)]
    [InlineData(4,2,3)]
    [InlineData(1,0,1)]
    [InlineData(4,-1,2)]
    [InlineData(4,4,2)]
    [InlineData(4,2,5)]
    [InlineData(4,2,-1)]
    public void InvalidAndAdjacentSlotsAreNoOps(int count,int from,int slot)
        => Assert.False(BarItemReorder.TryGetDestination(count,from,slot,out _));
}
