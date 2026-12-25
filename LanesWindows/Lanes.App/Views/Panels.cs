using System.Windows;
using System.Windows.Controls;

namespace Lanes.App;

/// <summary>Equal columns, as many as fit at the smallest width, and equal heights in each row.</summary>
sealed class TilePanel(double minWidth, double gap, int maxColumns = 2) : Panel
{
    int Columns(double width) => double.IsInfinity(width) ? maxColumns : Math.Clamp((int)((width + gap) / (minWidth + gap)), 1, maxColumns);

    protected override Size MeasureOverride(Size available)
    {
        var columns = Columns(available.Width);
        // Whole pixels as below: a tile measured a fraction wider than its place would lose its right edge.
        var each = double.IsInfinity(available.Width) ? minWidth : Math.Floor((available.Width - gap * (columns - 1)) / columns);
        double height = 0;
        for (var i = 0; i < InternalChildren.Count; i += columns)
        {
            double row = 0;
            for (var j = i; j < Math.Min(i + columns, InternalChildren.Count); j++)
            {
                InternalChildren[j].Measure(new Size(each, double.PositiveInfinity));
                row = Math.Max(row, InternalChildren[j].DesiredSize.Height);
            }
            height += row + (i > 0 ? gap : 0);
        }
        return new Size(each * columns + gap * (columns - 1), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var each = Math.Floor((final.Width - gap * (columns - 1)) / columns);
        double y = 0;
        for (var i = 0; i < InternalChildren.Count; i += columns)
        {
            var row = Enumerable.Range(i, Math.Min(columns, InternalChildren.Count - i)).Max(j => InternalChildren[j].DesiredSize.Height);
            for (var j = i; j < Math.Min(i + columns, InternalChildren.Count); j++)
                InternalChildren[j].Arrange(new Rect((j - i) * (each + gap), y, j - i == columns - 1 ? final.Width - (columns - 1) * (each + gap) : each, row));
            y += row + gap;
        }
        return final;
    }
}

/// <summary>
/// A main column with a narrower one beside it. When there is no room for
/// both, the second one goes under the first.
/// </summary>
sealed class SidePanel : Panel
{
    readonly double side;
    readonly double gap;
    readonly double breakpoint;
    readonly bool sideFirst;

    /// <param name="breakpoint">The width from which the two stand beside each other.</param>
    /// <param name="sideFirst">The narrow column is the first child and stands at the left.</param>
    public SidePanel(UIElement first, UIElement second, double side, double gap = 24, double breakpoint = 700, bool sideFirst = false)
    {
        this.side = side;
        this.gap = gap;
        this.breakpoint = breakpoint;
        this.sideFirst = sideFirst;
        Children.Add(first);
        Children.Add(second);
    }

    (double First, double Second) Widths(double width) => sideFirst ? (side, width - side - gap) : (width - side - gap, side);

