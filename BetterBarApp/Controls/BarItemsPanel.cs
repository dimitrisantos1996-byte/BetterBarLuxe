using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterBarApp.Models;

namespace BetterBarApp.Controls;

/// <summary>
/// Lays bar items out left-to-right with these sizing rules:
///   1. Every non-grow item is sized to its content (its natural/desired width).
///   2. If the items' total exceeds the available width, all <b>shrinkable</b> items are
///      scaled down proportionally (to their natural width) until everything fits — with no
///      minimum, so they can collapse as far as needed.
///   3. The single <b>grow</b> item (if any) then expands to consume whatever width is left.
///
/// "Grow" and "Shrinkable" are attached properties set by PanelWindow from the item model.
/// </summary>
public sealed class BarItemsPanel : Panel
{
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached(
        "Grow", typeof(bool), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static void SetGrow(UIElement e, bool v) => e.SetValue(GrowProperty, v);
    public static bool GetGrow(UIElement e) => (bool)e.GetValue(GrowProperty);

    public static readonly DependencyProperty ShrinkableProperty = DependencyProperty.RegisterAttached(
        "Shrinkable", typeof(bool), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static void SetShrinkable(UIElement e, bool v) => e.SetValue(ShrinkableProperty, v);
    public static bool GetShrinkable(UIElement e) => (bool)e.GetValue(ShrinkableProperty);

    /// <summary>Fixed separator position, measured in WPF DIPs from the
    /// near/top edge. NaN means normal flow. Locked separators never act as
    /// grow-to-fill spacers, and their coordinate survives task-count changes.</summary>
    public static readonly DependencyProperty LockedPositionProperty =
        DependencyProperty.RegisterAttached("LockedPosition", typeof(double),
            typeof(BarItemsPanel), new FrameworkPropertyMetadata(double.NaN,
                FrameworkPropertyMetadataOptions.AffectsParentMeasure |
                FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static void SetLockedPosition(UIElement element, double offset) =>
        element.SetValue(LockedPositionProperty, offset);

    public static double GetLockedPosition(UIElement element) =>
        (double)element.GetValue(LockedPositionProperty);

    public static readonly DependencyProperty PositionAnchorProperty = DependencyProperty.RegisterAttached(
        "PositionAnchor", typeof(ItemPositionAnchor), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(ItemPositionAnchor.Automatic,
            FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static void SetPositionAnchor(UIElement e, ItemPositionAnchor value) => e.SetValue(PositionAnchorProperty,value);
    public static ItemPositionAnchor GetPositionAnchor(UIElement e) => (ItemPositionAnchor)e.GetValue(PositionAnchorProperty);

    public static readonly DependencyProperty PositionOffsetProperty = DependencyProperty.RegisterAttached(
        "PositionOffset", typeof(int), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static void SetPositionOffset(UIElement e,int value) => e.SetValue(PositionOffsetProperty,value);
    public static int GetPositionOffset(UIElement e) => (int)e.GetValue(PositionOffsetProperty);

    private double[] _naturals = [];

    /// <summary>
    /// Start buttons may opt out of normal sequential flow and reserve their own
    /// fixed edge/centre slot. The choice is stored on the button model rather
    /// than in its bar definition, so it survives task count and icon changes.
    /// </summary>
    public static readonly DependencyProperty DockProperty = DependencyProperty.RegisterAttached(
        "Dock", typeof(StartButtonDock), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(StartButtonDock.Flow,
            FrameworkPropertyMetadataOptions.AffectsParentMeasure |
            FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static void SetDock(UIElement element, StartButtonDock value) =>
        element.SetValue(DockProperty, value);

    public static StartButtonDock GetDock(UIElement element) =>
        (StartButtonDock)element.GetValue(DockProperty);

    public static readonly DependencyProperty ItemOrientationProperty = DependencyProperty.Register(
        nameof(ItemOrientation), typeof(Orientation), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(Orientation.Horizontal,
            FrameworkPropertyMetadataOptions.AffectsMeasure |
            FrameworkPropertyMetadataOptions.AffectsArrange));

    public Orientation ItemOrientation
    {
        get => (Orientation)GetValue(ItemOrientationProperty);
        set => SetValue(ItemOrientationProperty, value);
    }

    public static void InvalidateForChild(DependencyObject child)
    {
        DependencyObject p = child;
        while ((p = VisualTreeHelper.GetParent(p)) != null)
            if (p is BarItemsPanel panel) { panel.InvalidateMeasure(); return; }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        bool vertical = ItemOrientation == Orientation.Vertical;
        var children = InternalChildren;
        int count = children.Count;
        double cross = vertical ? availableSize.Width : availableSize.Height;
        double finiteCross = double.IsInfinity(cross) ? 0 : Math.Max(0, cross);

        _naturals = new double[count];
        double maxCross = 0;
        for (int i = 0; i < count; i++)
        {
            children[i].Measure(vertical
                ? new Size(finiteCross, double.PositiveInfinity)
                : new Size(double.PositiveInfinity, finiteCross));

            double natural = vertical ? children[i].DesiredSize.Height : children[i].DesiredSize.Width;
            // A just-created StartButtonControl sizes itself on SizeChanged,
            // so its initial desired length may be zero. Give docked buttons
            // a square provisional slot instead of pinning a zero-width item.
            if (GetDock(children[i]) != StartButtonDock.Flow && natural < 1)
                natural = finiteCross > 0 ? finiteCross : 40;
            _naturals[i] = Math.Max(0, natural);
            maxCross = Math.Max(maxCross, vertical
                ? children[i].DesiredSize.Width : children[i].DesiredSize.Height);
        }

        double availableMain = vertical ? availableSize.Height : availableSize.Width;
        var plan = Solve(children, _naturals, availableMain);
        for (int i = 0; i < count; i++)
            children[i].Measure(vertical
                ? new Size(finiteCross, plan.Lengths[i])
                : new Size(plan.Lengths[i], finiteCross));

        double finalMain = double.IsInfinity(availableMain) ? plan.UsedMain : availableMain;
        double finalCross = double.IsInfinity(cross) ? maxCross : cross;
        return vertical ? new Size(finalCross, finalMain) : new Size(finalMain, finalCross);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        bool vertical = ItemOrientation == Orientation.Vertical;
        var plan = Solve(InternalChildren, _naturals,
            vertical ? finalSize.Height : finalSize.Width);

        for (int i = 0; i < InternalChildren.Count; i++)
        {
            double length = Math.Max(0, plan.Lengths[i]);
            double offset = plan.Offsets[i];
            InternalChildren[i].Arrange(vertical
                ? new Rect(0, offset, finalSize.Width, length)
                : new Rect(offset, 0, length, finalSize.Height));
        }
        return finalSize;
    }

    private sealed record LayoutPlan(double[] Lengths, double[] Offsets, double UsedMain);

    private static LayoutPlan Solve(UIElementCollection children, double[] naturals, double main)
    {
        if (double.IsFinite(main) && main >= 0 && children.Cast<UIElement>().Any(x => IsRestAnchor(GetPositionAnchor(x))))
            return SolveResting(children,naturals,main);
        if (double.IsFinite(main) && main > 0 && children.Cast<UIElement>().Any(x => IsExplicitAnchor(GetPositionAnchor(x))))
            return SolveWithItemAnchors(children,naturals,main);

        // A normal bar takes the exact existing layout route, with zero
        // behavioural change for items that have no position locks.
        if (!double.IsInfinity(main) && !double.IsNaN(main) && main > 0 &&
            children.Cast<UIElement>().Any(x =>
                double.IsFinite(GetLockedPosition(x)) && GetLockedPosition(x) >= 0))
            return SolveWithLockedSeparators(children, naturals, main);

        return SolveNormal(children, naturals, main);
    }

    private static bool IsRestAnchor(ItemPositionAnchor a) =>
        a is ItemPositionAnchor.RestStart or ItemPositionAnchor.RestCenter or ItemPositionAnchor.RestEnd;

    /// <summary>Automatic resting respects list order. Exact manual locks and
    /// existing separator/start anchors delimit independent resting regions.
    /// No captured position or saved offset is used for a resting item.</summary>
    private static LayoutPlan SolveResting(UIElementCollection children,double[] natural,double main)
    {
        int n=children.Count;
        var lengths=new double[n]; var offsets=new double[n];
        var legacy=SolveNormal(children,natural,main);
        int previous=-1;
        double cursor=0;
        for(int i=0;i<n;i++)
        {
            var child=children[i];
            var anchor=GetPositionAnchor(child);
            double size=Math.Min(main,Math.Max(0,natural[i]));
            double requested;
            if(IsExplicitAnchor(anchor))
            {
                double off=GetPositionOffset(child);
                requested=anchor switch
                {
                    ItemPositionAnchor.End => main-Math.Max(0,off)-size,
                    ItemPositionAnchor.Center => main/2+off-size/2,
                    _ => Math.Max(0,off)
                };
            }
            else if(double.IsFinite(GetLockedPosition(child)) && GetLockedPosition(child)>=0)
                requested=GetLockedPosition(child);
            else if(GetDock(child)!=StartButtonDock.Flow)
                requested=legacy.Offsets[i];
            else continue;
            double start=Math.Clamp(requested,cursor,Math.Max(cursor,main-size));
            PlaceRestRegion(children,natural,previous+1,i,cursor,start,lengths,offsets);
            offsets[i]=start; lengths[i]=Math.Min(size,Math.Max(0,main-start));
            cursor=start+lengths[i]; previous=i;
        }
        PlaceRestRegion(children,natural,previous+1,n,cursor,main,lengths,offsets);
        return new LayoutPlan(lengths,offsets,main);
    }

    private static void PlaceRestRegion(UIElementCollection children,double[] natural,
        int first,int end,double start,double finish,double[] lengths,double[] offsets)
    {
        if(first>=end) return;
        double capacity=Math.Max(0,finish-start);
        var groups=new[]{new List<int>(),new List<int>(),new List<int>()};
        int group=0,grow=-1;
        double fixedSize=0,flexSize=0;
        for(int i=first;i<end;i++)
        {
            // A resting mode starts (or continues) a contiguous group.
            // Following automatic items inherit it. List order wins over
            // contradictory alignment choices: groups never cross.
            int requested=GetPositionAnchor(children[i]) switch
            {
                ItemPositionAnchor.RestStart => 0,
                ItemPositionAnchor.RestCenter => 1,
                ItemPositionAnchor.RestEnd => 2,
                _ => group
            };
            group=Math.Max(group,requested);
            groups[group].Add(i);
            lengths[i]=Math.Max(0,natural[i]);
            if(grow<0 && GetGrow(children[i])) grow=i;
            if(GetShrinkable(children[i])) flexSize+=lengths[i]; else fixedSize+=lengths[i];
        }
        // Prefer natural sizes of static widgets. Flexible task lists contract
        // first, then all remaining widths scale only if physical space is
        // genuinely insufficient. Never give one group a stale pixel offset.
        if(fixedSize+flexSize>capacity)
        {
            double scale=flexSize>0?Math.Clamp((capacity-fixedSize)/flexSize,0,1):0;
            double fixedScale=fixedSize>0?Math.Min(1,capacity/fixedSize):1;
            for(int i=first;i<end;i++)
                lengths[i]*=GetShrinkable(children[i])?scale:fixedScale;
        }
        double near=groups[0].Sum(i=>lengths[i]),center=groups[1].Sum(i=>lengths[i]),far=groups[2].Sum(i=>lengths[i]);
        double centerStart=Math.Clamp(start+(capacity-center)/2,start+near,Math.Max(start+near,finish-far-center));
        double farStart=Math.Max(start+near+center,finish-far);
        if(groups[1].Count==0) centerStart=farStart;
        // Expand only within the available region; the right/bottom cluster
        // and the centre cluster remain stable when the task count changes.
        if(grow>=0)
        {
            if(groups[0].Contains(grow))
            {
                double extra=Math.Max(0,centerStart-start-near);
                lengths[grow]+=extra; near+=extra;
            }
            else if(groups[1].Contains(grow))
            {
                double extra=Math.Max(0,farStart-start-near-center);
                lengths[grow]+=extra; center+=extra; centerStart=start+near;
            }
            else
            {
                double extra=Math.Max(0,farStart-(groups[1].Count>0?centerStart+center:start+near));
                lengths[grow]+=extra; far+=extra; farStart-=extra;
            }
        }
        var positions=new[]{start,centerStart,farStart};
        for(int g=0;g<3;g++)
        {
            double pos=positions[g];
            foreach(int i in groups[g])
            {
                offsets[i]=Math.Clamp(pos,start,finish);
                lengths[i]=Math.Min(lengths[i],Math.Max(0,finish-offsets[i]));
                pos+=lengths[i];
            }
        }
    }

    private static bool IsExplicitAnchor(ItemPositionAnchor a) =>
        a is ItemPositionAnchor.Start or ItemPositionAnchor.Center or ItemPositionAnchor.End;

    /// <summary>Resolve universal anchors independently of the order of locked items.
    /// Reserve their slots before distributing ordinary flow into the gaps.
    /// Legacy-only bars continue to use the old solver unchanged.</summary>
    private static LayoutPlan SolveWithItemAnchors(UIElementCollection children,double[] naturals,double main)
    {
        int n=children.Count;
        var lengths=new double[n];
        var offsets=new double[n];
        var legacy=SolveNormal(children,naturals,main);
        var anchors=new List<(int Index,ItemPositionAnchor Side,double Reference,double Start,double Size)>();
        for (int i=0;i<n;i++)
        {
            var child=children[i];
            var side=GetPositionAnchor(child);
            double size=Math.Min(main,Math.Max(0,naturals[i]));
            double reference;
            if (IsExplicitAnchor(side))
            {
                int offset=GetPositionOffset(child);
                reference=side switch
                {
                    ItemPositionAnchor.Start => Math.Clamp((double)offset,0,main),
                    ItemPositionAnchor.End => Math.Clamp(main-Math.Max(0,(double)offset),0,main),
                    _ => Math.Clamp(main/2+offset,0,main)
                };
            }
            else if (double.IsFinite(GetLockedPosition(child)) && GetLockedPosition(child)>=0)
            {
                side=ItemPositionAnchor.Start;
                reference=Math.Clamp(GetLockedPosition(child),0,main);
            }
            else if (GetDock(child)!=StartButtonDock.Flow)
            {
                // Preserve the legacy solver's placement for docked Start controls.
                side=ItemPositionAnchor.Start;
                reference=Math.Clamp(legacy.Offsets[i],0,main);
            }
            else continue;
            double requested=side switch
            {
                ItemPositionAnchor.End => reference-size,
                ItemPositionAnchor.Center => reference-size/2,
                _ => reference
            };
            anchors.Add((i,side,reference,Math.Clamp(requested,0,main),size));
        }
        // Reference, not current content width, determines ordering. An expanding
        // end-anchored tray cannot jump ahead of another anchor as it grows.
        anchors=anchors.OrderBy(a=>a.Reference).ThenBy(a=>a.Index).ToList();
        double cursor=0;
        for(int k=0;k<anchors.Count;k++)
        {
            var a=anchors[k];
            double nextBoundary=main;
            if(k+1<anchors.Count)
            {
                var next=anchors[k+1];
                // A start lock owns its leading edge. For an end lock, leave
                // its trailing edge fixed and let its content contract towards
                // that edge if it conflicts with the preceding anchored item.
                // Reserve a full slot for a fixed-size successor where possible.
                double desiredEnd=a.Side switch
                {
                    ItemPositionAnchor.End => a.Reference,
                    ItemPositionAnchor.Center => a.Reference+a.Size/2,
                    _ => a.Reference+a.Size
                };
                double boundary=next.Side==ItemPositionAnchor.Start ? next.Reference :
                    GetShrinkable(children[a.Index]) && !GetShrinkable(children[next.Index])
                        ? Math.Max(a.Reference,next.Start)
                        : Math.Max(next.Start,Math.Min(desiredEnd,next.Reference));
                nextBoundary=Math.Clamp(boundary,cursor,main);
            }
            double start=Math.Clamp(a.Start,cursor,main);
            double end=Math.Min(main,start+a.Size);
            if(a.Side==ItemPositionAnchor.End)
            {
                end=Math.Clamp(a.Reference,cursor,main);
                start=Math.Max(cursor,end-a.Size);
            }
            else if(a.Side==ItemPositionAnchor.Center)
            {
                // Keep the midpoint when there is room on both sides.
                double radius=Math.Max(0,Math.Min(a.Size/2,Math.Min(a.Reference-cursor,nextBoundary-a.Reference)));
                double center=Math.Clamp(a.Reference,cursor,nextBoundary);
                start=center-radius; end=center+radius;
            }
            start=Math.Min(start,nextBoundary);
            end=Math.Clamp(end,start,nextBoundary);
            offsets[a.Index]=start;
            lengths[a.Index]=end-start;
            cursor=end;
        }

        // Each ordinary item belongs to the gap before the next anchor in
        // list order (or after the preceding anchor if there is no next).
        // Reordering in Settings changes its region without changing anchor coordinates.
        var anchorIndex=anchors.Select((a,k)=>(a.Index,k)).ToDictionary(x=>x.Index,x=>x.k);
        var gaps=Enumerable.Range(0,anchors.Count+1).Select(_=>new List<int>()).ToArray();
        int nextGap=anchors.Count;
        for(int i=n-1;i>=0;i--)
        {
            if(anchorIndex.TryGetValue(i,out int k)) nextGap=k;
            else gaps[nextGap].Insert(0,i);
        }
        // Trailing flow uses the last physical gap, which is consistent with
        // the normal list order for ordinary layouts.
        for(int k=0;k<gaps.Length;k++)
        {
            double start=k==0?0:offsets[anchors[k-1].Index]+lengths[anchors[k-1].Index];
            double end=k==anchors.Count?main:offsets[anchors[k].Index];
            PlaceFlow(children,naturals,gaps[k],start,Math.Max(0,end-start),lengths,offsets);
        }
        return new LayoutPlan(lengths,offsets,main);
    }

    private static LayoutPlan SolveNormal(UIElementCollection children, double[] naturals, double main)
    {
        int n = children.Count;
        var lengths = new double[n];
        var offsets = new double[n];
        Array.Copy(naturals, lengths, Math.Min(n, naturals.Length));

        var near = new List<int>();
        var centre = new List<int>();
        var far = new List<int>();
        var flow = new List<int>();
        for (int i = 0; i < n; i++)
        {
            switch (GetDock(children[i]))
            {
                case StartButtonDock.Near: near.Add(i); break;
                case StartButtonDock.Center: centre.Add(i); break;
                case StartButtonDock.Far: far.Add(i); break;
                default: flow.Add(i); break;
            }
        }

        // The original flow layout is retained verbatim when all locks are off,
        // so existing bar definitions and separator layouts are unaffected.
        if (near.Count == 0 && far.Count == 0 && centre.Count == 0)
        {
            var widths = ComputeFlowSizes(children, naturals, flow, main);
            double x = 0;
            foreach (int i in flow)
            {
                lengths[i] = widths[i];
                offsets[i] = x;
                x += widths[i];
            }
            return new LayoutPlan(lengths, offsets, double.IsInfinity(main) ? x : main);
        }

        double usable = double.IsInfinity(main) ? naturals.Sum() : Math.Max(0, main);
        double nearLen = near.Sum(i => lengths[i]);
        double farLen = far.Sum(i => lengths[i]);
        double centreLen = centre.Sum(i => lengths[i]);

        double nearPos = 0;
        foreach (int i in near)
        {
            offsets[i] = nearPos;
            nearPos += lengths[i];
        }

        double farPos = Math.Max(nearPos, usable - farLen);
        foreach (int i in far)
        {
            offsets[i] = farPos;
            farPos += lengths[i];
        }

        if (centre.Count == 0)
        {
            PlaceFlow(children, naturals, flow, nearLen,
                Math.Max(0, usable - nearLen - farLen), lengths, offsets);
        }
        else
        {
            // The centre is a real viewport coordinate, not the midpoint of
            // whichever separators/tasks happen to be in the bar today.
            double middleStart = Math.Clamp(
                (usable - centreLen) / 2,
                Math.Min(nearLen, usable),
                Math.Max(Math.Min(nearLen, usable), usable - farLen - centreLen));

            double pos = middleStart;
            foreach (int i in centre)
            {
                offsets[i] = pos;
                pos += lengths[i];
            }

            // Flow widgets before a centre-docked Start go to its near side;
            // those after go to its far side. A grow-to-fill Task Buttons
            // control uses only its own zone and never displaces the Start.
            int firstCentre = centre[0];
            var before = flow.Where(i => i < firstCentre).ToList();
            var after = flow.Where(i => i > firstCentre).ToList();
            PlaceFlow(children, naturals, before, nearLen,
                Math.Max(0, middleStart - nearLen), lengths, offsets);
            PlaceFlow(children, naturals, after, middleStart + centreLen,
                Math.Max(0, usable - farLen - middleStart - centreLen), lengths, offsets);
        }

        return new LayoutPlan(lengths, offsets, usable);
    }


    private static LayoutPlan SolveWithLockedSeparators(
        UIElementCollection children, double[] naturals, double main)
    {
        int count = children.Count;
        var basePlan = SolveNormal(children, naturals, main);
        var lengths = (double[])basePlan.Lengths.Clone();
        var offsets = new double[count];

        // Treat previously docked Start buttons as fixed anchors too.
        // Their positions come from the original solver. This preserves
        // Start dock preferences wherever anchors do not physically conflict.
        var anchors = new List<(int Index, double Position)>();
        for (int i = 0; i < count; i++)
        {
            double locked = GetLockedPosition(children[i]);
            if (double.IsFinite(locked) && locked >= 0)
                anchors.Add((i, locked));
            else if (GetDock(children[i]) != StartButtonDock.Flow)
                anchors.Add((i, basePlan.Offsets[i]));
        }

        double cursor = 0;
        int previous = -1;
        foreach (var (index, requested) in anchors)
        {
            double size = Math.Max(0, naturals[index]);
            double pos = Math.Clamp(requested,
                Math.Min(cursor, main),
                Math.Max(Math.Min(cursor, main), main - size));

            var flow = Enumerable.Range(previous + 1, index - previous - 1)
                .Where(i => GetDock(children[i]) == StartButtonDock.Flow).ToList();
            PlaceFlow(children, naturals, flow, cursor,
                Math.Max(0, pos - cursor), lengths, offsets);

            offsets[index] = pos;
            lengths[index] = Math.Min(size, Math.Max(0, main - pos));
            cursor = pos + lengths[index];
            previous = index;
        }

        var tail = Enumerable.Range(previous + 1, count - previous - 1)
            .Where(i => GetDock(children[i]) == StartButtonDock.Flow).ToList();
        PlaceFlow(children, naturals, tail, cursor,
            Math.Max(0, main - cursor), lengths, offsets);

        return new LayoutPlan(lengths, offsets, main);
    }

    private static void PlaceFlow(
        UIElementCollection children, double[] naturals, List<int> indices,
        double start, double capacity, double[] lengths, double[] offsets)
    {
        var computed = ComputeFlowSizes(children, naturals, indices, capacity);
        double used = 0;
        foreach (int i in indices)
        {
            double size = Math.Min(computed[i], Math.Max(0, capacity - used));
            lengths[i] = size;
            offsets[i] = start + used;
            used += size;
        }
    }

    private static double[] ComputeFlowSizes(
        UIElementCollection children, double[] natural,
        List<int> indices, double available)
    {
        var lengths = new double[children.Count];
        foreach (int i in indices) lengths[i] = natural[i];
        if (double.IsInfinity(available)) return lengths;

        int grow = -1;
        double fixedLength = 0, shrinkLength = 0;
        foreach (int i in indices)
        {
            if (grow == -1 && GetGrow(children[i])) { grow = i; continue; }
            if (GetShrinkable(children[i])) shrinkLength += natural[i];
            else fixedLength += natural[i];
        }

        if (fixedLength + shrinkLength <= available)
        {
            if (grow >= 0) lengths[grow] = Math.Max(0, available - fixedLength - shrinkLength);
        }
        else
        {
            double factor = shrinkLength <= 0
                ? 1 : Math.Min(1, Math.Max(0, available - fixedLength) / shrinkLength);
            foreach (int i in indices)
            {
                if (i == grow) lengths[i] = 0;
                else if (GetShrinkable(children[i])) lengths[i] = natural[i] * factor;
            }
        }
        return lengths;
    }
}
