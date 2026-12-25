using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>The small drawings of time: a week as bars, today's shares, a limit.</summary>
static class Charts
{
    /// <summary>
    /// Seven thin bars for one account's week, today in its full colour. Days
    /// without time are a short line, days to come are left empty.
    /// </summary>
    public static FrameworkElement Week(ProfileColor color, IReadOnlyList<double> seconds, DateTime firstDay, double height = 32, double barWidth = 8, double gap = 4)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Height = height, VerticalAlignment = VerticalAlignment.Center };
        var most = Math.Max(seconds.DefaultIfEmpty().Max(), 60 * 30);
        for (var i = 0; i < seconds.Count; i++)
        {
            var day = firstDay.AddDays(i);
            var used = seconds[i] >= 60;
            var bar = new Border
            {
                Width = barWidth,
                Height = used ? Math.Max(3, Math.Round(height * seconds[i] / most)) : 2,
                CornerRadius = new CornerRadius(used ? 2 : 1),
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            if (used) bar.Background = day == DateTime.Today ? AccountColors.Chart(color) : AccountColors.Muted(color);
            else bar.SetResourceReference(Border.BackgroundProperty, "Stub");
            // The whole height answers the pointer, not only the bar.
            var hit = new Border { Child = bar, Background = Brushes.Transparent, Padding = new Thickness(i == 0 ? 0 : gap, 0, 0, 0) };
            if (day <= DateTime.Today) hit.Tip($"{Format.Day(day)} {Format.Duration(seconds[i])}");
            line.Children.Add(hit);
        }
        return line;
    }

    /// <summary>A stack of the accounts' shares of one day, lowest first, with thin gaps. <paramref name="scale"/> is pixels per second.</summary>
    public static FrameworkElement Stacked(IEnumerable<(Profile Account, double Seconds)> parts, double scale, double width, bool quiet = false)
    {
        var column = new StackPanel { Width = width, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
        var used = parts.Where(p => p.Seconds >= 60).ToList();
        if (used.Count == 0)
        {
            var stub = new Border { Height = 2, CornerRadius = new CornerRadius(1) };
            stub.SetResourceReference(Border.BackgroundProperty, "Stub");
            column.Children.Add(stub);
            return column;
        }
        for (var i = used.Count - 1; i >= 0; i--)
        {
            var top = i == used.Count - 1;
            column.Children.Add(new Border
            {
                Height = Math.Max(2, Math.Round(used[i].Seconds * scale)),
                Margin = new Thickness(0, top ? 0 : 2, 0, 0),
                Background = AccountColors.Chart(used[i].Account.Color),
                CornerRadius = top ? new CornerRadius(3, 3, 0, 0) : new CornerRadius(0),
                Opacity = quiet ? 0.45 : 1,
            });
        }
        return column;
    }

    /// <summary>How much of a daily limit is used, as a thin bar.</summary>
    public static FrameworkElement Limit(ProfileColor color, double share, double height = 4)
    {
        var grid = new Grid { Height = height };
        var left = Math.Clamp(share, 0, 1);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(left, 0.0001), GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - left, 0.0001), GridUnitType.Star) });
        var track = new Border { CornerRadius = new CornerRadius(height / 2) };
        track.SetResourceReference(Border.BackgroundProperty, "Track");
        grid.Children.Add(track.At(0, 0, 2));
        if (left > 0) grid.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = share >= 1 ? Ui.Res("Bad") : AccountColors.Chart(color) }.At(0));
        return grid;
    }

    /// <summary>A small square in an account's colour, for legends.</summary>
    public static Border Swatch(ProfileColor color) => new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = AccountColors.Chart(color), VerticalAlignment = VerticalAlignment.Center };
}
