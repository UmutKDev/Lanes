using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// "Tek pencere": one Lanes window with the accounts in a sidebar. The
/// chosen account's Claude window is kept over the content area and moves
/// with it; the others are minimised, not quit, and leave the taskbar.
/// </summary>
sealed class SingleWindow : Window
{
    readonly AppController controller;
    readonly StackPanel accounts = new() { Margin = new Thickness(8) };
    readonly Border content = new() { CornerRadius = new CornerRadius(8, 0, 0, 0), BorderThickness = new Thickness(1, 1, 0, 0) };
    readonly System.Windows.Threading.DispatcherTimer follow;
    string? activeId;

    public SingleWindow(AppController controller)
    {
        this.controller = controller;
        Title = "Lanes";
        Width = 1200;
        Height = 800;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Theme.Prepare(this);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico"));
        content.SetResourceReference(Border.BackgroundProperty, "ContentBackground");
        content.SetResourceReference(Border.BorderBrushProperty, "ContentBorder");
        var side = new DockPanel { Width = 72 };
        side.SetResourceReference(Panel.BackgroundProperty, "SidebarBackground");
        side.Children.Add(accounts);
        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        content.Child = Ui.Text(L.S("Soldan bir hesap seç.", "Pick an account on the left."), 14, brush: (Brush)Application.Current.FindResource("Subtle"));
        ((TextBlock)content.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)content.Child).VerticalAlignment = VerticalAlignment.Center;
        root.Children.Add(content);
        Content = root;

        controller.SingleWindowOwns = p => p.Id != activeId;
        controller.Changed += BuildSidebar;
        LocationChanged += (_, _) => Pin();
        SizeChanged += (_, _) => Pin();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) MinimizeAll(null); else Pin(); };
        Activated += (_, _) => Pin(raise: true);
        follow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        follow.Tick += (_, _) => Pin();
        follow.Start();
        Closed += (_, _) =>
        {
            follow.Stop();
            controller.Changed -= BuildSidebar;
            controller.SingleWindowOwns = null;
            foreach (var p in controller.Library.ActiveProfiles)
                foreach (var hwnd in controller.WindowsOf(p))
                    if (!p.HidesFromTaskbar) Native.SetTaskbarButton(hwnd, true);
        };
        BuildSidebar();
    }

    void BuildSidebar()
    {
        accounts.Children.Clear();
        foreach (var p in controller.Library.ActiveProfiles)
        {
            var badge = Ui.Badge(p, 40);
            var button = new Button
            {
                Content = badge, ToolTip = p.Name, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(4), MinWidth = 0,
                BorderThickness = new Thickness(p.Id == activeId ? 2 : 0), BorderBrush = Ui.Res("Accent"),
                Opacity = controller.IsRunning(p) ? 1 : 0.55,
            };
            button.Click += (_, _) => Select(p);
            accounts.Children.Add(button);
        }
    }

    void Select(Profile profile)
    {
        activeId = profile.Id;
        BuildSidebar();
        MinimizeAll(profile);
        if (!controller.IsRunning(profile)) controller.Open(profile);
        Pin(raise: true);
    }

    void MinimizeAll(Profile? except)
    {
        foreach (var p in controller.Library.ActiveProfiles.Where(p => p.Id != except?.Id))
            foreach (var hwnd in controller.WindowsOf(p))
            {
                if (!Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_MINIMIZE);
                Native.SetTaskbarButton(hwnd, false);
            }
    }

    void Pin(bool raise = false)
    {
        if (activeId == null || WindowState == WindowState.Minimized || !IsVisible) return;
        if (controller.Library.Find(activeId) is not { } profile) return;
        var hwnd = controller.WindowsOf(profile).FirstOrDefault();
        if (hwnd == IntPtr.Zero) return;
        var source = PresentationSource.FromVisual(content);
        if (source == null) return;
        var topLeft = content.PointToScreen(new Point(0, 0));
        var bottomRight = content.PointToScreen(new Point(content.ActualWidth, content.ActualHeight));
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
        Native.GetWindowRect(hwnd, out var r);
        var (x, y, w, h) = ((int)topLeft.X, (int)topLeft.Y, (int)(bottomRight.X - topLeft.X), (int)(bottomRight.Y - topLeft.Y));
        if (r.Left != x || r.Top != y || r.Right - r.Left != w || r.Bottom - r.Top != h)
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        if (raise)
        {
            // Keep the Claude window just above Lanes.
            var own = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(own, hwnd, 0, 0, 0, 0, 0x0001 | 0x0002 | Native.SWP_NOACTIVATE);
            Native.BringForward(hwnd);
        }
    }
}
