using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Small helpers for building the windows in code, in Lanes' Fluent style.</summary>
static class Ui
{
    // Segoe Fluent Icons code points.
    public const string IconHome = "\uE80F", IconHistory = "\uE81C", IconLink = "\uE71B", IconScenes = "\uE8A9",
        IconClock = "\uE823", IconPlug = "\uE943", IconHealth = "\uE95E", IconSettings = "\uE713", IconShield = "\uE72E",
        IconAdd = "\uE710", IconMore = "\uE712", IconTerminal = "\uE756", IconOpen = "\uE8A7", IconBack = "\uE76B",
        IconForward = "\uE76C", IconSearch = "\uE721", IconCheck = "\uE73E", IconWarning = "\uE7BA", IconUndo = "\uE7A7",
        IconPlay = "\uE768", IconSave = "\uE74E", IconDelete = "\uE74D", IconFolder = "\uE8B7", IconSync = "\uE895";

    public static SolidColorBrush Brush(ProfileColor color)
    {
        var (r, g, b) = ProfileColors.Rgb(color);
        return new SolidColorBrush(Color.FromRgb(r, g, b));
    }

    public static SolidColorBrush Tint(ProfileColor color, byte alpha)
    {
        var (r, g, b) = ProfileColors.Rgb(color);
        return new SolidColorBrush(Color.FromArgb(alpha, r, g, b));
    }

    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public static Image Badge(Profile profile, int size)
    {
        using var bitmap = IconFactory.Draw(profile.Color, profile.Monogram, size * 2);
        var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
            bitmap.GetHbitmap(System.Drawing.Color.Transparent), IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        return new Image { Source = source, Width = size, Height = size };
    }

    public static TextBlock Text(string text, double size = 13, FontWeight? weight = null, Brush? brush = null)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
        };
        if (size >= 20) t.FontFamily = (FontFamily)Application.Current.FindResource("DisplayFont");
        if (brush != null) t.Foreground = brush; else t.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        return t;
    }

    public static TextBlock Secondary(string text, double size = 12)
    {
        var t = Text(text, size);
        t.SetResourceReference(TextBlock.ForegroundProperty, "Subtle");
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 16, string brushKey = "TextPrimary")
    {
        var t = new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    public static Button Button(string title, Action action, bool primary = false, string? icon = null)
    {
        object content = title;
        if (icon != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var i = Icon(icon, 13, primary ? "AccentText" : "TextPrimary");
            i.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(i);
            row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            content = row;
        }
        var button = new Button { Content = content, Margin = new Thickness(8, 0, 0, 0) };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        button.Click += (_, _) => action();
        return button;
    }

    public static Button IconButton(string glyph, string tooltip, Action action)
    {
        var button = new Button { Content = Icon(glyph, 14), ToolTip = tooltip, Width = 32, Height = 32, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "SubtleButton");
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>A rounded card on the content layer.</summary>
    public static Border Card(UIElement child, Thickness? padding = null)
    {
        var card = new Border
        {
            Child = child,
            Padding = padding ?? new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return card;
    }

    /// <summary>A small coloured status dot.</summary>
    public static FrameworkElement Dot(bool on, double size = 8)
    {
        var e = new System.Windows.Shapes.Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        e.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, on ? "Success" : "TextTertiary");
        return e;
    }

    /// <summary>A pill-shaped label, e.g. "Açık".</summary>
    public static Border Chip(string text, Brush background, Brush foreground)
    {
        return new Border
        {
            Background = background,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = foreground },
        };
    }
}
