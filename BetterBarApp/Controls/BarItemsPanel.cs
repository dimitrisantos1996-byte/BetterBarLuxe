using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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

    private double[] _naturals = [];

    /// <summary>
    /// Force the owning <see cref="BarItemsPanel"/> to re-run its measure after <paramref name="child"/>
    /// changed its own desired width in place (grew/shrank a Canvas, button count, etc.).
    ///
    /// The panel measures each child unconstrained (to learn its natural width) and then re-measures it
    /// at the finite width it allocated — and WPF caches that finite constraint. So a child that later
    /// changes its own width and invalidates only ITS measure is re-measured against the stale finite
    /// width, reports an unchanged DesiredSize, and the panel never reflows. Invalidating the panel
    /// itself makes its unconstrained first pass re-read the new natural width.
    /// </summary>
    public static void InvalidateForChild(DependencyObject child)
    {
        DependencyObject p = child;
        while ((p = VisualTreeHelper.GetParent(p)) != null)
            if (p is BarItemsPanel panel) { panel.InvalidateMeasure(); return; }
    }

    public static readonly DependencyProperty ItemOrientationProperty = DependencyProperty.Register(
        nameof(ItemOrientation), typeof(Orientation), typeof(BarItemsPanel),
        new FrameworkPropertyMetadata(Orientation.Horizontal,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Top/bottom bars flow horizontally; left/right bars flow vertically.</summary>
    public Orientation ItemOrientation
    {
        get => (Orientation)GetValue(ItemOrientationProperty);
        set => SetValue(ItemOrientationProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        bool vertical = ItemOrientation == Orientation.Vertical;
        var children = InternalChildren;
        int count = children.Count;
        double cross = vertical ? availableSize.Width : availableSize.Height;
        double finiteCross = double.IsInfinity(cross) ? 0 : cross;

        _naturals = new double[count];
        double maxCross = 0;
        for (int i = 0; i < count; i++)
        {
            children[i].Measure(vertical
                ? new Size(finiteCross, double.PositiveInfinity)
                : new Size(double.PositiveInfinity, finiteCross));
            _naturals[i] = vertical ? children[i].DesiredSize.Height : children[i].DesiredSize.Width;
            maxCross = Math.Max(maxCross,
                vertical ? children[i].DesiredSize.Width : children[i].DesiredSize.Height);
        }

        double availableMain = vertical ? availableSize.Height : availableSize.Width;
        var finals = ComputeFinals(children, _naturals, availableMain);
        double usedMain = 0;
        for (int i = 0; i < count; i++)
        {
            children[i].Measure(vertical
                ? new Size(finiteCross, finals[i])
                : new Size(finals[i], finiteCross));
            usedMain += finals[i];
        }

        double finalMain = double.IsInfinity(availableMain) ? usedMain : availableMain;
        double finalCross = double.IsInfinity(cross) ? maxCross : cross;
        return vertical ? new Size(finalCross, finalMain) : new Size(finalMain, finalCross);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        bool vertical = ItemOrientation == Orientation.Vertical;
        var children = InternalChildren;
        var finals = ComputeFinals(children, _naturals, vertical ? finalSize.Height : finalSize.Width);

        double offset = 0;
        for (int i = 0; i < children.Count; i++)
        {
            double length = finals.Length > i ? finals[i] : 0;
            children[i].Arrange(vertical
                ? new Rect(0, offset, finalSize.Width, length)
                : new Rect(offset, 0, length, finalSize.Height));
            offset += length;
        }
        return finalSize;
    }

    private static double[] ComputeFinals(UIElementCollection children, double[] naturals, double availW)
    {
        int count = children.Count;
        var finals = new double[count];
        Array.Copy(naturals, finals, Math.Min(naturals.Length, count));

        if (double.IsInfinity(availW)) return finals;   // unconstrained: keep content widths

        int growIdx = -1;
        double fixedW = 0, shrinkNatural = 0;
        for (int i = 0; i < count; i++)
        {
            if (growIdx < 0 && GetGrow(children[i])) { growIdx = i; continue; }
            if (GetShrinkable(children[i])) shrinkNatural += naturals[i];
            else                            fixedW       += naturals[i];
        }

        double totalNonGrow = fixedW + shrinkNatural;

        if (totalNonGrow <= availW)
        {
            // Everything fits at content size; the grow item soaks up the remainder.
            if (growIdx >= 0) finals[growIdx] = Math.Max(0, availW - totalNonGrow);
        }
        else
        {
            // Overflow: fixed items keep their content width; shrinkables scale down to fit.
            double availForShrink = Math.Max(0, availW - fixedW);
            double scale = shrinkNatural > 0 ? Math.Min(1.0, availForShrink / shrinkNatural) : 1.0;
            for (int i = 0; i < count; i++)
            {
                if (i == growIdx) { finals[i] = 0; continue; }
                if (GetShrinkable(children[i])) finals[i] = naturals[i] * scale;
            }
        }
        return finals;
    }
}