    protected override Size MeasureOverride(Size available)
    {
        var (a, b) = (InternalChildren[0], InternalChildren[1]);
        if (available.Width < breakpoint)
        {
            a.Measure(new Size(available.Width, double.PositiveInfinity));
            b.Measure(new Size(available.Width, double.PositiveInfinity));
            return new Size(available.Width, a.DesiredSize.Height + gap + b.DesiredSize.Height);
        }
        var (first, second) = Widths(available.Width);
        a.Measure(new Size(first, available.Height));
        b.Measure(new Size(second, available.Height));
        return new Size(available.Width, Math.Max(a.DesiredSize.Height, b.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (a, b) = (InternalChildren[0], InternalChildren[1]);
        if (final.Width < breakpoint)
        {
            a.Arrange(new Rect(0, 0, final.Width, a.DesiredSize.Height));
            b.Arrange(new Rect(0, a.DesiredSize.Height + gap, final.Width, b.DesiredSize.Height));
            return final;
        }
        var (first, second) = Widths(final.Width);
        a.Arrange(new Rect(0, 0, first, final.Height));
        b.Arrange(new Rect(first + gap, 0, second, final.Height));
        return final;
    }
}

/// <summary>
/// A text with its controls at the right. When the text would get less than
/// its room, the controls go under it.
/// </summary>
sealed class BesidePanel : Panel
{
    const double Under = 10;

    readonly double gap;
    readonly double room;

    public BesidePanel(UIElement text, UIElement? controls, double gap = 16, double room = 180)
    {
        this.gap = gap;
        this.room = room;
        Children.Add(text);
        if (controls != null) Children.Add(controls);
    }

    // Whether the controls are beside the text at this width, measured before the text wraps.
    bool fits = true;

    protected override Size MeasureOverride(Size available)
    {
        var text = InternalChildren[0];
        if (InternalChildren.Count == 1) { text.Measure(available); return text.DesiredSize; }
        var controls = InternalChildren[1];
        controls.Measure(new Size(double.PositiveInfinity, available.Height));
        var side = controls.DesiredSize.Width == 0 ? 0 : controls.DesiredSize.Width + gap;
        text.Measure(new Size(double.PositiveInfinity, available.Height));
        fits = Math.Min(text.DesiredSize.Width, room) + side <= available.Width + 0.5;
        if (fits)
        {
            text.Measure(new Size(Math.Max(0, available.Width - side), available.Height));
            return new Size(text.DesiredSize.Width + side, Math.Max(text.DesiredSize.Height, controls.DesiredSize.Height));
        }
        text.Measure(new Size(available.Width, double.PositiveInfinity));
        controls.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(Math.Max(text.DesiredSize.Width, controls.DesiredSize.Width), text.DesiredSize.Height + Under + controls.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var text = InternalChildren[0];
        if (InternalChildren.Count == 1) { Centre(text, 0, final.Width, final.Height); return final; }
        var controls = InternalChildren[1];
        if (fits)
        {
            var side = controls.DesiredSize.Width;
            Centre(text, 0, Math.Max(0, final.Width - (side == 0 ? 0 : side + gap)), final.Height);
            Centre(controls, final.Width - side, side, final.Height);
            return final;
        }
        text.Arrange(new Rect(0, 0, final.Width, text.DesiredSize.Height));
        controls.Arrange(new Rect(0, text.DesiredSize.Height + Under, Math.Min(final.Width, controls.DesiredSize.Width), controls.DesiredSize.Height));
        return final;
    }

    static void Centre(UIElement child, double x, double width, double height)
        => child.Arrange(new Rect(x, Math.Max(0, Math.Round((height - child.DesiredSize.Height) / 2)), width, Math.Min(height, child.DesiredSize.Height)));
}

/// <summary>Something at the left, and an extra at the right that is left out when there is no room for all of it.</summary>
sealed class ExtraPanel : Panel
{
    readonly double gap;
    bool fits;

    public ExtraPanel(UIElement main, UIElement? extra, double gap = 16)
    {
        this.gap = gap;
        Children.Add(main);
        if (extra != null) Children.Add(extra);
    }

    protected override Size MeasureOverride(Size available)
    {
        var main = InternalChildren[0];
        main.Measure(available);
        if (InternalChildren.Count == 1) return main.DesiredSize;
        var extra = InternalChildren[1];
        extra.Measure(new Size(double.PositiveInfinity, available.Height));
        var both = main.DesiredSize.Width + gap + extra.DesiredSize.Width;
        fits = both <= available.Width + 0.5;
        // The height counts the extra in any case, so that neighbours stay equal.
        return new Size(Math.Min(fits ? both : main.DesiredSize.Width, available.Width), Math.Max(main.DesiredSize.Height, extra.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var main = InternalChildren[0];
        var height = main.DesiredSize.Height;
        main.Arrange(new Rect(0, Math.Round((final.Height - height) / 2), Math.Min(final.Width, main.DesiredSize.Width), height));
        if (InternalChildren.Count == 1) return final;
        // Clipping the panel instead would cut the focus rings of what is in it.
        var extra = InternalChildren[1];
        extra.Opacity = fits ? 1 : 0;
        extra.IsHitTestVisible = fits;
        var size = extra.DesiredSize;
        extra.Arrange(new Rect(fits ? final.Width - size.Width : 0, Math.Round((final.Height - size.Height) / 2), fits ? size.Width : 0, size.Height));
        return final;
    }
}

/// <summary>Short facts on one line. The ones that don't fit are left out instead of being cut.</summary>
sealed class FactsPanel : Panel
{
    readonly double gap;

    public FactsPanel(double gap, params UIElement?[] facts)
    {
        this.gap = gap;
        ClipToBounds = true;
        foreach (var fact in facts) if (fact != null) Children.Add(fact);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, available.Height));
            width += child.DesiredSize.Width + (width > 0 ? gap : 0);
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(Math.Min(width, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        var full = false;
        foreach (UIElement child in InternalChildren)
        {
            var size = child.DesiredSize;
            full |= x > 0 && x + size.Width > final.Width + 0.5;
            child.Arrange(new Rect(full ? -10000 : x, Math.Round((final.Height - size.Height) / 2), full || x > 0 ? size.Width : Math.Min(size.Width, final.Width), size.Height));
            if (!full) x += size.Width + gap;
        }
        return final;
    }
}

/// <summary>Columns whose widths follow their weights, for a share bar and its legend. Parts never get narrower than their minimum.</summary>
sealed class SharePanel(double gap, double minimum) : Panel
{
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached("Weight", typeof(double), typeof(SharePanel), new PropertyMetadata(1.0));
    public static T Weigh<T>(T element, double weight) where T : UIElement { element.SetValue(WeightProperty, weight); return element; }

    double[] Widths(double total)
    {
        var weights = InternalChildren.Cast<UIElement>().Select(c => Math.Max(0.0001, (double)c.GetValue(WeightProperty))).ToArray();
        if (weights.Length == 0) return [];
        var room = Math.Max(0, total - gap * (weights.Length - 1));
        var widths = new double[weights.Length];
        var small = Math.Min(minimum, room / weights.Length);
        var pinned = new bool[weights.Length];
        while (true)
        {
            var free = room - small * pinned.Count(p => p);
            var sum = weights.Where((_, i) => !pinned[i]).Sum();
            var changed = false;
            for (var i = 0; i < weights.Length; i++)
            {
                if (pinned[i]) { widths[i] = small; continue; }
                widths[i] = free * weights[i] / sum;
                if (widths[i] < small - 0.01) { pinned[i] = true; changed = true; }
            }
            if (!changed) return widths;
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 400 : available.Width;
        var widths = Widths(width);
        double height = 0;
        for (var i = 0; i < widths.Length; i++)
        {
            InternalChildren[i].Measure(new Size(widths[i], available.Height));
            height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var widths = Widths(final.Width);
        double x = 0;
        for (var i = 0; i < widths.Length; i++)
        {
            InternalChildren[i].Arrange(new Rect(x, 0, widths[i], final.Height));
            x += widths[i] + gap;
        }
        return final;
    }
}
