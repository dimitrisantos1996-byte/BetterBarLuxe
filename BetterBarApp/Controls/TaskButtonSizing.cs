namespace BetterBarApp.Controls;

/// <summary>Main-axis size of a compact task stack, including only the gaps
/// between actual buttons. A constrained stack compresses spacing and buttons
/// rather than overflowing adjacent bar items.</summary>
internal static class TaskButtonSizing
{
    internal readonly record struct StackFit(double Button,double Gap,double Padding);

    internal static double NaturalLength(int count,double button,double gap,double padding)
        => count<=0 ? 0 : count*Math.Max(0,button)+(count-1)*Math.Max(0,gap)+2*Math.Max(0,padding);

    internal static StackFit Fit(int count,double maximum,double gap,double padding,double available)
    {
        if(count<=0 || available<=0) return new(0,0,0);
        maximum=Math.Max(0,maximum);
        gap=Math.Max(0,gap);
        padding=Math.Max(0,padding);
        // Reserve at least one pixel per button whenever there is room.
        double spaceForSpacing=Math.Max(0,available-count*Math.Min(1,maximum));
        double preferredSpacing=2*padding+(count-1)*gap;
        double factor=preferredSpacing>0?Math.Min(1,spaceForSpacing/preferredSpacing):1;
        padding*=factor; gap*=factor;
        double button=Math.Clamp((available-2*padding-(count-1)*gap)/count,0,maximum);
        return new(button,gap,padding);
    }
}
