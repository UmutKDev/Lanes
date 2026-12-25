using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// An account's mark: the same rounded square with its letter as on the
/// taskbar. Filled while the account's Claude is open, an outline while it is
/// closed, and always filled in lists where that doesn't matter.
/// </summary>
sealed class AccountBadge : FrameworkElement
{
    readonly ProfileColor color;
    readonly string letter;
    readonly double size;
    readonly bool filled;
    readonly bool dot;

    public AccountBadge(ProfileColor color, string letter, double size, bool filled = true, bool dot = false)
    {
        this.color = color;
        this.letter = letter;
        this.size = size;
        this.filled = filled;
        this.dot = dot;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
    }

    public AccountBadge(Profile profile, double size, bool filled = true, bool dot = false)
        : this(profile.Color, profile.Monogram, size, filled, dot) { }

    protected override void OnRender(DrawingContext dc) =>
        Paint(dc, color, letter, size, filled, dot, Theme.IsDark, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static double LetterSize(double size) => size switch
    {
        <= 16 => 10,
        <= 20 => 11.5,
        <= 24 => 13,
        <= 28 => 15,
        <= 32 => 16.5,
        _ => size * 0.5,
    };

    public static void Paint(DrawingContext dc, ProfileColor color, string letter, double size, bool filled, bool dot, bool dark, double pixelsPerDip)
    {
        var tones = AccountColors.Of(color);
        var radius = size * 0.28;
        Geometry shape = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius);
        var dotRadius = Math.Max(4, size / 8);
        var dotCenter = new Point(size - dotRadius + 1.5, size - dotRadius + 1.5);
        if (dot)
        {
            // The gap around the dot is cut out, so it works on any ground.
            var gap = size >= 40 ? 2.5 : 1.8;
            shape = new CombinedGeometry(GeometryCombineMode.Exclude, shape, new EllipseGeometry(dotCenter, dotRadius + gap, dotRadius + gap));
            shape.Freeze();
        }
        Brush letterBrush;
        dc.PushClip(shape);
        if (filled)
        {
            dc.DrawRoundedRectangle(new LinearGradientBrush(tones.Top, tones.Bottom, 90), null, new Rect(0, 0, size, size), radius, radius);
            if (size >= 20)
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), 1), new Rect(0.5, 0.5, size - 1, size - 1), radius - 0.5, radius - 0.5);
            letterBrush = Brushes.White;
        }
        else
        {
            var line = dark ? tones.DarkChart : tones.Base;
            var width = size >= 36 ? 1.5 : 1.25;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(dark ? (byte)0x26 : (byte)0x14, line.R, line.G, line.B)),
                new Pen(new SolidColorBrush(Color.FromArgb(0xB0, line.R, line.G, line.B)), width),
                new Rect(width / 2, width / 2, size - width, size - width), radius - width / 2, radius - width / 2);
            letterBrush = new SolidColorBrush(dark ? Mix(tones.DarkChart, Colors.White, 0.35) : tones.Bottom);
        }
        var fontSize = LetterSize(size) * (new StringInfo(letter).LengthInTextElements > 1 ? 0.78 : 1);
        var text = new FormattedText(letter, CultureInfo.GetCultureInfo("tr-TR"), FlowDirection.LeftToRight,
            new Typeface(Theme.Font("TitleFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), fontSize, letterBrush, null, TextFormattingMode.Ideal, pixelsPerDip);
        // Capital height is 0.727 em, so this baseline centres the letter itself, not its line.
        var ink = text.BuildGeometry(new Point()).Bounds;
        dc.DrawText(text, new Point((size - text.WidthIncludingTrailingWhitespace) / 2, ink.IsEmpty ? size / 2 + 0.3635 * fontSize - text.Baseline : (size - ink.Height) / 2 - ink.Top));
        dc.Pop();
        if (dot) dc.DrawEllipse(Ui.Res("OkDot"), null, dotCenter, dotRadius, dotRadius);
    }

    static Color Mix(Color a, Color b, double share) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * share), (byte)(a.G + (b.G - a.G) * share), (byte)(a.B + (b.B - a.B) * share));

    /// <summary>The badge as a picture, for icon files.</summary>
    public static BitmapSource Picture(ProfileColor color, string letter, int pixels)
    {
        // Icons keep a little air around them, like the other buttons on the taskbar.
        var inset = pixels >= 32 ? Math.Round(pixels / 16.0) : 0;
        var size = pixels - 2 * inset;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(inset, inset));
            Paint(dc, color, letter, size, filled: true, dot: false, dark: false, 1);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>Lanes' own mark: the three glass panes of the app icon, without the tile.</summary>
sealed class LanesLogo : FrameworkElement
{
    static readonly Drawing panes = Draw();
    readonly double size;

    public LanesLogo(double size)
    {
        this.size = size;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        AutomationProperties.SetName(this, "Lanes");
    }

    protected override void OnRender(DrawingContext dc)
    {
        var b = panes.Bounds;
        var scale = size / Math.Max(b.Width, b.Height);
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, (size - b.Width * scale) / 2 - b.X * scale, (size - b.Height * scale) / 2 - b.Y * scale));
        dc.DrawDrawing(panes);
        dc.Pop();
    }

    static Drawing Draw()
    {
        var group = new DrawingGroup { Transform = new RotateTransform(-14, 512, 512) };
        void Pane(double x, double y, uint top, double topAlpha, uint bottom, double bottomAlpha)
        {
            static Color A(uint rgb, double alpha) => Color.FromArgb((byte)(alpha * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            var rect = new Rect(x, y, 470, 300);
            using var dc = group.Append();
            dc.DrawRoundedRectangle(new LinearGradientBrush(A(top, topAlpha), A(bottom, bottomAlpha), 90), null, rect, 64, 64);
            var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 255, 255, 255), 0));
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.45));
            dc.DrawRoundedRectangle(sheen, new Pen(new SolidColorBrush(Color.FromArgb(0x73, 255, 255, 255)), 5), rect, 64, 64);
        }
        Pane(300, 236, 0xFDBA74, 0.95, 0xEA580C, 0.9);
        Pane(262, 362, 0xD8B4FE, 0.92, 0x9333EA, 0.88);
        Pane(224, 488, 0x7DB4FF, 0.96, 0x2563EB, 0.93);
        using (var dc = group.Append())
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), null, new Rect(282, 548, 150, 26), 13, 13);
        group.Freeze();
        return group;
    }
}
