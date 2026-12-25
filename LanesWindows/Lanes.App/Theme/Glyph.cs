using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Lanes.App;

/// <summary>
/// One icon of the set in <see cref="IconPaths"/>, in the colour of the text
/// around it. The 16 grid is used below 20 px and the 20 grid from there, and
/// a hairline evens the stroke, so every size reads as the same pen.
/// </summary>
sealed class Glyph : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Glyph),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    static readonly Dictionary<(string, double), Geometry> cache = new();

    readonly Geometry geometry;
    readonly double size;
    readonly double grid;

    public Glyph(string name, double size = 16, string? brush = null)
    {
        this.size = size;
        var (small, large) = IconPaths.All[name];
        grid = size < 20 && small != null || large == null ? 16 : 20;
        if (!cache.TryGetValue((name, grid), out var found))
        {
            found = Geometry.Parse(grid == 16 ? small! : large!);
            found.Freeze();
            cache[(name, grid)] = found;
        }
        geometry = found;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        if (brush != null) SetResourceReference(ForegroundProperty, brush);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var scale = size / grid;
        var line = Math.Max(0, 1.3 / scale - 1);
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Foreground, line > 0 ? new Pen(Foreground, line) { LineJoin = PenLineJoin.Round } : null, geometry);
        dc.Pop();
    }
}
