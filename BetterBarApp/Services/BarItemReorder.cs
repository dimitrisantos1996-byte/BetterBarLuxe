namespace BetterBarApp.Services;

// Translate a pre-removal insertion slot into ObservableCollection.Move's
// final index. Adjacent slots around the dragged row are both no-ops.
internal static class BarItemReorder
{
    internal static bool TryGetDestination(int count,int from,int slot,out int to)
    {
        to=-1;
        if (count<2 || from<0 || from>=count || slot<0 || slot>count) return false;
        to=slot>from ? slot-1 : slot;
        return to!=from;
    }
}
