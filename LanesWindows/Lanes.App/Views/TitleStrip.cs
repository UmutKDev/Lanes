using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Lanes.App;

/// <summary>
/// The top 40 pixels of a window: the logo and name, and the window buttons
/// where Windows can't draw its own over the backdrop.
/// </summary>
sealed class TitleStrip : Grid
{
    public TitleStrip(Window window, string? title = "Lanes")
    {
        Height = 40;
        if (title != null) Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(16, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            // On one line with the window buttons, which are 32 high.
            VerticalAlignment = VerticalAlignment.Top,
            Height = 32,
            IsHitTestVisible = false,
            Children = { new LanesLogo(20), Ui.Text(title, "Group").Margin(10, 0) },
        });
        foreach (var child in Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<FrameworkElement>())) child.VerticalAlignment = VerticalAlignment.Center;
        if (!Theme.DrawsCaptionButtons && window.ResizeMode != ResizeMode.NoResize) return;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        if (window.ResizeMode != ResizeMode.NoResize)
        {
            buttons.Children.Add(Caption("M0,5.5 H10", L.S("Simge durumuna küçült", "Minimise"), () => window.WindowState = WindowState.Minimized));
            var maximise = Caption("M0.5,0.5 H9.5 V9.5 H0.5 Z", L.S("Ekranı kapla", "Maximise"), () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            window.StateChanged += (_, _) => ((Path)maximise.Content).Data = Geometry.Parse(window.WindowState == WindowState.Maximized ? "M0.5,2.5 H7.5 V9.5 H0.5 Z M2.5,2.5 V0.5 H9.5 V7.5 H7.5" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
            buttons.Children.Add(maximise);
        }
        var close = Caption("M0.5,0.5 L9.5,9.5 M9.5,0.5 L0.5,9.5", L.S("Kapat", "Close"), window.Close);
        close.Tag = "close";
        buttons.Children.Add(close);
        Children.Add(buttons);
    }

    static Button Caption(string path, string title, Action action)
    {
        var line = new Path { Data = Geometry.Parse(path), StrokeThickness = 1, Width = 10, Height = 10, Stretch = Stretch.None, SnapsToDevicePixels = true };
        var button = new Button { Content = line };
        button.SetResourceReference(StyleProperty, "Button.Caption");
        line.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = button });
        button.Click += (_, _) => action();
        return button.Named(title);
    }

    /// <summary>A maximised window with its own frame reaches past the screen's edges; this keeps the content inside.</summary>
    public static void KeepInsideWhenMaximised(Window window, FrameworkElement root)
    {
        void Update()
        {
            var edge = SystemParameters.WindowResizeBorderThickness;
            root.Margin = window.WindowState == WindowState.Maximized && !Theme.Pictures
                ? new Thickness(edge.Left + 4, edge.Top + 4, edge.Right + 4, edge.Bottom + 4) : new Thickness(0);
        }
        window.StateChanged += (_, _) => Update();
        Update();
    }
}
